using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// NT process snapshot (NtQuerySystemInformation SystemProcessInformation) plus system CPU/memory
/// counters. One system call per sample; no per-process OpenProcess on the hot path.
/// </summary>
public sealed unsafe class NativeProcessSnapshotSource : IProcessSnapshotSource, IDisposable
{
    private const int CpuInfoClass = 8;
    private const int SystemProcessInformationClass = 5;
    private const int ProcessorPowerInformationLevel = 11;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int ThreadStateWaiting = 5;
    private const int WaitReasonSuspended = 5;

    private readonly TimeProvider _timeProvider;
    private long[] _previousIdle = [];
    private long[] _previousKernel = [];
    private long[] _previousUser = [];
    private long _previousSystemIdle;
    private long _previousSystemKernel;
    private long _previousSystemUser;
    private bool _hasPreviousCpu;
    private double? _baseFrequencyMhz;
    private MetricSource _baseFrequencySource = MetricSource.Registry;
    private readonly int _logicalProcessors;
    private readonly CpuFrequencySampler _cpuFrequency;
    private PerformanceInformation _cachedPerformanceInfo;
    private bool _hasCachedPerformanceInfo;
    private long _performanceInfoNextRefreshTimestamp;
    private bool _disposed;
    private long? _installedMemoryBytes;
    private bool _installedMemoryLoaded;
    private readonly HashSet<uint> _visibleWindowPids = new();
    private readonly HashSet<uint> _hungWindowPids = new();
    private readonly ProcessFlagCache _flagCache;
    private readonly Dictionary<uint, string> _nameCache = new();
    private readonly Lock _readGate = new();
    private readonly CpuTopology _topology;
    private byte[] _processBuffer = [];
    private RawProcessSample[] _sampleBuffer = new RawProcessSample[512];
    private byte[] _cpuBuffer = [];
    private byte[] _frequencyBuffer = [];

    public NativeProcessSnapshotSource(TimeProvider? timeProvider = null)
        : this(timeProvider, new ProcessImagePathResolver())
    {
    }

