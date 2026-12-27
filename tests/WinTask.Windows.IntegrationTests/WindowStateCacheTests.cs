using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class WindowStateCacheTests
{
    [Test]
    public async Task Visible_scan_is_reused_within_ttl_while_hung_state_is_live()
    {
        long now = 1000;
        int scans = 0;
        int hungProbes = 0;
        var entries = new List<VisibleWindowEntry> { new(0x10, 100) };
        var hung = new HashSet<nint> { 0x10 };
        WindowStateCache cache = Create(
            output =>
            {
                scans++;
                output.AddRange(entries);
            },
            hwnd =>
            {
                hungProbes++;
                return hung.Contains(hwnd);
            },
            () => now,
            () => true);

        var visible = new HashSet<uint> { 999 };
        var hungPids = new HashSet<uint> { 999 };
        cache.Fill(visible, hungPids);
        await Assert.That(scans).IsEqualTo(1);
        await Assert.That(visible.SetEquals([100u])).IsTrue();
        await Assert.That(hungPids.SetEquals([100u])).IsTrue();
        await Assert.That(hungProbes).IsEqualTo(1);

        entries.Clear();
        entries.Add(new VisibleWindowEntry(0x20, 200));
        hung.Clear();
        now += 1000;
        cache.Fill(visible, hungPids);
        await Assert.That(scans).IsEqualTo(1).Because("no visibility event and still inside TTL");
        await Assert.That(visible.SetEquals([100u])).IsTrue();
        await Assert.That(hungPids.Count).IsEqualTo(0).Because("hung probe refreshed even when visible scan reused");
        await Assert.That(hungProbes).IsEqualTo(2);
    }

    [Test]
    public async Task Invalidation_rescans_visible_windows_and_observes_new_window()
    {
        long now = 1000;
        int scans = 0;
        var entries = new List<VisibleWindowEntry> { new(0x10, 100) };
        WindowStateCache cache = Create(
            output =>
            {
                scans++;
                output.AddRange(entries);
                if (scans > 1)
                {
                    output.Add(new VisibleWindowEntry(0x20, 200));
                }
            },
            _ => false,
            () => now,
            () => true);

        var visible = new HashSet<uint>();
        var hung = new HashSet<uint>();
        cache.Fill(visible, hung);
        now += 100;
        cache.Invalidate();
        cache.Fill(visible, hung);

        await Assert.That(scans).IsEqualTo(2);
        await Assert.That(visible.SetEquals([100u, 200u])).IsTrue();
    }

    [Test]
    public async Task Ttl_expiry_forces_rescan_without_events()
    {
        long now = 1000;
        int scans = 0;
        WindowStateCache cache = Create(
            output =>
            {
                scans++;
                output.Add(new VisibleWindowEntry(0x10, 100));
            },
            _ => false,
            () => now,
            () => true);
        var visible = new HashSet<uint>();
        var hung = new HashSet<uint>();

        cache.Fill(visible, hung);
        now += 1999;
        cache.Fill(visible, hung);
        await Assert.That(scans).IsEqualTo(1);
        now += 1;
        cache.Fill(visible, hung);
        await Assert.That(scans).IsEqualTo(2).Because("bounded freshness fallback rescans at the TTL boundary");
    }

    [Test]
    public async Task Inactive_event_monitor_falls_back_to_every_call_scan()
    {
        long now = 1000;
        int scans = 0;
        WindowStateCache cache = Create(
            output =>
            {
                scans++;
                output.Add(new VisibleWindowEntry(0x10, 100));
            },
            _ => false,
            () => now,
            () => false);
        var visible = new HashSet<uint>();
        var hung = new HashSet<uint>();

        cache.Fill(visible, hung);
        cache.Fill(visible, hung);
        await Assert.That(scans).IsEqualTo(2).Because("without hooks the cache preserves per-call visibility semantics");
    }

    [Test]
    public async Task Invalidation_during_scan_marks_cache_stale_for_next_fill()
    {
        long now = 1000;
        int scans = 0;
        WindowStateCache? cache = null;
        cache = Create(
            output =>
            {
                scans++;
                output.Add(new VisibleWindowEntry(0x10, 100));
                if (scans == 1)
                {
                    cache!.Invalidate();
                }
            },
            _ => false,
            () => now,
            () => true);
        var visible = new HashSet<uint>();
        var hung = new HashSet<uint>();

        cache.Fill(visible, hung);
        cache.Fill(visible, hung);
        await Assert.That(scans).IsEqualTo(2).Because("events raised while scanning are not lost");
    }

    private static WindowStateCache Create(
        Action<List<VisibleWindowEntry>> scan,
        Func<nint, bool> isHung,
        Func<long> clockMs,
        Func<bool> eventsActive) =>
        new(scan, isHung, clockMs, eventsActive, 2000);
}
