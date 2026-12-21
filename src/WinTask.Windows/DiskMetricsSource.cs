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
public sealed class DiskMetricsSource : IDiskSource, IDisposable
{
    private const string DiskTimePath = @"\PhysicalDisk(*)\% Disk Time";
    private const string ReadBytesPath = @"\PhysicalDisk(*)\Disk Read Bytes/sec";
    private const string WriteBytesPath = @"\PhysicalDisk(*)\Disk Write Bytes/sec";
    private const string LatencyPath = @"\PhysicalDisk(*)\Avg. Disk sec/Transfer";
    private const string QueuePath = @"\PhysicalDisk(*)\Current Disk Queue Length";

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private nint _query;
    private nint _diskTimeCounter;
    private nint _readCounter;
    private nint _writeCounter;
    private nint _latencyCounter;
    private nint _queueCounter;
    private bool _openAttempted;
    private bool _disposed;
    private byte[]? _pdhScratch;
    private List<DiskTopologyEntry>? _topology;
    private long _topologyRefreshAtMs;

    private sealed record DiskTopologyEntry(int Number, DiskDeviceInfo Info, List<VolumeRecord> Volumes);

    public DiskMetricsSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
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
        if (!_openAttempted)
        {
            OpenCore();
            _openAttempted = true;
        }

        bool pdhAvailable = _query != 0 && NativeMethods.PdhCollectQueryData(_query) == 0;
        Dictionary<int, double> activity = pdhAvailable ? ReadByDisk(_diskTimeCounter) : [];
        Dictionary<int, double> readBytes = pdhAvailable ? ReadByDisk(_readCounter) : [];
        Dictionary<int, double> writeBytes = pdhAvailable ? ReadByDisk(_writeCounter) : [];
        Dictionary<int, double> latencySec = pdhAvailable ? ReadByDisk(_latencyCounter) : [];
        Dictionary<int, double> queue = pdhAvailable ? ReadByDisk(_queueCounter) : [];

        EnsureTopology(nowUnixMs, activity);
        List<DiskTopologyEntry> validDisks = _topology!;
        if (validDisks.Count == 0)
        {
            return Result<IReadOnlyList<DiskDeviceMetrics>>.Failure(WinTaskErrorCodes.NotSupported, "未检测到可访问的物理磁盘", "disk");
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
                ActivityPercent = Metric(activity, number, clampMax: 100),
                ReadBytesPerSecond = Metric(readBytes, number, clampMax: null),
                WriteBytesPerSecond = Metric(writeBytes, number, clampMax: null),
                AverageResponseMs = latencySec.TryGetValue(number, out double seconds) && seconds >= 0
                    ? new MetricValue<double>(seconds * 1000d, MetricStatus.Valid, MetricSource.Pdh, nowUnixMs)
                    : MetricValue<double>.Unavailable(MetricSource.Pdh),
                QueueLength = Metric(queue, number, clampMax: null),
                CapacityBytes = diskVolumes.Sum(v => v.TotalBytes),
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

    private static MetricValue<double> Metric(Dictionary<int, double> values, int diskNumber, double? clampMax)
    {
        if (!values.TryGetValue(diskNumber, out double value) || !double.IsFinite(value))
        {
            return MetricValue<double>.Unavailable(MetricSource.Pdh);
        }

        double clamped = clampMax is null ? Math.Max(0d, value) : Math.Clamp(value, 0d, clampMax.Value);
        return new MetricValue<double>(clamped, MetricStatus.Valid, MetricSource.Pdh);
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

    private void OpenCore()
    {
        if (NativeMethods.PdhOpenQueryW(null, 0, out _query) != 0)
        {
            _query = 0;
            return;
        }

        _diskTimeCounter = Add(DiskTimePath);
        _readCounter = Add(ReadBytesPath);
        _writeCounter = Add(WriteBytesPath);
        _latencyCounter = Add(LatencyPath);
        _queueCounter = Add(QueuePath);
    }

    private nint Add(string path) =>
        _query != 0 && NativeMethods.PdhAddEnglishCounterW(_query, path, 0, out nint counter) == 0 ? counter : 0;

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
