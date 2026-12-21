using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// GPU metrics from DXGI adapters plus PDH "GPU Engine" / "GPU Process Memory" English counters.
/// Missing counters/permissions always degrade to Unavailable, never to a fabricated zero.
/// </summary>
public sealed class PdhGpuSource : IGpuSource, IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const string EngineCounterPath = @"\GPU Engine(*)\Utilization Percentage";
    private const string ProcessDedicatedPath = @"\GPU Process Memory(*)\Dedicated Usage";
    private const string ProcessSharedPath = @"\GPU Process Memory(*)\Shared Usage";
    private const string AdapterDedicatedPath = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string AdapterSharedPath = @"\GPU Adapter Memory(*)\Shared Usage";
    private const string NpuCounterPath = @"\NPU Engine(*)\Utilization Percentage";

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private bool _openAttempted;
    private bool _disposed;
    private nint _query;
    private nint _engineCounter;
    private nint _processDedicatedCounter;
    private nint _processSharedCounter;
    private nint _adapterDedicatedCounter;
    private nint _adapterSharedCounter;
    private nint _npuCounter;
    private IReadOnlyList<GpuAdapterDescriptor> _adapters = [];

    public PdhGpuSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public unsafe ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(Result<GpuBatch>.Failure(WinTaskErrorCodes.InvalidState, "GPU source disposed", "pdh-gpu"));
            }

            try
            {
                return ValueTask.FromResult(ReadCore());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ValueTask.FromResult(Result<GpuBatch>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "pdh-gpu"));
            }
        }
    }

    private unsafe Result<GpuBatch> ReadCore()
    {
        long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        if (!_openAttempted)
        {
            OpenCore();
            _openAttempted = true;
        }

        bool pdhAvailable = _query != 0;
        if (pdhAvailable && NativeMethods.PdhCollectQueryData(_query) != 0)
        {
            pdhAvailable = false;
        }

        List<(string Name, double Value)> engineValues = pdhAvailable ? ReadArray(_engineCounter) : [];
        List<(string Name, double Value)> processDedicated = pdhAvailable ? ReadArray(_processDedicatedCounter) : [];
        List<(string Name, double Value)> processShared = pdhAvailable ? ReadArray(_processSharedCounter) : [];
        List<(string Name, double Value)> adapterDedicated = pdhAvailable ? ReadArray(_adapterDedicatedCounter) : [];
        List<(string Name, double Value)> adapterShared = pdhAvailable ? ReadArray(_adapterSharedCounter) : [];

        var enginesByLuid = new Dictionary<(uint High, uint Low), Dictionary<string, double>>();
        var processUtil = new Dictionary<uint, (double Utilization, string Engine)>();
        var processUtilLuid = new Dictionary<uint, (uint High, uint Low)>();
        var activeLuids = new HashSet<(uint High, uint Low)>(_adapters.Count);
        for (int i = 0; i < _adapters.Count; i++)
        {
            GpuAdapterDescriptor adapter = _adapters[i];
            activeLuids.Add(((uint)adapter.LuidHighPart, adapter.LuidLowPart));
        }

        foreach ((string name, double value) in engineValues)
        {
            if (!TryParseInstance(name, out uint pid, out uint high, out uint low, out string engineType)
                || !activeLuids.Contains((high, low)))
            {
                continue;
            }

            if (!enginesByLuid.TryGetValue((high, low), out Dictionary<string, double>? engines))
            {
                engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                enginesByLuid.Add((high, low), engines);
            }

            engines[engineType] = engines.TryGetValue(engineType, out double existing) ? Math.Max(existing, value) : value;

            if (pid != 0 && (!processUtil.TryGetValue(pid, out (double Utilization, string Engine) current) || value > current.Utilization))
            {
                processUtil[pid] = (value, engineType);
                processUtilLuid[pid] = (high, low);
            }
        }

        var processDedicatedBytes = new Dictionary<uint, long>();
        var processSharedBytes = new Dictionary<uint, long>();
        foreach ((string name, double value) in processDedicated)
        {
            if (TryParsePidAndLuid(name, out uint pid, out _, out _) && pid != 0)
            {
                processDedicatedBytes[pid] = processDedicatedBytes.GetValueOrDefault(pid) + (long)Math.Max(0, value);
            }
        }

        foreach ((string name, double value) in processShared)
        {
            if (TryParsePidAndLuid(name, out uint pid, out _, out _) && pid != 0)
            {
                processSharedBytes[pid] = processSharedBytes.GetValueOrDefault(pid) + (long)Math.Max(0, value);
            }
        }

        var adapterDedicatedBytes = new Dictionary<(uint High, uint Low), long>();
        foreach ((string name, double value) in adapterDedicated)
        {
            if (TryParseLuidInstance(name, out uint high, out uint low))
            {
                adapterDedicatedBytes[(high, low)] = (long)Math.Max(0, value);
            }
        }

        var adapterSharedBytes = new Dictionary<(uint High, uint Low), long>();
        foreach ((string name, double value) in adapterShared)
        {
            if (TryParseLuidInstance(name, out uint high, out uint low))
            {
                adapterSharedBytes[(high, low)] = (long)Math.Max(0, value);
            }
        }

        var adapterMetrics = new List<GpuAdapterMetrics>(_adapters.Count);
        var adapterIndexByLuid = new Dictionary<(uint High, uint Low), int>();
        for (int i = 0; i < _adapters.Count; i++)
        {
            GpuAdapterDescriptor descriptor = _adapters[i];
            var key = ((uint)descriptor.LuidHighPart, descriptor.LuidLowPart);
            adapterIndexByLuid[key] = descriptor.Index;

            var engineSamples = new List<GpuEngineSample>();
            double? maxUtilization = null;
            string? busiestEngine = null;
            if (enginesByLuid.TryGetValue(key, out Dictionary<string, double>? engineMap))
            {
                foreach ((string engineType, double utilization) in engineMap)
                {
                    engineSamples.Add(new GpuEngineSample(engineType, utilization));
                    if (maxUtilization is null || utilization > maxUtilization.Value)
                    {
                        maxUtilization = utilization;
                        busiestEngine = engineType;
                    }
                }
            }

            long? dedicatedUsed = adapterDedicatedBytes.TryGetValue(key, out long dedicated) ? dedicated : null;
            long? sharedUsed = adapterSharedBytes.TryGetValue(key, out long shared) ? shared : null;

            adapterMetrics.Add(new GpuAdapterMetrics
            {
                Index = descriptor.Index,
                Name = descriptor.Name,
                IsSoftware = descriptor.IsSoftware,
                DedicatedMemoryBytes = descriptor.DedicatedMemoryBytes,
                SharedMemoryBytes = descriptor.SharedMemoryBytes,
                UtilizationPercent = maxUtilization is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(maxUtilization.Value, MetricSource.Pdh, nowUnixMs),
                BusiestEngine = busiestEngine,
                Engines = engineSamples,
                DedicatedMemoryUsedBytes = dedicatedUsed is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(dedicatedUsed.Value, MetricSource.Pdh, nowUnixMs),
                SharedMemoryUsedBytes = sharedUsed is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(sharedUsed.Value, MetricSource.Pdh, nowUnixMs),
            });
        }

        var processSamples = new Dictionary<uint, ProcessGpuSample>(processUtil.Count);
        foreach ((uint pid, (double utilization, string engine)) in processUtil)
        {
            string engineLabel = engine;
            if (_adapters.Count > 1 && processUtilLuid.TryGetValue(pid, out (uint High, uint Low) luid)
                && adapterIndexByLuid.TryGetValue(luid, out int adapterIndex))
            {
                engineLabel = string.Create(CultureInfo.InvariantCulture, $"{engine} (GPU {adapterIndex})");
            }

            processSamples[pid] = new ProcessGpuSample(
                Math.Clamp(utilization, 0d, 100d),
                engineLabel,
                processDedicatedBytes.GetValueOrDefault(pid),
                processSharedBytes.GetValueOrDefault(pid));
        }

        NpuMetrics npu = ReadNpu(pdhAvailable, nowUnixMs);
        return Result<GpuBatch>.Success(new GpuBatch(adapterMetrics, processSamples, npu));
    }

    private NpuMetrics ReadNpu(bool pdhAvailable, long nowUnixMs)
    {
        if (!pdhAvailable || _npuCounter == 0)
        {
            return NpuMetrics.Unavailable;
        }

        List<(string Name, double Value)> values = ReadArray(_npuCounter);
        if (values.Count == 0)
        {
            return new NpuMetrics { IsPresent = true, Name = "NPU" };
        }

        double max = 0;
        string? engine = null;
        foreach ((string name, double value) in values)
        {
            if (value > max || engine is null)
            {
                max = value;
                engine = ParseEngineType(name) ?? "NPU";
            }
        }

        return new NpuMetrics
        {
            IsPresent = true,
            Name = "NPU",
            EngineName = engine,
            UtilizationPercent = MetricValue<double>.Valid(Math.Clamp(max, 0d, 100d), MetricSource.Pdh, nowUnixMs),
        };
    }

    private void OpenCore()
    {
        _adapters = DxgiAdapters.SelectForDisplay(DxgiAdapters.Enumerate());
        if (NativeMethods.PdhOpenQueryW(null, 0, out _query) != 0)
        {
            _query = 0;
            return;
        }

        _engineCounter = AddCounter(EngineCounterPath);
        _processDedicatedCounter = AddCounter(ProcessDedicatedPath);
        _processSharedCounter = AddCounter(ProcessSharedPath);
        _adapterDedicatedCounter = AddCounter(AdapterDedicatedPath);
        _adapterSharedCounter = AddCounter(AdapterSharedPath);
        _npuCounter = AddCounter(NpuCounterPath);
    }

    private nint AddCounter(string path)
    {
        if (_query == 0)
        {
            return 0;
        }

        return NativeMethods.PdhAddEnglishCounterW(_query, path, 0, out nint counter) == 0 ? counter : 0;
    }

    private static unsafe List<(string Name, double Value)> ReadArray(nint counter)
    {
        var result = new List<(string, double)>();
        if (counter == 0)
        {
            return result;
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        uint status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, 0);
        if (status != PdhMoreData || bufferSize == 0 || bufferSize > 8 * 1024 * 1024)
        {
            return result;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent((int)bufferSize);
        try
        {
            fixed (byte* ptr = buffer)
            {
                status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, (nint)ptr);
                if (status != 0)
                {
                    return result;
                }

                var items = (PdhFmtCounterValueItem*)ptr;
                for (uint i = 0; i < itemCount; i++)
                {
                    if (items[i].Value.CStatus != 0 || items[i].Name == 0)
                    {
                        continue;
                    }

                    string? name = Marshal.PtrToStringUni(items[i].Name);
                    if (!string.IsNullOrEmpty(name) && double.IsFinite(items[i].Value.DoubleValue))
                    {
                        result.Add((name, items[i].Value.DoubleValue));
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return result;
    }

    private static bool TryParseInstance(string instanceName, out uint pid, out uint luidHigh, out uint luidLow, out string engineType)
    {
        engineType = string.Empty;
        if (TryParsePidAndLuid(instanceName, out pid, out luidHigh, out luidLow))
        {
            string? parsed = ParseEngineType(instanceName);
            if (parsed is not null)
            {
                engineType = parsed;
                return true;
            }
        }

        pid = 0;
        luidHigh = 0;
        luidLow = 0;
        return false;
    }

    private static bool TryParsePidAndLuid(string instanceName, out uint pid, out uint luidHigh, out uint luidLow)
    {
        pid = 0;
        luidHigh = 0;
        luidLow = 0;
        string[] tokens = instanceName.Split('_');
        bool hasPid = false;
        bool hasLuid = false;
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].Equals("pid", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(tokens[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
            {
                hasPid = true;
            }
            else if (tokens[i].Equals("luid", StringComparison.OrdinalIgnoreCase)
                && i + 2 < tokens.Length
                && TryParseHex(tokens[i + 1], out luidHigh)
                && TryParseHex(tokens[i + 2], out luidLow))
            {
                hasLuid = true;
            }
        }

        return hasPid && hasLuid;
    }

    private static bool TryParseLuidInstance(string instanceName, out uint luidHigh, out uint luidLow)
    {
        luidHigh = 0;
        luidLow = 0;
        string[] tokens = instanceName.Split('_');
        for (int i = 0; i < tokens.Length - 2; i++)
        {
            if (tokens[i].Equals("luid", StringComparison.OrdinalIgnoreCase)
                && TryParseHex(tokens[i + 1], out luidHigh)
                && TryParseHex(tokens[i + 2], out luidLow))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ParseEngineType(string instanceName)
    {
        string[] tokens = instanceName.Split('_');
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].Equals("engtype", StringComparison.OrdinalIgnoreCase))
            {
                return tokens[i + 1];
            }
        }

        return null;
    }

    private static bool TryParseHex(string token, out uint value)
    {
        string trimmed = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
        return uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_query != 0)
            {
                NativeMethods.PdhCloseQuery(_query);
                _query = 0;
            }
        }
    }
}
