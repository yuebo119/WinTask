using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Adapter identity + throughput rates computed from GetIfTable2 byte counter deltas.</summary>
public sealed class NetworkMetricsSource : INetworkSource
{
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<ulong, PreviousOctets> _previous = new();
    private readonly HashSet<ulong> _seen = new();
    private long _lastTimestamp;

    public NetworkMetricsSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(ReadCore());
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
        _lastTimestamp = nowTimestamp;

        List<AdapterSnapshot> adapters = NetworkProbe.Enumerate();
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
                long sentDelta = adapter.OutOctets >= previous.OutOctets ? (long)(adapter.OutOctets - previous.OutOctets) : 0;
                long receivedDelta = adapter.InOctets >= previous.InOctets ? (long)(adapter.InOctets - previous.InOctets) : 0;
                sendBytesPerSecond = (long)(sentDelta / deltaSeconds);
                receiveBytesPerSecond = (long)(receivedDelta / deltaSeconds);
                sendMbps = MetricValue<double>.Valid(sentDelta * 8d / deltaSeconds / 1_000_000d, MetricSource.Win32, nowUnixMs);
                receiveMbps = MetricValue<double>.Valid(receivedDelta * 8d / deltaSeconds / 1_000_000d, MetricSource.Win32, nowUnixMs);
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
