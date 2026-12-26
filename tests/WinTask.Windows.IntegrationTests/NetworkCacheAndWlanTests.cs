using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class NetworkCacheAndWlanTests
{
    private sealed class StepTimeProvider : TimeProvider
    {
        private long _timestamp = 1_000_000;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan delta) => _timestamp += delta.Ticks;
    }

    private static AdapterMetadata Metadata() =>
        new("Wi-Fi", "Wi-Fi Description", "example.local", "AA-BB-CC-DD-EE-FF", "192.168.1.2", null, "1.0", "2026-01-01");

    [Test]
    public async Task Network_topology_cache_uses_ttl_and_invalidates_on_interface_changes()
    {
        var time = new StepTimeProvider();
        var cache = new NetworkProbeCache(time, TimeSpan.FromSeconds(5));
        var signature = new[] { new NetworkInterfaceSignature(1, 2, 1) };
        await Assert.That(cache.Ttl).IsEqualTo(TimeSpan.FromSeconds(5));
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), signature)).IsTrue();

        cache.Commit(time.GetTimestamp(), signature, new Dictionary<ulong, AdapterMetadata> { [1] = Metadata() });
        await Assert.That(cache.RefreshCount).IsEqualTo(1);
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), signature)).IsFalse();

        time.Advance(TimeSpan.FromSeconds(4));
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), signature)).IsFalse();

        // TTL expiry (5 s) triggers exactly one refresh.
        time.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), signature)).IsTrue();
        cache.Commit(time.GetTimestamp(), signature, new Dictionary<ulong, AdapterMetadata> { [1] = Metadata() });
        await Assert.That(cache.RefreshCount).IsEqualTo(2);

        // Interface up/down, added or removed interfaces invalidate immediately within the TTL.
        time.Advance(TimeSpan.FromMilliseconds(100));
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), [new NetworkInterfaceSignature(1, 2, 2)])).IsTrue();
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), [new NetworkInterfaceSignature(1, 2, 1), new NetworkInterfaceSignature(2, 3, 1)])).IsTrue();
        await Assert.That(cache.NeedsRefresh(time.GetTimestamp(), [])).IsTrue();

        // TTL 0 is the rollback switch that forces a metadata refresh every tick.
        var zero = new NetworkProbeCache(time, TimeSpan.Zero);
        zero.Commit(time.GetTimestamp(), signature, new Dictionary<ulong, AdapterMetadata> { [1] = Metadata() });
        await Assert.That(zero.NeedsRefresh(time.GetTimestamp(), signature)).IsTrue();

        // TTL is clamped to the documented 5–10 s configuration range.
        await Assert.That(new NetworkProbeCache(time, TimeSpan.FromSeconds(30)).Ttl).IsEqualTo(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task Wlan_connection_attributes_parse_ssid_signal_and_safe_fallbacks()
    {
        var attributes = new byte[604];
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(0), 1); // WlanInterfaceStateConnected
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(568), 8); // 802.11ac
        byte[] ssid = System.Text.Encoding.UTF8.GetBytes("Home Network");
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(520), (uint)ssid.Length);
        ssid.CopyTo(attributes.AsSpan(524));
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(576), 73);

        WlanConnectionInfo? info = WlanProbe.ParseCurrentConnection(attributes);
        await Assert.That(info).IsNotNull();
        await Assert.That(info!.Value.PhyType).IsEqualTo(8U);
        await Assert.That(info.Value.Ssid).IsEqualTo("Home Network");
        await Assert.That(info.Value.SignalQualityPercent).IsEqualTo((int?)73);
        await Assert.That(WlanProbe.PhyTypeLabel(info.Value.PhyType)).IsEqualTo("802.11ac");

        // Signal 0 is a real value, not unknown.
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(576), 0);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)!.Value.SignalQualityPercent).IsEqualTo((int?)0);

        // Out-of-range signal stays unknown; never clamps or fabricates.
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(576), 150);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)!.Value.SignalQualityPercent).IsNull();

        // Invalid UTF-8, empty or control-character SSIDs stay null while PHY/signal remain valid.
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(576), 50);
        attributes[524] = 0xC3;
        attributes[525] = 0x28;
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(520), 2);
        WlanConnectionInfo? invalidUtf8 = WlanProbe.ParseCurrentConnection(attributes);
        await Assert.That(invalidUtf8!.Value.Ssid).IsNull();
        await Assert.That(invalidUtf8.Value.PhyType).IsEqualTo(8U);

        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(520), 0);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)!.Value.Ssid).IsNull();

        attributes[524] = 0x00;
        attributes[525] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(520), 2);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)!.Value.Ssid).IsNull();

        attributes[524] = 0x41;
        attributes[525] = 0x07;
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)!.Value.Ssid).IsNull();

        // Disconnected, too short and unknown PHY return null instead of a partial result.
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(0), 0);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)).IsNull();
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(0), 1);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes.AsSpan(0, 100))).IsNull();
        BinaryPrimitives.WriteUInt32LittleEndian(attributes.AsSpan(568), 0);
        await Assert.That(WlanProbe.ParseCurrentConnection(attributes)).IsNull();
    }

    [Test]
    public async Task Network_metrics_source_reuses_topology_cache_within_ttl()
    {
        var source = new NetworkMetricsSource(TimeProvider.System, TimeSpan.FromSeconds(5));
        Result<IReadOnlyList<NetworkAdapterMetrics>> first = await source.ReadAsync();
        Result<IReadOnlyList<NetworkAdapterMetrics>> second = await source.ReadAsync();
        await Assert.That(first.IsSuccess).IsTrue().Because("first network read exposes the GetIfTable2/GetAdaptersAddresses failure instead of an empty list");
        await Assert.That(second.IsSuccess).IsTrue();
        await Assert.That(source.TopologyCache.Ttl).IsEqualTo(TimeSpan.FromSeconds(5));
        await Assert.That(source.TopologyCache.RefreshCount).IsEqualTo(1);
        await Assert.That(first.Value.Count).IsEqualTo(second.Value.Count);
        foreach (NetworkAdapterMetrics adapter in second.Value)
        {
            if (adapter.AdapterType == "Wi-Fi (802.11)" || (adapter.AdapterType?.StartsWith("802.11", StringComparison.Ordinal) ?? false))
            {
                await Assert.That(adapter.IsWireless).IsTrue().Because("IEEE 802.11 adapters carry the wireless flag");
                if (adapter.HasWirelessStatus)
                {
                    await Assert.That(adapter.Ssid is not null || adapter.SignalQualityPercent is not null).IsTrue();
                }

                if (adapter.SignalQualityPercent is { } signal)
                {
                    await Assert.That(signal).IsBetween(0, 100);
                }
            }
            else
            {
                await Assert.That(adapter.IsWireless).IsFalse().Because("Ethernet/virtual adapters must not expose Wi-Fi-only rows");
                await Assert.That(adapter.HasWirelessStatus).IsFalse();
            }
        }
    }
}
