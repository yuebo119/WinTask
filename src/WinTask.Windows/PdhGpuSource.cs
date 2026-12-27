using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// GPU metrics from DXGI adapters plus PDH "GPU Engine" / "GPU Process Memory" English counters.
/// Missing counters/permissions always degrade to Unavailable, never to a fabricated zero.
/// PDH arrays are read into one reusable unmanaged scratch buffer and parsed directly from UTF-16
/// instance names (no per-instance string/Split allocations on the sampling hot path).
/// </summary>
public sealed class PdhGpuSource : IGpuSource, IRateBaselineSource, IDisposable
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
    private readonly GpuEngineAccumulator _engineAccumulator = new();
    private readonly Dictionary<(uint High, uint Low), uint> _perfHandles = new();
    private readonly GpuProcessMemoryAccumulator _processDedicated = new();
    private readonly GpuProcessMemoryAccumulator _processShared = new();
    private readonly Dictionary<(uint High, uint Low), long> _adapterDedicatedBytes = new();
    private readonly Dictionary<(uint High, uint Low), long> _adapterSharedBytes = new();
    private readonly Dictionary<(uint High, uint Low), int> _adapterIndexByLuid = new();
    private readonly Dictionary<string, string> _extraEngineTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _extraEngineTypeOrder = new();
    private readonly Dictionary<(string EngineType, int AdapterIndex), string> _engineLabels = new();
    private readonly Queue<(string EngineType, int AdapterIndex)> _engineLabelOrder = new();
    private static readonly IReadOnlyDictionary<uint, ProcessGpuSample> s_emptyProcessSamples =
        new Dictionary<uint, ProcessGpuSample>();
    private bool _initStarted;
    private bool _pdhInitialized;
    private long _nextInitAttemptMs;
    private bool _adaptersLoaded;
    private bool _disposed;
    private bool _skipRatesOnce;
    private int _collectCount;
    private PdhSession? _session;
    private nint _scratch;
    private nuint _scratchSize;
    private IReadOnlyList<GpuAdapterDescriptor> _adapters = [];

    public PdhGpuSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Marks the next PDH collection as a new baseline: adapters are enumerated but GPU rates
    /// stay Unavailable while PDH advances its internal counters (plan §3.1.3 baseline reset).
    /// </summary>
    public void ResetBaseline()
    {
        lock (_gate)
        {
            _skipRatesOnce = true;
        }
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

            if (!_initStarted && _session is null && Environment.TickCount64 >= _nextInitAttemptMs)
            {
                _initStarted = true;
                // The first PdhAddEnglishCounterW("\\GPU Engine(*)\\...") call can take ~500 ms while
                // PDH enumerates GPU engine instances. Keep it off the sampling/UI critical path:
                // the first sample reports adapters with unavailable GPU counters, and later samples
                // pick up the initialized session without blocking startup.
                _ = DedicatedAsync.RunAsync(WorkDomain.Management, InitializePdh);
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
        if (!_adaptersLoaded)
        {
            _adapters = DxgiAdapters.SelectForDisplay(DxgiAdapters.Enumerate());
            _adaptersLoaded = true;
        }

        PdhSession? session = _session;
        bool pdhInitialized = _pdhInitialized;
        bool pdhCollected = pdhInitialized
            && session is not null
            && session.Query != 0
            && NativeMethods.PdhCollectQueryData(session.Query) == 0;

        if (!pdhCollected)
        {
            return Result<GpuBatch>.Success(BuildUnavailableBatch(nowUnixMs));
        }

        _collectCount++;
        if (_skipRatesOnce)
        {
            _skipRatesOnce = false;
            return Result<GpuBatch>.Success(BuildUnavailableBatch(nowUnixMs));
        }

        _engineAccumulator.Reset();
        _processDedicated.Reset();
        _processShared.Reset();
        _adapterDedicatedBytes.Clear();
        _adapterSharedBytes.Clear();
        _adapterIndexByLuid.Clear();
        for (int i = 0; i < _adapters.Count; i++)
        {
            GpuAdapterDescriptor adapter = _adapters[i];
            (uint High, uint Low) key = ((uint)adapter.LuidHighPart, adapter.LuidLowPart);
            _engineAccumulator.AddActiveLuid(key.High, key.Low);
            _adapterIndexByLuid[key] = adapter.Index;
        }

        // PDH rate counters require a baseline collection; the first formatted sample is invalid even
        // when the session itself initialized. Only report IsReady once the engine counter produced a
        // valid sample, otherwise ProcessMetricsTracker would turn an empty process map into fake 0%.
        PdhSession activeSession = session!;
        bool engineReady = _collectCount >= 2 && _adapters.Count > 0 && ReadEngineCounter(activeSession.Engine);
        ReadProcessMemoryCounter(activeSession.ProcessDedicated, _processDedicated);
        ReadProcessMemoryCounter(activeSession.ProcessShared, _processShared);
        ReadAdapterMemoryCounter(activeSession.AdapterDedicated, _adapterDedicatedBytes);
        ReadAdapterMemoryCounter(activeSession.AdapterShared, _adapterSharedBytes);

        var adapterMetrics = new List<GpuAdapterMetrics>(_adapters.Count);
        for (int i = 0; i < _adapters.Count; i++)
        {
            GpuAdapterDescriptor descriptor = _adapters[i];
            (uint High, uint Low) key = ((uint)descriptor.LuidHighPart, descriptor.LuidLowPart);

            GpuAdapterAggregation aggregation = engineReady
                ? _engineAccumulator.Summarize(key.High, key.Low)
                : new GpuAdapterAggregation(null, null, Array.Empty<GpuEngineSample>());
            IReadOnlyList<GpuEngineSample> engineSamples = aggregation.Engines;

            long? dedicatedUsed = _adapterDedicatedBytes.TryGetValue(key, out long dedicated) ? dedicated : null;
            long? sharedUsed = _adapterSharedBytes.TryGetValue(key, out long shared) ? shared : null;
            (double? temperature, double? memoryClock, double? coreClock) = ReadPerf(descriptor, key);

            adapterMetrics.Add(new GpuAdapterMetrics
            {
                Index = descriptor.Index,
                Name = descriptor.Name,
                IsSoftware = descriptor.IsSoftware,
                DedicatedMemoryBytes = descriptor.DedicatedMemoryBytes,
                SharedMemoryBytes = descriptor.SharedMemoryBytes,
                UtilizationPercent = aggregation.UtilizationPercent is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(aggregation.UtilizationPercent.Value, MetricSource.Pdh, nowUnixMs),
                BusiestEngine = aggregation.BusiestEngine,
                Engines = engineSamples,
                DedicatedMemoryUsedBytes = dedicatedUsed is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(dedicatedUsed.Value, MetricSource.Pdh, nowUnixMs),
                SharedMemoryUsedBytes = sharedUsed is null
                    ? MetricValue<double>.Unavailable(MetricSource.Pdh)
                    : MetricValue<double>.Valid(sharedUsed.Value, MetricSource.Pdh, nowUnixMs),
                TemperatureCelsius = temperature is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(temperature.Value, MetricSource.D3dkmt, nowUnixMs),
                CoreClockMhz = coreClock is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(coreClock.Value, MetricSource.D3dkmt, nowUnixMs),
                MemoryClockMhz = memoryClock is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(memoryClock.Value, MetricSource.D3dkmt, nowUnixMs),
            });
        }

        IReadOnlyDictionary<uint, ProcessGpuSample> processSamples = s_emptyProcessSamples;
        if (engineReady)
        {
            var samples = new Dictionary<uint, ProcessGpuSample>(_engineAccumulator.Processes.Count);
            foreach ((uint pid, GpuProcessObservation observation) in _engineAccumulator.Processes)
            {
                if (pid == 0)
                {
                    continue;
                }

                string engineLabel = observation.EngineType;
                if (_adapters.Count > 1
                    && _adapterIndexByLuid.TryGetValue((observation.LuidHigh, observation.LuidLow), out int adapterIndex))
                {
                    engineLabel = EngineLabelFor(observation.EngineType, adapterIndex);
                }

                samples[pid] = new ProcessGpuSample(
                    Math.Clamp(observation.UtilizationPercent, 0d, 100d),
                    engineLabel,
                    _processDedicated.Totals.GetValueOrDefault(pid),
                    _processShared.Totals.GetValueOrDefault(pid));
            }

            processSamples = samples;
        }

        NpuMetrics npu = ReadNpu(activeSession.Npu, _collectCount >= 2, nowUnixMs);
        return Result<GpuBatch>.Success(new GpuBatch(adapterMetrics, processSamples, npu, IsReady: engineReady));
    }

    private GpuBatch BuildUnavailableBatch(long nowUnixMs)
    {
        var adapterMetrics = new List<GpuAdapterMetrics>(_adapters.Count);
        for (int i = 0; i < _adapters.Count; i++)
        {
            GpuAdapterDescriptor descriptor = _adapters[i];
            var key = ((uint)descriptor.LuidHighPart, descriptor.LuidLowPart);
            (double? temperature, double? memoryClock, double? coreClock) = ReadPerf(descriptor, key);
            adapterMetrics.Add(new GpuAdapterMetrics
            {
                Index = descriptor.Index,
                Name = descriptor.Name,
                IsSoftware = descriptor.IsSoftware,
                DedicatedMemoryBytes = descriptor.DedicatedMemoryBytes,
                SharedMemoryBytes = descriptor.SharedMemoryBytes,
                UtilizationPercent = MetricValue<double>.Unavailable(MetricSource.Pdh),
                Engines = Array.Empty<GpuEngineSample>(),
                DedicatedMemoryUsedBytes = MetricValue<double>.Unavailable(MetricSource.Pdh),
                SharedMemoryUsedBytes = MetricValue<double>.Unavailable(MetricSource.Pdh),
                TemperatureCelsius = temperature is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(temperature.Value, MetricSource.D3dkmt, nowUnixMs),
                CoreClockMhz = coreClock is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(coreClock.Value, MetricSource.D3dkmt, nowUnixMs),
                MemoryClockMhz = memoryClock is null
                    ? MetricValue<double>.Unavailable(MetricSource.D3dkmt)
                    : MetricValue<double>.Valid(memoryClock.Value, MetricSource.D3dkmt, nowUnixMs),
            });
        }

        return new GpuBatch(adapterMetrics, s_emptyProcessSamples, NpuMetrics.Unavailable, IsReady: false);
    }

    private (double? Temperature, double? MemoryClock, double? CoreClock) ReadPerf(GpuAdapterDescriptor descriptor, (uint High, uint Low) key)
    {
        if (descriptor.IsSoftware)
        {
            return (null, null, null);
        }

        if (!_perfHandles.TryGetValue(key, out uint handle))
        {
            handle = GpuPerfProbe.OpenAdapter(descriptor.LuidLowPart, descriptor.LuidHighPart);
            if (handle == 0)
            {
                return (null, null, null);
            }

            _perfHandles.Add(key, handle);
        }

        GpuPerfProbe.TryRead(handle, out double? temperature, out double? memoryClock, out double? coreClock);
        return (temperature, memoryClock, coreClock);
    }

    private unsafe bool ReadEngineCounter(nint engineCounter)
    {
        if (!TryReadCounterArray(engineCounter, out PdhFmtCounterValueItem* items, out uint count))
        {
            return false;
        }

        bool validSample = false;
        for (uint i = 0; i < count; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref items[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !double.IsFinite(item.Value.DoubleValue))
            {
                continue;
            }

            ReadOnlySpan<char> name = NameSpan(item.Name);
            if (!TryParseEngineInstance(
                    name,
                    out uint pid,
                    out uint high,
                    out uint low,
                    out uint physOrdinal,
                    out uint engineOrdinal,
                    out int engineStart,
                    out int engineLength)
                || pid == 0
                || !_engineAccumulator.IsActiveLuid(high, low))
            {
                continue;
            }

            string engineType = EngineTypeName(name.Slice(engineStart, engineLength));
            _engineAccumulator.Add(pid, high, low, physOrdinal, engineOrdinal, engineType, item.Value.DoubleValue);
            validSample = true;
        }

        return validSample;
    }

    private unsafe void ReadProcessMemoryCounter(nint counter, GpuProcessMemoryAccumulator target)
    {
        if (!TryReadCounterArray(counter, out PdhFmtCounterValueItem* items, out uint count))
        {
            return;
        }

        for (uint i = 0; i < count; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref items[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !double.IsFinite(item.Value.DoubleValue))
            {
                continue;
            }

            if (TryParsePidAndLuid(NameSpan(item.Name), out uint pid, out uint high, out uint low) && pid != 0)
            {
                double value = item.Value.DoubleValue;
                if (value < 0d)
                {
                    value = 0d;
                }
                else if (value > (double)long.MaxValue)
                {
                    value = long.MaxValue;
                }

                target.Add(pid, high, low, (long)value);
            }
        }
    }

    private string EngineLabelFor(string engineType, int adapterIndex)
    {
        var key = (engineType, adapterIndex);
        if (_engineLabels.TryGetValue(key, out string? cached))
        {
            return cached;
        }

        string label = string.Create(CultureInfo.InvariantCulture, $"{engineType} (GPU {adapterIndex})");
        if (_engineLabels.Count >= 64)
        {
            if (_engineLabelOrder.TryDequeue(out (string EngineType, int AdapterIndex) oldest))
            {
                _engineLabels.Remove(oldest);
            }
        }

        _engineLabels[key] = label;
        _engineLabelOrder.Enqueue(key);
        return label;
    }

    private unsafe void ReadAdapterMemoryCounter(nint counter, Dictionary<(uint High, uint Low), long> target)
    {
        if (!TryReadCounterArray(counter, out PdhFmtCounterValueItem* items, out uint count))
        {
            return;
        }

        for (uint i = 0; i < count; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref items[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !double.IsFinite(item.Value.DoubleValue))
            {
                continue;
            }

            if (TryParseLuidInstance(NameSpan(item.Name), out uint high, out uint low))
            {
                target[(high, low)] = (long)Math.Max(0, item.Value.DoubleValue);
            }
        }
    }

    private unsafe NpuMetrics ReadNpu(nint npuCounter, bool pdhAvailable, long nowUnixMs)
    {
        if (!pdhAvailable || npuCounter == 0)
        {
            return NpuMetrics.Unavailable;
        }

        if (!TryReadCounterArray(npuCounter, out PdhFmtCounterValueItem* items, out uint count) || count == 0)
        {
            return new NpuMetrics { IsPresent = true, Name = "NPU" };
        }

        double max = 0;
        string? engine = null;
        bool found = false;
        for (uint i = 0; i < count; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref items[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !double.IsFinite(item.Value.DoubleValue))
            {
                continue;
            }

            double value = item.Value.DoubleValue;
            if (!found || value > max)
            {
                found = true;
                max = value;
                ReadOnlySpan<char> name = NameSpan(item.Name);
                engine = TryParseEngineType(name, out int engineStart, out int engineLength)
                    ? EngineTypeName(name.Slice(engineStart, engineLength))
                    : "NPU";
            }
        }

        return new NpuMetrics
        {
            IsPresent = true,
            Name = "NPU",
            EngineName = engine,
            UtilizationPercent = found
                ? MetricValue<double>.Valid(Math.Clamp(max, 0d, 100d), MetricSource.Pdh, nowUnixMs)
                : MetricValue<double>.Unavailable(MetricSource.Pdh),
        };
    }

    private void InitializePdh()
    {
        PdhSession? session = null;
        try
        {
            session = CreateSession();
        }
        catch (Exception)
        {
            session?.Dispose();
            session = null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                session?.Dispose();
                return;
            }

            _session = session;
            _pdhInitialized = session is not null;
            if (session is null)
            {
                // Initialization failure is retried after a bounded backoff instead of locking the
                // source into a permanently uninitialized state.
                _initStarted = false;
                _nextInitAttemptMs = Environment.TickCount64 + 5000;
            }
        }
    }

    private PdhSession? CreateSession()
    {
        if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) != 0 || query == 0)
        {
            return null;
        }

        var session = new PdhSession(query)
        {
            Engine = AddCounter(query, EngineCounterPath),
            ProcessDedicated = AddCounter(query, ProcessDedicatedPath),
            ProcessShared = AddCounter(query, ProcessSharedPath),
            AdapterDedicated = AddCounter(query, AdapterDedicatedPath),
            AdapterShared = AddCounter(query, AdapterSharedPath),
            Npu = AddCounter(query, NpuCounterPath),
        };
        return session;
    }

    private static nint AddCounter(nint query, string path)
    {
        if (query == 0)
        {
            return 0;
        }

        return NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) == 0 ? counter : 0;
    }

    private sealed class PdhSession : IDisposable
    {
        public PdhSession(nint query) => Query = query;

        public nint Query { get; private set; }

        public nint Engine { get; init; }

        public nint ProcessDedicated { get; init; }

        public nint ProcessShared { get; init; }

        public nint AdapterDedicated { get; init; }

        public nint AdapterShared { get; init; }

        public nint Npu { get; init; }

        public void Dispose()
        {
            if (Query != 0)
            {
                NativeMethods.PdhCloseQuery(Query);
                Query = 0;
            }
        }
    }

    private unsafe bool TryReadCounterArray(nint counter, out PdhFmtCounterValueItem* items, out uint itemCount)
    {
        items = null;
        itemCount = 0;
        if (counter == 0)
        {
            return false;
        }

        uint bufferSize = 0;
        uint count = 0;
        uint status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref count, 0);
        if (status != PdhMoreData || bufferSize == 0 || bufferSize > 8 * 1024 * 1024)
        {
            return false;
        }

        EnsureScratch(bufferSize);
        status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref count, _scratch);
        if (status != 0)
        {
            return false;
        }

        items = (PdhFmtCounterValueItem*)_scratch;
        itemCount = count;
        return true;
    }

    private unsafe void EnsureScratch(uint bytes)
    {
        if ((nuint)bytes <= _scratchSize)
        {
            return;
        }

        nint next = (nint)NativeMemory.Alloc(bytes);
        if (next == 0)
        {
            throw new OutOfMemoryException("Unable to allocate PDH counter buffer.");
        }

        if (_scratch != 0)
        {
            NativeMemory.Free((void*)_scratch);
        }

        _scratch = next;
        _scratchSize = bytes;
    }

    private static unsafe ReadOnlySpan<char> NameSpan(nint name)
    {
        char* pointer = (char*)name;
        int length = 0;
        while (pointer[length] != '\0')
        {
            length++;
        }

        return new ReadOnlySpan<char>(pointer, length);
    }

    private static ReadOnlySpan<char> NextToken(ReadOnlySpan<char> text, ref int position)
    {
        NextTokenRange(text, ref position, out int start, out int length);
        return text.Slice(start, length);
    }

    private static void NextTokenRange(ReadOnlySpan<char> text, ref int position, out int start, out int length)
    {
        while (position < text.Length && text[position] == '_')
        {
            position++;
        }

        start = position;
        while (position < text.Length && text[position] != '_')
        {
            position++;
        }

        length = position - start;
    }

    private static bool TokenEquals(ReadOnlySpan<char> token, ReadOnlySpan<char> expected) =>
        token.Equals(expected, StringComparison.OrdinalIgnoreCase);

    internal static bool TryParseEngineInstance(
        ReadOnlySpan<char> name,
        out uint pid,
        out uint luidHigh,
        out uint luidLow,
        out uint engineOrdinal,
        out int engineTypeStart,
        out int engineTypeLength) =>
        TryParseEngineInstance(
            name,
            out pid,
            out luidHigh,
            out luidLow,
            out _,
            out engineOrdinal,
            out engineTypeStart,
            out engineTypeLength);

    internal static bool TryParseEngineInstance(
        ReadOnlySpan<char> name,
        out uint pid,
        out uint luidHigh,
        out uint luidLow,
        out uint physOrdinal,
        out uint engineOrdinal,
        out int engineTypeStart,
        out int engineTypeLength)
    {
        pid = 0;
        luidHigh = 0;
        luidLow = 0;
        physOrdinal = 0;
        engineOrdinal = 0;
        engineTypeStart = 0;
        engineTypeLength = 0;
        bool hasPid = false;
        bool hasLuid = false;
        bool hasType = false;
        int position = 0;
        while (position < name.Length)
        {
            ReadOnlySpan<char> token = NextToken(name, ref position);
            if (token.IsEmpty)
            {
                continue;
            }

            if (TokenEquals(token, "pid".AsSpan()))
            {
                ReadOnlySpan<char> value = NextToken(name, ref position);
                if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
                {
                    return false;
                }

                hasPid = true;
            }
            else if (TokenEquals(token, "luid".AsSpan()))
            {
                ReadOnlySpan<char> high = NextToken(name, ref position);
                ReadOnlySpan<char> low = NextToken(name, ref position);
                if (!TryParseHex(high, out luidHigh) || !TryParseHex(low, out luidLow))
                {
                    return false;
                }

                hasLuid = true;
            }
            else if (TokenEquals(token, "phys".AsSpan()))
            {
                ReadOnlySpan<char> value = NextToken(name, ref position);
                if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out physOrdinal))
                {
                    return false;
                }
            }
            else if (TokenEquals(token, "eng".AsSpan()))
            {
                ReadOnlySpan<char> value = NextToken(name, ref position);
                uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out engineOrdinal);
            }
            else if (TokenEquals(token, "engtype".AsSpan()))
            {
                // engtype is the final token and may itself contain underscores ("jpeg_decode_0")
                // or spaces ("high priority 3d").
                int start = position;
                while (start < name.Length && name[start] == '_')
                {
                    start++;
                }

                engineTypeStart = start;
                engineTypeLength = name.Length - start;
                if (engineTypeLength == 0)
                {
                    return false;
                }

                hasType = true;
                break;
            }
        }

        return hasPid && hasLuid && hasType;
    }

    internal static bool TryParsePidAndLuid(ReadOnlySpan<char> name, out uint pid, out uint luidHigh, out uint luidLow)
    {
        pid = 0;
        luidHigh = 0;
        luidLow = 0;
        bool hasPid = false;
        bool hasLuid = false;
        int position = 0;
        while (position < name.Length)
        {
            ReadOnlySpan<char> token = NextToken(name, ref position);
            if (token.IsEmpty)
            {
                continue;
            }

            if (TokenEquals(token, "pid".AsSpan()))
            {
                ReadOnlySpan<char> value = NextToken(name, ref position);
                if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
                {
                    return false;
                }

                hasPid = true;
            }
            else if (TokenEquals(token, "luid".AsSpan()))
            {
                ReadOnlySpan<char> high = NextToken(name, ref position);
                ReadOnlySpan<char> low = NextToken(name, ref position);
                if (!TryParseHex(high, out luidHigh) || !TryParseHex(low, out luidLow))
                {
                    return false;
                }

                hasLuid = true;
            }
        }

        return hasPid && hasLuid;
    }

    internal static bool TryParseLuidInstance(ReadOnlySpan<char> name, out uint luidHigh, out uint luidLow)
    {
        luidHigh = 0;
        luidLow = 0;
        int position = 0;
        while (position < name.Length)
        {
            ReadOnlySpan<char> token = NextToken(name, ref position);
            if (token.IsEmpty)
            {
                continue;
            }

            if (TokenEquals(token, "luid".AsSpan()))
            {
                ReadOnlySpan<char> high = NextToken(name, ref position);
                ReadOnlySpan<char> low = NextToken(name, ref position);
                if (TryParseHex(high, out luidHigh) && TryParseHex(low, out luidLow))
                {
                    return true;
                }

                return false;
            }
        }

        return false;
    }

    private static bool TryParseEngineType(ReadOnlySpan<char> name, out int engineTypeStart, out int engineTypeLength)
    {
        engineTypeStart = 0;
        engineTypeLength = 0;
        int position = 0;
        while (position < name.Length)
        {
            ReadOnlySpan<char> token = NextToken(name, ref position);
            if (token.IsEmpty)
            {
                continue;
            }

            if (TokenEquals(token, "engtype".AsSpan()))
            {
                NextTokenRange(name, ref position, out engineTypeStart, out engineTypeLength);
                return engineTypeLength > 0;
            }
        }

        return false;
    }

    private string EngineTypeName(ReadOnlySpan<char> engineType)
    {
        if (TokenEquals(engineType, "3D".AsSpan()))
        {
            return "3D";
        }

        if (TokenEquals(engineType, "Copy".AsSpan()))
        {
            return "Copy";
        }

        if (TokenEquals(engineType, "VideoDecode".AsSpan()))
        {
            return "Video Decode";
        }

        if (TokenEquals(engineType, "VideoEncode".AsSpan()))
        {
            return "Video Encode";
        }

        if (TokenEquals(engineType, "VideoProcessing".AsSpan()))
        {
            return "Video Processing";
        }

        if (TokenEquals(engineType, "Compute".AsSpan()))
        {
            return "Compute";
        }

        if (TokenEquals(engineType, "Security".AsSpan()))
        {
            return "Security";
        }

        if (TokenEquals(engineType, "VR".AsSpan()))
        {
            return "VR";
        }

        string raw = engineType.ToString();
        if (_extraEngineTypes.TryGetValue(raw, out string? cached))
        {
            return cached;
        }

        string value = NormalizeEngineType(raw);
        if (_extraEngineTypes.Count >= 32 && _extraEngineTypeOrder.TryDequeue(out string? oldest))
        {
            _extraEngineTypes.Remove(oldest);
        }

        _extraEngineTypes[raw] = value;
        _extraEngineTypeOrder.Enqueue(raw);
        return value;
    }

    /// <summary>Normalizes PDH engtype tokens (e.g. "compute 0", "high priority 3d", "security_1") to Task Manager-style labels.</summary>
    internal static string NormalizeEngineType(string raw)
    {
        var builder = new StringBuilder(raw.Length + 4);
        int start = 0;
        for (int i = 0; i <= raw.Length; i++)
        {
            if (i < raw.Length && raw[i] != '_' && raw[i] != ' ')
            {
                continue;
            }

            if (i > start)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                ReadOnlySpan<char> token = raw.AsSpan(start, i - start);
                if (token.Equals("3d".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("3D");
                }
                else if (token.Equals("jpeg".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("JPEG");
                }
                else if (token.Equals("vr".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("VR");
                }
                else if (token.Equals("ofa".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("OFA");
                }
                else if (token.Equals("videodecode".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("Video Decode");
                }
                else if (token.Equals("videoencode".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("Video Encode");
                }
                else if (token.Equals("videoprocessing".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    builder.Append("Video Processing");
                }
                else if (char.IsDigit(token[0]))
                {
                    builder.Append(token);
                }
                else
                {
                    builder.Append(char.ToUpperInvariant(token[0]));
                    for (int c = 1; c < token.Length; c++)
                    {
                        builder.Append(char.ToLowerInvariant(token[c]));
                    }
                }
            }

            start = i + 1;
        }

        return builder.Length > 0 ? builder.ToString() : raw;
    }

    private static bool TryParseHex(ReadOnlySpan<char> token, out uint value)
    {
        if (token.StartsWith("0x".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            token = token[2..];
        }

        return uint.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    public unsafe void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            PdhSession? session = _session;
            _session = null;
            session?.Dispose();
            foreach (uint handle in _perfHandles.Values)
            {
                GpuPerfProbe.CloseAdapter(handle);
            }

            _perfHandles.Clear();

            if (_scratch != 0)
            {
                NativeMemory.Free((void*)_scratch);
                _scratch = 0;
                _scratchSize = 0;
            }
        }
    }
}
