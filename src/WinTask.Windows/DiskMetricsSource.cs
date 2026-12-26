using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Per-physical-disk metrics: activity, throughput, average response time and queue length from
/// cached PDH PhysicalDisk counters, combined with volume/device metadata from standard IOCTLs.
/// </summary>
public sealed class DiskMetricsSource : IDiskSource, IRateBaselineSource, IDisposable
{
    private const string IdleTimePath = @"\PhysicalDisk(*)\% Idle Time";
    private const string ReadBytesPath = @"\PhysicalDisk(*)\Disk Read Bytes/sec";
    private const string WriteBytesPath = @"\PhysicalDisk(*)\Disk Write Bytes/sec";
    private const string LatencyPath = @"\PhysicalDisk(*)\Avg. Disk sec/Transfer";
    private const string QueuePath = @"\PhysicalDisk(*)\Current Disk Queue Length";

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private bool _initStarted;
    private bool _pdhInitialized;
    private bool _disposed;
    private PdhSession? _session;
    private byte[]? _pdhScratch;
    private List<DiskTopologyEntry>? _topology;
    private long _topologyRefreshAtMs;
    private bool _skipRatesOnce;

    private sealed record DiskTopologyEntry(int Number, DiskDeviceInfo Info, List<VolumeRecord> Volumes);

    public DiskMetricsSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Marks the next PDH collection as a new baseline: rates are reported Unavailable while the
    /// query still advances its internal counters (plan §3.1.3 baseline reset).
    /// </summary>
    public void ResetBaseline()
    {
        lock (_gate)
        {
            _skipRatesOnce = true;
        }
    }