    internal NativeProcessSnapshotSource(TimeProvider? timeProvider, ProcessImagePathResolver paths)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _flagCache = new ProcessFlagCache(_timeProvider, paths);
        _topology = CpuTopologyProbe.Get();
        _logicalProcessors = Math.Max(_topology.LogicalProcessors, Environment.ProcessorCount);
        _cpuFrequency = new CpuFrequencySampler(_logicalProcessors);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cpuFrequency.Dispose();
    }

    public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // The source is owned by the sampler; the lock also protects standalone/fallback
            // instances (actions/connections without a shared snapshot store) from overlapping reads.
            lock (_readGate)
            {
                return ValueTask.FromResult(ReadCore());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<RawProcessBatch>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "nt-snapshot"));
        }
    }

    private Result<RawProcessBatch> ReadCore()
    {
        long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        long monotonicMs = (long)(_timeProvider.GetTimestamp() / (double)_timeProvider.TimestampFrequency * 1000d);

        byte[] buffer = _processBuffer.Length > 0 ? _processBuffer : new byte[256 * 1024];
        try
        {
            while (true)
            {
                int status;
                int processIndex = 0;
                bool hasIdleProcess = false;
                long memoryCompressionBytes = 0;
                fixed (byte* basePtr = buffer)
                {
                    // Keep the buffer pinned from the kernel query through parsing: SYSTEM_PROCESS_INFORMATION
                    // entries contain absolute pointers into this buffer, so a GC move between the query and
                    // parse would leave dangling pointers (especially when sampling runs alongside other sources).
                    status = NativeMethods.NtQuerySystemInformation(SystemProcessInformationClass, basePtr, buffer.Length, out _);
                    if (status == 0)
                    {
                        WindowsNative.FillWindowStates(_visibleWindowPids, _hungWindowPids);
                        int limit = buffer.Length;
                        // One traversal: parse directly into a reused sample buffer (grown as needed)
                        // instead of counting first and allocating a fresh RawProcessSample[] every tick.
                        int offset = 0;
                        while (offset + sizeof(SystemProcessInformation) <= limit)
                        {
                            var entry = (SystemProcessInformation*)(basePtr + offset);
                            uint pid = (uint)entry->UniqueProcessId;
                            if (pid == 0)
                            {
                                hasIdleProcess = true;
                            }

                            string name = ReadImageName(entry, pid);
                            if (IsMemoryCompressionProcess(name))
                            {
                                memoryCompressionBytes += (long)entry->WorkingSetSize;
                            }

                            bool suspended = IsProcessSuspended(entry, basePtr + offset, limit - offset);
                            long createTime = entry->CreateTime;
                            long cpuTime = entry->UserTime + entry->KernelTime;
                            var key = new ProcessKey(pid, createTime);
                            bool visibleWindow = _visibleWindowPids.Contains(pid);
                            bool hungWindow = _hungWindowPids.Contains(pid);
                            ProcessFlagState flagState = pid is 0 or 4
                                ? new ProcessFlagState(IsProtected: true, IsEfficiencyMode: false)
                                : _flagCache.Get(key, name, visibleWindow, nowUnixMs);

                            if (processIndex >= _sampleBuffer.Length)
                            {
                                Array.Resize(ref _sampleBuffer, _sampleBuffer.Length * 2);
                            }

                            _sampleBuffer[processIndex++] = new RawProcessSample(
                                key,
                                (uint)entry->InheritedFromUniqueProcessId,
                                name,
                                null,
                                cpuTime,
                                (int)entry->NumberOfThreads,
                                (int)entry->HandleCount,
                                entry->BasePriority,
                                (int)entry->SessionId,
                                entry->WorkingSetPrivateSize,
                                (long)entry->WorkingSetSize,
                                (long)entry->PagefileUsage,
                                entry->ReadTransferCount,
                                entry->WriteTransferCount,
                                entry->OtherTransferCount,
                                entry->ReadOperationCount,
                                entry->WriteOperationCount,
                                entry->OtherOperationCount,
                                flagState.IsProtected,
                                suspended,
                                flagState.IsEfficiencyMode,
                                visibleWindow,
                                CycleTime: (long)Math.Min(entry->CycleTime, long.MaxValue),
                                IsHung: hungWindow,
                                Is32Bit: flagState.Is32Bit);

                            if (entry->NextEntryOffset == 0)
                            {
                                break;
                            }

                            offset += (int)entry->NextEntryOffset;
                            if (entry->NextEntryOffset < sizeof(SystemProcessInformation))
                            {
                                break;
                            }
                        }
                    }
                }

                if (status == 0)
                {
                    // PID 0 is the kernel idle loop, not a runnable process: keep its raw row for
                    // idle-time accounting but exclude it from the displayed process count.
                    int displayedProcessCount = Math.Max(0, processIndex - (hasIdleProcess ? 1 : 0));
                    (CpuSystemMetrics cpu, MemorySystemMetrics memory) = ReadSystemCounters(nowUnixMs, displayedProcessCount, memoryCompressionBytes);
                    // The parse workspace is recycled only after the batch owns an immutable copy,
                    // so a later sample can never overwrite data still read by a slow consumer.
                    RawProcessSample[] published = GC.AllocateUninitializedArray<RawProcessSample>(processIndex);
                    Array.Copy(_sampleBuffer, published, processIndex);
                    return Result<RawProcessBatch>.Success(new RawProcessBatch(published, cpu, memory, nowUnixMs, monotonicMs)
                    {
                        ProcessCount = processIndex,
                    });
                }

                if (status != StatusInfoLengthMismatch)
                {
                    return Result<RawProcessBatch>.Failure(WinTaskErrorCodes.SourceFailed, $"NtQuerySystemInformation 0x{status:X8}", "nt-snapshot");
                }

                if (buffer.Length >= 64 * 1024 * 1024)
                {
                    return Result<RawProcessBatch>.Failure(WinTaskErrorCodes.SourceFailed, "process snapshot buffer exceeded 64 MB", "nt-snapshot");
                }

                buffer = new byte[buffer.Length * 2];
            }
        }
        finally
        {
            _processBuffer = buffer;
        }
    }

    internal void NotifyEfficiencyModeChanged(ProcessKey key, bool enabled) => _flagCache.SetEfficiencyMode(key, enabled);

    private string ReadImageName(SystemProcessInformation* entry, uint pid)
    {
        if (entry->ImageName.Buffer != 0 && entry->ImageName.Length > 0)
        {
            int length = entry->ImageName.Length / 2;
            if (length > 0 && length < 512)
            {
                var span = new ReadOnlySpan<char>((char*)entry->ImageName.Buffer, length);
                if (_nameCache.TryGetValue(pid, out string? cached)
                    && cached.Length == length
                    && span.SequenceEqual(cached.AsSpan()))
                {
                    return cached;
                }

                string name = span.ToString();
                if (_nameCache.Count >= 4096)
                {
                    _nameCache.Clear();
                }

                _nameCache[pid] = name;
                return name;
            }
        }

        return pid switch
        {
            0 => "System Idle Process",
            4 => "System",
            _ => "unknown",
        };
    }

    private static bool IsProcessSuspended(SystemProcessInformation* entry, byte* entryStart, int remaining)
    {
        uint threadCount = entry->NumberOfThreads;
        if (threadCount == 0)
        {
            return false;
        }

        int threadSize = sizeof(SystemThreadInformation);
        int available = remaining - sizeof(SystemProcessInformation);
        if (available < 0 || threadCount > (uint)(available / threadSize))
        {
            return false;
        }

        byte* threads = entryStart + sizeof(SystemProcessInformation);
        for (uint i = 0; i < threadCount; i++)
        {
            var thread = (SystemThreadInformation*)(threads + i * (uint)threadSize);
            if (thread->ThreadState != ThreadStateWaiting || thread->WaitReason != WaitReasonSuspended)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMemoryCompressionProcess(string name) =>
        name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase)
        || name.Equals("MemCompression", StringComparison.OrdinalIgnoreCase);

    private (CpuSystemMetrics Cpu, MemorySystemMetrics Memory) ReadSystemCounters(long nowUnixMs, int processCount, long memoryCompressionBytes)
    {
        CpuTopology topology = _topology;
        int cores = Math.Max(topology.LogicalProcessors, Environment.ProcessorCount);
        ReadFrequency(
            nowUnixMs,
            out MetricValue<double> currentFrequency,
            out MetricValue<double> baseFrequency,
            out double?[]? coreFrequencies);

        double? total = null;
        double? kernel = null;
        double? user = null;
        CpuCoreSample[] coreSamples = [];
        IReadOnlyList<CpuNumaNodeSample> numaSamples = Array.Empty<CpuNumaNodeSample>();

        int cpuBufferSize = cores * sizeof(SystemProcessorPerformanceInformation);
        byte[]? cpuBuffer = null;
        if (cpuBufferSize <= 65536)
        {
            if (_cpuBuffer.Length < cpuBufferSize)
            {
                _cpuBuffer = new byte[Math.Max(cpuBufferSize, 4096)];
            }

            cpuBuffer = _cpuBuffer;
        }

        if (cpuBuffer is not null)
        {
            fixed (byte* ptr = cpuBuffer)
            {
                int status = NativeMethods.NtQuerySystemInformation(CpuInfoClass, ptr, cpuBufferSize, out _);
                if (status == 0)
                {
                    var current = (SystemProcessorPerformanceInformation*)ptr;
                    if (_previousIdle.Length != cores)
                    {
                        _previousIdle = new long[cores];
                        _previousKernel = new long[cores];
                        _previousUser = new long[cores];
                    }
                    else
                    {
                        double idleDelta = 0;
                        double kernelDelta = 0;
                        double userDelta = 0;
                        var coreList = new CpuCoreSample[cores];
                        bool any = false;
                        for (int i = 0; i < cores; i++)
                        {
                            double? frequencyMhz = coreFrequencies is not null && i < coreFrequencies.Length ? coreFrequencies[i] : null;
                            if (TryComputeCoreUtilization(
                                    _previousIdle[i],
                                    _previousKernel[i],
                                    _previousUser[i],
                                    current[i].IdleTime,
                                    current[i].KernelTime,
                                    current[i].UserTime,
                                    out double busy,
                                    out long dIdle,
                                    out long dKernel,
                                    out long dUser))
                            {
                                coreList[i] = new CpuCoreSample(i, busy, frequencyMhz);
                                idleDelta += dIdle;
                                kernelDelta += dKernel;
                                userDelta += dUser;
                                any = true;
                            }
                            else
                            {
                                // Counter rollover or an offline/tickless core without a usable delta is
                                // missing data, not a real 0% sample.
                                coreList[i] = new CpuCoreSample(i, null, frequencyMhz);
                            }
                        }

                        coreSamples = coreList;
                        if (any)
                        {
                            double sumTotal = kernelDelta + userDelta;
                            if (sumTotal > 0)
                            {
                                total = Math.Clamp((sumTotal - idleDelta) / sumTotal * 100d, 0d, 100d);
                                kernel = Math.Clamp((kernelDelta - idleDelta) / sumTotal * 100d, 0d, 100d);
                                user = Math.Clamp(userDelta / sumTotal * 100d, 0d, 100d);
                            }
                        }
                    }

                    for (int i = 0; i < cores; i++)
                    {
                        _previousIdle[i] = current[i].IdleTime;
                        _previousKernel[i] = current[i].KernelTime;
                        _previousUser[i] = current[i].UserTime;
                    }
                }
            }
        }

        // Fallback to GetSystemTimes when per-processor query fails; values still require two samples.
        if (_previousIdle.Length == 0 && NativeMethods.GetSystemTimes(out long idle, out long kern, out long usr) != 0)
        {
            if (_hasPreviousCpu)
            {
                long dIdle = idle - _previousSystemIdle;
                long dKernel = kern - _previousSystemKernel;
                long dUser = usr - _previousSystemUser;
                long sumTotal = dKernel + dUser;
                if (sumTotal > 0 && dIdle >= 0 && dKernel >= 0 && dUser >= 0)
                {
                    total = Math.Clamp((sumTotal - dIdle) / (double)sumTotal * 100d, 0d, 100d);
                    kernel = Math.Clamp((dKernel - dIdle) / (double)sumTotal * 100d, 0d, 100d);
                    user = Math.Clamp(dUser / (double)sumTotal * 100d, 0d, 100d);
                }
            }

            _previousSystemIdle = idle;
            _previousSystemKernel = kern;
            _previousSystemUser = usr;
            _hasPreviousCpu = true;
        }

        if (coreSamples.Length > 0 && topology.NumaNodes is > 0)
        {
            var nodes = new List<CpuNumaNodeSample>();
            int nodeCount = Math.Min(topology.NumaNodes.Value, 64);
            for (ushort node = 0; node < nodeCount; node++)
            {
                if (NativeMethods.GetNumaNodeProcessorMask(node, out ulong mask) != 0 && mask != 0)
                {
                    double sum = 0;
                    int count = 0;
                    for (int i = 0; i < coreSamples.Length && i < 64; i++)
                    {
                        if ((mask & (1UL << i)) != 0 && coreSamples[i].UtilizationPercent is { } utilization)
                        {
                            sum += utilization;
                            count++;
                        }
                    }

                    if (count > 0)
                    {
                        nodes.Add(new CpuNumaNodeSample(node, sum / count));
                    }
                }
            }

            numaSamples = nodes;
        }

        MetricSource cpuSource = MetricSource.NtSnapshot;
        var cpuMetrics = new CpuSystemMetrics
        {
            TotalPercent = total is null ? MetricValue<double>.Unavailable(cpuSource) : MetricValue<double>.Valid(total.Value, cpuSource, nowUnixMs),
            KernelPercent = kernel is null ? MetricValue<double>.Unavailable(cpuSource) : MetricValue<double>.Valid(kernel.Value, cpuSource, nowUnixMs),
            UserPercent = user is null ? MetricValue<double>.Unavailable(cpuSource) : MetricValue<double>.Valid(user.Value, cpuSource, nowUnixMs),
            Cores = coreSamples,
            NumaNodes = numaSamples,
            CurrentFrequencyMhz = currentFrequency,
            BaseFrequencyMhz = baseFrequency,
            LogicalProcessorCount = cores,
            PhysicalCoreCount = topology.PhysicalCores,
            ProcessCount = processCount,
            UptimeSeconds = (long)(NativeMethods.GetTickCount64() / 1000UL),
        };

        return (cpuMetrics, ReadMemory(nowUnixMs, memoryCompressionBytes));
    }

    internal static bool TryComputeCoreUtilization(
        long previousIdle,
        long previousKernel,
        long previousUser,
        long idle,
        long kernel,
        long user,
        out double utilization,
        out long idleDelta,
        out long kernelDelta,
        out long userDelta)
    {
        utilization = 0;
        idleDelta = idle - previousIdle;
        kernelDelta = kernel - previousKernel;
        userDelta = user - previousUser;
        if (idleDelta < 0 || kernelDelta < 0 || userDelta < 0)
        {
            return false;
        }

        long totalDelta = kernelDelta + userDelta;
        if (totalDelta <= 0)
        {
            return false;
        }

        utilization = Math.Clamp((totalDelta - idleDelta) / (double)totalDelta * 100d, 0d, 100d);
        return true;
    }

    /// <summary>
    /// Resolves the static base frequency once per process lifetime in the fixed priority order:
    /// registry ~MHz → PDH Processor Frequency average → ProcessorPowerInformation.MaxMhz average.
    /// </summary>
    internal static (double? Mhz, MetricSource Source) ResolveBaseFrequencyMhz(double? registryMhz, double? pdhMhz, double? maxMhz)
    {
        if (registryMhz is > 0 && double.IsFinite(registryMhz.Value))
        {
            return (registryMhz.Value, MetricSource.Registry);
        }

        if (pdhMhz is > 0 && double.IsFinite(pdhMhz.Value))
        {
            return (pdhMhz.Value, MetricSource.Pdh);
        }

        if (maxMhz is > 0 && double.IsFinite(maxMhz.Value))
        {
            return (maxMhz.Value, MetricSource.Win32);
        }

        return (null, MetricSource.Registry);
    }

    private void ReadFrequency(
        long nowUnixMs,
        out MetricValue<double> currentFrequency,
        out MetricValue<double> baseFrequency,
        out double?[]? coreFrequencies)
    {
        double? win32CurrentMhz = null;
        double? win32MaxMhz = null;
        int cores = Math.Max(_logicalProcessors, Environment.ProcessorCount);
        int size = cores * sizeof(ProcessorPowerInformation);
        if (size > 0 && size <= 65536)
        {
            if (_frequencyBuffer.Length < size)
            {
                _frequencyBuffer = new byte[Math.Max(size, 1024)];
            }

            byte[] buffer = _frequencyBuffer;
            fixed (byte* ptr = buffer)
            {
                if (NativeMethods.CallNtPowerInformation(ProcessorPowerInformationLevel, null, 0, ptr, (uint)size) == 0)
                {
                    var infos = (ProcessorPowerInformation*)ptr;
                    double sumCurrent = 0;
                    double sumMax = 0;
                    int countCurrent = 0;
                    int countMax = 0;
                    for (int i = 0; i < cores; i++)
                    {
                        if (double.IsFinite(infos[i].CurrentMhz) && infos[i].CurrentMhz > 0)
                        {
                            sumCurrent += infos[i].CurrentMhz;
                            countCurrent++;
                        }

                        if (double.IsFinite(infos[i].MaxMhz) && infos[i].MaxMhz > 0)
                        {
                            sumMax += infos[i].MaxMhz;
                            countMax++;
                        }
                    }

                    if (countCurrent > 0)
                    {
                        win32CurrentMhz = sumCurrent / countCurrent;
                    }

                    if (countMax > 0)
                    {
                        win32MaxMhz = sumMax / countMax;
                    }
                }
            }
        }

        double? registryBaseMhz = _baseFrequencyMhz is null ? ReadRegistryBaseMhz() : null;
        _cpuFrequency.EnsureStarted(_baseFrequencyMhz ?? registryBaseMhz ?? win32MaxMhz);
        long nowTimestamp = Stopwatch.GetTimestamp();
        bool hasFresh = _cpuFrequency.TryGetFresh(nowTimestamp, CpuFrequencyFreshness.MaxAgeMs, out CpuFrequencySnapshot? fresh) && fresh is not null;

        if (_baseFrequencySource != MetricSource.Registry
            && fresh?.MeasuredBaseMhz is { } measuredBase
            && measuredBase > 0
            && double.IsFinite(measuredBase)
            && (_baseFrequencyMhz is null || _baseFrequencySource != MetricSource.Pdh))
        {
            // Win32 MaxMhz is only a temporary fallback: upgrade to the PDH-measured base frequency
            // when it arrives, without replacing an explicit registry/PDH value.
            _baseFrequencyMhz = measuredBase;
            _baseFrequencySource = MetricSource.Pdh;
            _cpuFrequency.EnsureStarted(measuredBase);
        }
        else if (_baseFrequencyMhz is null)
        {
            (double? resolved, MetricSource source) = ResolveBaseFrequencyMhz(registryBaseMhz, fresh?.MeasuredBaseMhz, win32MaxMhz);
            if (resolved is not null)
            {
                _baseFrequencyMhz = resolved;
                _baseFrequencySource = source;
                _cpuFrequency.EnsureStarted(resolved.Value);
            }
        }

        baseFrequency = _baseFrequencyMhz is { } baseMhz && double.IsFinite(baseMhz) && baseMhz > 0
            ? MetricValue<double>.Valid(baseMhz, _baseFrequencySource, nowUnixMs)
            : MetricValue<double>.Unavailable(MetricSource.Registry);

        coreFrequencies = null;
        double? currentMhz = null;
        MetricSource currentSource = MetricSource.Win32;
        if (hasFresh && fresh is not null)
        {
            if (fresh.TotalMhz is { } totalMhz && double.IsFinite(totalMhz) && totalMhz > 0)
            {
                // Match Windows Task Manager's "Speed": _Total Processor Frequency ×
                // _Total % Processor Performance / 100 (the _Total counter is not an arithmetic
                // mean of the per-core counters under active P-state/turbo variation).
                currentMhz = totalMhz;
                currentSource = MetricSource.Pdh;
                coreFrequencies = fresh.Values;
            }
            else
            {
                double sum = 0;
                int count = 0;
                for (int i = 0; i < fresh.Values.Length; i++)
                {
                    if (fresh.Values[i] is { } mhz && double.IsFinite(mhz) && mhz > 0)
                    {
                        sum += mhz;
                        count++;
                    }
                }

                if (count > 0)
                {
                    currentMhz = sum / count;
                    coreFrequencies = fresh.Values;
                    currentSource = MetricSource.Pdh;
                }
            }
        }

        if (currentMhz is null)
        {
            currentMhz = win32CurrentMhz;
            currentSource = MetricSource.Win32;
        }

        currentFrequency = currentMhz is { } value && double.IsFinite(value) && value > 0
            ? MetricValue<double>.Estimated(value, currentSource, nowUnixMs)
            : MetricValue<double>.Unavailable(currentSource);
    }

    private static double? ReadRegistryBaseMhz()
    {
        try
        {
            object? value = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
            if (value is int mhz && mhz > 0)
            {
                return mhz;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Registry fallback is optional.
        }

        return null;
    }

    private MemorySystemMetrics ReadMemory(long nowUnixMs, long memoryCompressionBytes)
    {
        var status = new MemoryStatusEx { Length = (uint)sizeof(MemoryStatusEx) };
        if (NativeMethods.GlobalMemoryStatusEx(ref status) == 0)
        {
            return MemorySystemMetrics.Unavailable;
        }

        long total = (long)status.TotalPhys;
        long available = (long)status.AvailPhys;
        long used = Math.Max(0, total - available);

        long? commitTotal = null;
        long? commitLimit = null;
        long? cached = null;
        long? modified = null;
        long? standby = null;
        long? free = null;
        long? pagedPool = null;
        long? nonPagedPool = null;

        // GetPerformanceInfo takes several milliseconds on Windows; refresh it on each real sampling
        // tick (>=500 ms apart) so commit/cache/pool stay live without charging burst snapshot reads.
        long nowTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_hasCachedPerformanceInfo || nowTimestamp >= _performanceInfoNextRefreshTimestamp)
        {
            var perf = new PerformanceInformation { Cb = (uint)sizeof(PerformanceInformation) };
            if (NativeMethods.GetPerformanceInfo(ref perf, (uint)sizeof(PerformanceInformation)) != 0)
            {
                _cachedPerformanceInfo = perf;
                _hasCachedPerformanceInfo = true;
            }

            _performanceInfoNextRefreshTimestamp = nowTimestamp + (System.Diagnostics.Stopwatch.Frequency / 2);
        }

        if (_hasCachedPerformanceInfo)
        {
            PerformanceInformation perf = _cachedPerformanceInfo;
            long pageSize = perf.PageSize;
            commitTotal = (long)perf.CommitTotal * pageSize;
            commitLimit = (long)perf.CommitLimit * pageSize;
            cached = (long)perf.SystemCache * pageSize;
            pagedPool = (long)perf.KernelPaged * pageSize;
            nonPagedPool = (long)perf.KernelNonpaged * pageSize;
        }

        // Task Manager "Cached" is Modified + Standby (all priorities), not GetPerformanceInfo.SystemCache.
        long listPageSize = _hasCachedPerformanceInfo ? _cachedPerformanceInfo.PageSize : Environment.SystemPageSize;
        if (listPageSize > 0 && TryReadMemoryListBreakdown(listPageSize) is { } breakdown)
        {
            cached = breakdown.CachedBytes;
            modified = breakdown.ModifiedBytes;
            standby = breakdown.StandbyBytes;
            free = breakdown.FreeBytes;
        }

        if (!_installedMemoryLoaded)
        {
            _installedMemoryLoaded = true;
            _installedMemoryBytes = NativeMethods.GetPhysicallyInstalledSystemMemory(out ulong installedKb) != 0 && installedKb > 0
                ? (long)installedKb * 1024
                : null;
        }

        long? hardwareReserved = null;
        if (_installedMemoryBytes is { } installedBytes && installedBytes > total)
        {
            hardwareReserved = installedBytes - total;
        }

        return new MemorySystemMetrics
        {
            TotalBytes = MetricValue<long>.Valid(total, MetricSource.Win32, nowUnixMs),
            AvailableBytes = MetricValue<long>.Valid(available, MetricSource.Win32, nowUnixMs),
            UsedBytes = MetricValue<long>.Valid(used, MetricSource.Win32, nowUnixMs),
            // The compressed store lives in the "Memory Compression" process working set; absence of
            // that process means memory compression is not active and Task Manager reports 0 MB.
            CompressedBytes = MetricValue<long>.Valid(Math.Max(0L, memoryCompressionBytes), MetricSource.Win32, nowUnixMs),
            ModifiedBytes = NullableMetric(modified, nowUnixMs),
            StandbyBytes = NullableMetric(standby, nowUnixMs),
            FreeBytes = NullableMetric(free, nowUnixMs),
            CommitTotalBytes = NullableMetric(commitTotal, nowUnixMs),
            CommitLimitBytes = NullableMetric(commitLimit, nowUnixMs),
            CachedBytes = NullableMetric(cached, nowUnixMs),
            PagedPoolBytes = NullableMetric(pagedPool, nowUnixMs),
            NonPagedPoolBytes = NullableMetric(nonPagedPool, nowUnixMs),
            HardwareReservedBytes = NullableMetric(hardwareReserved, nowUnixMs),
        };
    }

    internal readonly record struct MemoryListBreakdown(long ModifiedBytes, long StandbyBytes, long FreeBytes, long CachedBytes);

    internal static long? TryReadCachedBytes(long pageSize) => TryReadMemoryListBreakdown(pageSize)?.CachedBytes;

    internal static MemoryListBreakdown? TryReadMemoryListBreakdown(long pageSize)
    {
        if (pageSize <= 0)
        {
            return null;
        }

        // SYSTEM_MEMORY_LIST_INFORMATION (class 80) is 176 bytes on Windows 10/11 (22 pointers):
        // ZeroedPageCount, FreePageCount, ModifiedPageCount, ModifiedNoWritePageCount,
        // BadPageCount, then eight PageCountByPriority standby buckets. Query the full structure,
        // then read only the 13 leading counters used here.
        ulong* values = stackalloc ulong[22];
        int status = NativeMethods.NtQuerySystemInformation(80, values, 22 * sizeof(ulong), out int returned);
        if (status != 0 || returned < 13 * sizeof(ulong))
        {
            return null;
        }

        return ComputeMemoryListBreakdown(new ReadOnlySpan<ulong>(values, 13), pageSize);
    }

    internal static long? ComputeCachedBytes(ReadOnlySpan<ulong> memoryList, long pageSize) =>
        ComputeMemoryListBreakdown(memoryList, pageSize)?.CachedBytes;

    internal static MemoryListBreakdown? ComputeMemoryListBreakdown(ReadOnlySpan<ulong> memoryList, long pageSize)
    {
        if (pageSize <= 0 || memoryList.Length < 13)
        {
            return null;
        }

        ulong modifiedPages;
        ulong standbyPages;
        ulong freePages;
        ulong cachedPages;
        try
        {
            checked
            {
                modifiedPages = memoryList[2] + memoryList[3];
                standbyPages = 0;
                for (int i = 5; i <= 12; i++)
                {
                    standbyPages += memoryList[i];
                }

                freePages = memoryList[0] + memoryList[1];
                cachedPages = modifiedPages + standbyPages;
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        ulong maxPages = (ulong)long.MaxValue / (ulong)pageSize;
        if (cachedPages == 0
            || modifiedPages > maxPages
            || standbyPages > maxPages
            || freePages > maxPages
            || cachedPages > maxPages)
        {
            return null;
        }

        ulong bytesPerPage = (ulong)pageSize;
        return new MemoryListBreakdown(
            (long)(modifiedPages * bytesPerPage),
            (long)(standbyPages * bytesPerPage),
            (long)(freePages * bytesPerPage),
            (long)(cachedPages * bytesPerPage));
    }

    private static MetricValue<long> NullableMetric(long? value, long nowUnixMs) =>
        value is null ? MetricValue<long>.Unavailable(MetricSource.Win32) : MetricValue<long>.Valid(value.Value, MetricSource.Win32, nowUnixMs);
}
