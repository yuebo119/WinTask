using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
    private readonly Dictionary<int, double> _idlePercent = new();
    private readonly Dictionary<int, double> _readBytes = new();
    private readonly Dictionary<int, double> _writeBytes = new();
    private readonly Dictionary<int, double> _latencySec = new();
    private readonly Dictionary<int, double> _queueLength = new();
    private List<DiskTopologyEntry>? _topology;
    private long _topologyRefreshAtMs;
    private bool _skipRatesOnce;

    private sealed record DiskTopologyEntry(
        int Number,
        DiskDeviceInfo Info,
        string DisplayName,
        string? MountPoint,
        string? FileSystem,
        long TotalBytes,
        long FreeBytes,
        bool IsSystemDisk,
        bool HasPageFile);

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
                _ = DedicatedAsync.RunAsync(WorkDomain.Management, InitializePdh);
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
        _idlePercent.Clear();
        _readBytes.Clear();
        _writeBytes.Clear();
        _latencySec.Clear();
        _queueLength.Clear();
        if (pdhAvailable)
        {
            ReadByDisk(session!.Idle, _idlePercent);
            ReadByDisk(session.Read, _readBytes);
            ReadByDisk(session.Write, _writeBytes);
            ReadByDisk(session.Latency, _latencySec);
            ReadByDisk(session.Queue, _queueLength);
        }

        Dictionary<int, double> idlePercent = _idlePercent;
        Dictionary<int, double> readBytes = _readBytes;
        Dictionary<int, double> writeBytes = _writeBytes;
        Dictionary<int, double> latencySec = _latencySec;
        Dictionary<int, double> queue = _queueLength;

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
            metrics.Add(new DiskDeviceMetrics
            {
                Name = disk.DisplayName,
                Model = device.Model,
                MountPoint = disk.MountPoint,
                ActivityPercent = ActivityFromIdle(idlePercent, number, nowUnixMs),
                ReadBytesPerSecond = Metric(readBytes, number, clampMax: null, nowUnixMs),
                WriteBytesPerSecond = Metric(writeBytes, number, clampMax: null, nowUnixMs),
                AverageResponseMs = latencySec.TryGetValue(number, out double seconds) && seconds >= 0
                    ? new MetricValue<double>(seconds * 1000d, MetricStatus.Valid, MetricSource.Pdh, nowUnixMs)
                    : MetricValue<double>.Unavailable(MetricSource.Pdh, nowUnixMs),
                QueueLength = Metric(queue, number, clampMax: null, nowUnixMs),
                CapacityBytes = device.TotalBytes ?? disk.TotalBytes,
                FreeBytes = disk.FreeBytes,
                FileSystem = disk.FileSystem,
                IsSystemDisk = disk.IsSystemDisk,
                HasPageFile = disk.HasPageFile,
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
                List<VolumeRecord> resolvedVolumes = diskVolumes ?? [];
                long totalBytes = 0;
                long freeBytes = 0;
                bool isSystemDisk = false;
                bool hasPageFile = false;
                for (int i = 0; i < resolvedVolumes.Count; i++)
                {
                    VolumeRecord volume = resolvedVolumes[i];
                    totalBytes += volume.TotalBytes;
                    freeBytes += volume.FreeBytes;
                    isSystemDisk |= volume.IsSystem;
                    hasPageFile |= volume.HasPageFile;
                }

                string name = resolvedVolumes.Count > 0
                    ? resolvedVolumes[0].Root.TrimEnd('\\')
                    : string.Create(CultureInfo.InvariantCulture, $"PhysicalDrive{number}");
                topology.Add(new DiskTopologyEntry(
                    number,
                    info,
                    string.Create(CultureInfo.InvariantCulture, $"磁盘 {number} ({name})"),
                    resolvedVolumes.Count > 0 ? MountPointFor(resolvedVolumes) : null,
                    resolvedVolumes.Count > 0 ? FileSystemFor(resolvedVolumes) : null,
                    totalBytes,
                    freeBytes,
                    isSystemDisk,
                    hasPageFile));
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

    private void ReadByDisk(nint counter, Dictionary<int, double> target)
    {
        var visitor = new DiskCounterVisitor(target);
        PdhUtil.VisitArray(counter, ref _pdhScratch, ref visitor);
    }

    private static string MountPointFor(List<VolumeRecord> volumes)
    {
        if (volumes.Count == 1)
        {
            return volumes[0].Root;
        }

        var builder = new StringBuilder(volumes.Count * 4);
        for (int i = 0; i < volumes.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(volumes[i].Root);
        }

        return builder.ToString();
    }

    private static string FileSystemFor(List<VolumeRecord> volumes)
    {
        if (volumes.Count == 1)
        {
            return volumes[0].FileSystem ?? string.Empty;
        }

        var builder = new StringBuilder();
        int appended = 0;
        for (int i = 0; i < volumes.Count; i++)
        {
            string fileSystem = volumes[i].FileSystem;
            bool duplicate = false;
            for (int j = 0; j < i; j++)
            {
                if (string.Equals(volumes[j].FileSystem, fileSystem, StringComparison.Ordinal))
                {
                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
            {
                continue;
            }

            if (appended > 0)
            {
                builder.Append(", ");
            }

            builder.Append(fileSystem);
            appended++;
        }

        return builder.ToString();
    }

    private struct DiskCounterVisitor(Dictionary<int, double> target) : IPdhCounterVisitor
    {
        private readonly Dictionary<int, double> _target = target;

        public void Visit(ReadOnlySpan<char> name, double value)
        {
            if (name.Equals("_Total".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            int space = name.IndexOf(' ');
            ReadOnlySpan<char> numberPart = space > 0 ? name[..space] : name;
            if (int.TryParse(numberPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int diskNumber))
            {
                _target[diskNumber] = _target.TryGetValue(diskNumber, out double existing) ? Math.Max(existing, value) : value;
            }
        }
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