    public ValueTask<Result<IReadOnlyList<DiskDeviceMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(Result<IReadOnlyList<DiskDeviceMetrics>>.Failure(WinTaskErrorCodes.InvalidState, "disk source disposed", "disk"));
            }

            if (!_initStarted)
            {
                _initStarted = true;
                // The first PhysicalDisk(*) PDH counter add can block for ~500 ms while PDH
                // enumerates disk instances. Initialize off the sampling/UI critical path; the
                // first sample keeps topology/mount metadata and reports PDH rates as unavailable.
                _ = DedicatedAsync.RunAsync(InitializePdh);
            }

            try
            {
                return ValueTask.FromResult(ReadCore());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ValueTask.FromResult(Result<IReadOnlyList<DiskDeviceMetrics>>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "disk"));
            }
        }
    }

    private Result<IReadOnlyList<DiskDeviceMetrics>> ReadCore()
    {
        long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        PdhSession? session = _session;
        bool pdhCollected = _pdhInitialized
            && session is not null
            && session.Query != 0
            && NativeMethods.PdhCollectQueryData(session.Query) == 0;
        bool skipRates = _skipRatesOnce;
        _skipRatesOnce = false;
        bool pdhAvailable = pdhCollected && !skipRates;
        Dictionary<int, double> idlePercent = pdhAvailable ? ReadByDisk(session!.Idle) : [];
        Dictionary<int, double> readBytes = pdhAvailable ? ReadByDisk(session!.Read) : [];
        Dictionary<int, double> writeBytes = pdhAvailable ? ReadByDisk(session!.Write) : [];
        Dictionary<int, double> latencySec = pdhAvailable ? ReadByDisk(session!.Latency) : [];
        Dictionary<int, double> queue = pdhAvailable ? ReadByDisk(session!.Queue) : [];

        EnsureTopology(nowUnixMs, idlePercent);
        List<DiskTopologyEntry> validDisks = _topology!;
        if (validDisks.Count == 0)
        {
            return _pdhInitialized
                ? Result<IReadOnlyList<DiskDeviceMetrics>>.Failure(WinTaskErrorCodes.NotSupported, "未检测到可访问的物理磁盘", "disk")
                : Result<IReadOnlyList<DiskDeviceMetrics>>.Success(Array.Empty<DiskDeviceMetrics>());
        }

        var metrics = new List<DiskDeviceMetrics>(validDisks.Count);
        foreach (DiskTopologyEntry disk in validDisks)
        {
            int number = disk.Number;
            DiskDeviceInfo device = disk.Info;
            List<VolumeRecord> diskVolumes = disk.Volumes;
            string name = diskVolumes.Count > 0
                ? diskVolumes[0].Root.TrimEnd('\\')
                : string.Create(CultureInfo.InvariantCulture, $"PhysicalDrive{number}");
            string? mountPoint = diskVolumes.Count > 0 ? string.Join(" ", diskVolumes.Select(v => v.Root)) : null;

            metrics.Add(new DiskDeviceMetrics
            {
                Name = string.Create(CultureInfo.InvariantCulture, $"磁盘 {number} ({name})"),
                Model = device.Model,
                MountPoint = mountPoint,
                ActivityPercent = ActivityFromIdle(idlePercent, number, nowUnixMs),
                ReadBytesPerSecond = Metric(readBytes, number, clampMax: null, nowUnixMs),
                WriteBytesPerSecond = Metric(writeBytes, number, clampMax: null, nowUnixMs),
                AverageResponseMs = latencySec.TryGetValue(number, out double seconds) && seconds >= 0
                    ? new MetricValue<double>(seconds * 1000d, MetricStatus.Valid, MetricSource.Pdh, nowUnixMs)
                    : MetricValue<double>.Unavailable(MetricSource.Pdh, nowUnixMs),
                QueueLength = Metric(queue, number, clampMax: null, nowUnixMs),
                CapacityBytes = device.TotalBytes ?? diskVolumes.Sum(v => v.TotalBytes),
                FreeBytes = diskVolumes.Sum(v => v.FreeBytes),
                FileSystem = diskVolumes.Count > 0 ? string.Join(", ", diskVolumes.Select(v => v.FileSystem).Distinct()) : null,
                IsSystemDisk = diskVolumes.Any(v => v.IsSystem),
                HasPageFile = diskVolumes.Any(v => v.HasPageFile),
                MediaType = device.MediaType,
            });
        }

        return Result<IReadOnlyList<DiskDeviceMetrics>>.Success(metrics);
    }

    private void EnsureTopology(long nowUnixMs, Dictionary<int, double> activity)
    {
        bool refresh = _topology is null || nowUnixMs >= _topologyRefreshAtMs;
        if (!refresh)
        {
            foreach (int number in activity.Keys)
            {
                bool found = false;
                foreach (DiskTopologyEntry entry in _topology!)
                {
                    if (entry.Number == number)
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    refresh = true;
                    break;
                }
            }
        }

        if (!refresh)
        {
            return;
        }

        Dictionary<int, List<VolumeRecord>> volumes = DiskProbe.EnumerateVolumes();
        var diskNumbers = new SortedSet<int>(volumes.Keys);
        foreach (int number in activity.Keys)
        {
            diskNumbers.Add(number);
        }

        var topology = new List<DiskTopologyEntry>(diskNumbers.Count);
        foreach (int number in diskNumbers)
        {
            DiskDeviceInfo? info = DiskProbe.QueryDevice(number);
            if (info is not null)
            {
                volumes.TryGetValue(number, out List<VolumeRecord>? diskVolumes);
                topology.Add(new DiskTopologyEntry(number, info, diskVolumes ?? []));
            }
        }

        _topology = topology;
        _topologyRefreshAtMs = topology.Count > 0 ? nowUnixMs + 5000 : nowUnixMs;
    }

    /// <summary>
    /// Task Manager activity time is the share of the interval the disk was not idle. PDH
    /// "% Disk Time" sums per-request service time and drifts when requests overlap.
    /// </summary>
    private static MetricValue<double> ActivityFromIdle(Dictionary<int, double> values, int diskNumber, long timestampUnixMs)
    {
        if (!values.TryGetValue(diskNumber, out double idle) || !double.IsFinite(idle))
        {
            return MetricValue<double>.Unavailable(MetricSource.Pdh, timestampUnixMs);
        }

        return new MetricValue<double>(Math.Clamp(100d - idle, 0d, 100d), MetricStatus.Valid, MetricSource.Pdh, timestampUnixMs);
    }

    private static MetricValue<double> Metric(Dictionary<int, double> values, int diskNumber, double? clampMax, long timestampUnixMs)
    {
        if (!values.TryGetValue(diskNumber, out double value) || !double.IsFinite(value))
        {
            return MetricValue<double>.Unavailable(MetricSource.Pdh, timestampUnixMs);
        }

        double clamped = clampMax is null ? Math.Max(0d, value) : Math.Clamp(value, 0d, clampMax.Value);
        return new MetricValue<double>(clamped, MetricStatus.Valid, MetricSource.Pdh, timestampUnixMs);
    }

    private Dictionary<int, double> ReadByDisk(nint counter)
    {
        var result = new Dictionary<int, double>();
        foreach ((string name, double value) in PdhUtil.ReadArray(counter, ref _pdhScratch))
        {
            if (name.Equals("_Total", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int space = name.IndexOf(' ');
            string numberPart = space > 0 ? name[..space] : name;
            if (int.TryParse(numberPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int diskNumber))
            {
                result[diskNumber] = result.TryGetValue(diskNumber, out double existing) ? Math.Max(existing, value) : value;
            }
        }

        return result;
    }

    private void InitializePdh()
    {
        PdhSession? session = null;
        try
        {
            if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) == 0 && query != 0)
            {
                session = new PdhSession(query)
                {
                    Idle = Add(query, IdleTimePath),
                    Read = Add(query, ReadBytesPath),
                    Write = Add(query, WriteBytesPath),
                    Latency = Add(query, LatencyPath),
                    Queue = Add(query, QueuePath),
                };
            }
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
            _pdhInitialized = true;
        }
    }

    private static nint Add(nint query, string path) =>
        query != 0 && NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) == 0 ? counter : 0;

    private sealed class PdhSession : IDisposable
    {
        public PdhSession(nint query) => Query = query;

        public nint Query { get; private set; }

        public nint Idle { get; init; }

        public nint Read { get; init; }

        public nint Write { get; init; }

        public nint Latency { get; init; }

        public nint Queue { get; init; }

        public void Dispose()
        {
            if (Query != 0)
            {
                NativeMethods.PdhCloseQuery(Query);
                Query = 0;
            }
        }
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
            PdhSession? session = _session;
            _session = null;
            session?.Dispose();
        }
    }
}
