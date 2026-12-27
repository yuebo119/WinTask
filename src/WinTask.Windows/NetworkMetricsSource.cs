using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Adapter identity + throughput rates computed from GetIfTable2 byte counter deltas.</summary>
public sealed class NetworkMetricsSource : INetworkSource, IRateBaselineSource
{
    private const double MaxRateGapSeconds = 10d;
    private readonly TimeProvider _timeProvider;
    private readonly NetworkProbeCache _topologyCache;
    private readonly Dictionary<ulong, PreviousOctets> _previous = new();
    private readonly HashSet<ulong> _seen = new();
    private readonly Lock _gate = new();
    private long _lastTimestamp;

    public NetworkMetricsSource(TimeProvider? timeProvider = null, TimeSpan? topologyTtl = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _topologyCache = new NetworkProbeCache(_timeProvider, topologyTtl);
    }

    /// <summary>Static interface/address/driver topology cache (5 s TTL, invalidated by interface changes).</summary>
    internal NetworkProbeCache TopologyCache => _topologyCache;

    /// <summary>Drops the counter/timestamp baseline; the next read reports N/A rates (first valid sample).</summary>
    public void ResetBaseline()
    {
        lock (_gate)
        {
            _previous.Clear();
            _lastTimestamp = 0;
        }
    }

    public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            lock (_gate)
            {
                return ValueTask.FromResult(ReadCore());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<IReadOnlyList<NetworkAdapterMetrics>>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "network"));
        }
    }

    private Result<IReadOnlyList<NetworkAdapterMetrics>> ReadCore()
    {
        long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        long nowTimestamp = _timeProvider.GetTimestamp();
        double deltaSeconds = _lastTimestamp == 0 ? 0 : _timeProvider.GetElapsedTime(_lastTimestamp, nowTimestamp).TotalSeconds;
        if (!double.IsFinite(deltaSeconds) || deltaSeconds > MaxRateGapSeconds)
        {
            // Too long since the previous successful read (pause/resume, recovery or backoff):
            // treat this sample as a new baseline and report N/A rates instead of a bad average.
            deltaSeconds = 0;
        }

        List<AdapterSnapshot> adapters = NetworkProbe.Enumerate(_topologyCache, includeHidden: false, out bool metadataStale);
        // Commit the timestamp only after enumeration and reads succeeded: an exception here must
        // not shrink the next delta and amplify rates after recovery.
        _lastTimestamp = nowTimestamp;
        var metrics = new List<NetworkAdapterMetrics>(adapters.Count);
        HashSet<ulong> seen = _seen;
        seen.Clear();

        foreach (AdapterSnapshot adapter in adapters)
        {
            seen.Add(adapter.InterfaceLuid);
            long sendBytesPerSecond = 0;
            long receiveBytesPerSecond = 0;
            MetricValue<double> sendMbps = MetricValue<double>.Unavailable(MetricSource.Win32);
            MetricValue<double> receiveMbps = MetricValue<double>.Unavailable(MetricSource.Win32);

            if (deltaSeconds > 0 && _previous.TryGetValue(adapter.InterfaceLuid, out PreviousOctets previous))
            {
                bool reset = adapter.OutOctets < previous.OutOctets || adapter.InOctets < previous.InOctets;
                if (!reset)
                {
                    long sentDelta = (long)(adapter.OutOctets - previous.OutOctets);
                    long receivedDelta = (long)(adapter.InOctets - previous.InOctets);
                    sendBytesPerSecond = (long)(sentDelta / deltaSeconds);
                    receiveBytesPerSecond = (long)(receivedDelta / deltaSeconds);
                    sendMbps = MetricValue<double>.Valid(sentDelta * 8d / deltaSeconds / 1_000_000d, MetricSource.Win32, nowUnixMs);
                    receiveMbps = MetricValue<double>.Valid(receivedDelta * 8d / deltaSeconds / 1_000_000d, MetricSource.Win32, nowUnixMs);
                }

                // A counter rollback (adapter reconnect/reset) rebuilds the baseline and leaves
                // this sample unavailable instead of reporting a fabricated Valid(0).
            }

            _previous[adapter.InterfaceLuid] = new PreviousOctets(adapter.InOctets, adapter.OutOctets);

            metrics.Add(new NetworkAdapterMetrics
            {
                Name = adapter.Name,
                Description = adapter.Description,
                DnsName = adapter.DnsName,
                SendMbps = sendMbps,
                ReceiveMbps = receiveMbps,
                SendBytesPerSecond = sendBytesPerSecond,
                ReceiveBytesPerSecond = receiveBytesPerSecond,
                LinkSpeedBitsPerSecond = adapter.LinkSpeedBitsPerSecond,
                MacAddress = adapter.MacAddress,
                Mtu = adapter.Mtu,
                Ipv4 = adapter.Ipv4,
                Ipv6 = adapter.Ipv6,
                DriverVersion = adapter.DriverVersion,
                DriverDate = adapter.DriverDate,
                AdapterType = adapter.AdapterType,
                IsUp = adapter.IsUp,
                IsVirtual = adapter.IsVirtual,
                Ssid = adapter.Ssid,
                SignalQualityPercent = adapter.SignalQualityPercent,
                IsMetadataStale = metadataStale || adapter.IsMetadataStale,
                IsWireless = adapter.IsWireless,
                HasWirelessStatus = adapter.HasWirelessStatus,
            });
        }

        if (_previous.Count > seen.Count)
        {
            var stale = new List<ulong>();
            foreach (ulong luid in _previous.Keys)
            {
                if (!seen.Contains(luid))
                {
                    stale.Add(luid);
                }
            }

            for (int i = 0; i < stale.Count; i++)
            {
                _previous.Remove(stale[i]);
            }
        }

        return Result<IReadOnlyList<NetworkAdapterMetrics>>.Success(metrics);
    }

    private readonly record struct PreviousOctets(ulong InOctets, ulong OutOctets);
}
