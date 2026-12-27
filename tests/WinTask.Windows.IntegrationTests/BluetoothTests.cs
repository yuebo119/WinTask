using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class BluetoothTests
{
    private sealed class StepTimeProvider : TimeProvider
    {
        private long _timestamp = 1_000_000;
        private DateTimeOffset _now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta)
        {
            _timestamp += delta.Ticks;
            _now += delta;
        }
    }

    private sealed class FakeCollector : IBluetoothCollector
    {
        private readonly Lock _gate = new();
        private int _concurrent;

        public int Calls { get; private set; }

        public int MaxConcurrent { get; private set; }

        public Func<CancellationToken, Task<Result<BluetoothMetrics>>> Handler { get; set; } =
            _ => Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics()));

        public ValueTask<Result<BluetoothMetrics>> CollectAsync(CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                Calls++;
                _concurrent++;
                MaxConcurrent = Math.Max(MaxConcurrent, _concurrent);
            }

            return RunAsync(cancellationToken);
        }

        private async ValueTask<Result<BluetoothMetrics>> RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await Handler(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (_gate)
                {
                    _concurrent--;
                }
            }
        }

        public void Dispose()
        {
        }
    }

    private static BluetoothMetrics SampleMetrics(string adapter = "Test BT Adapter", int deviceCount = 1) => new()
    {
        IsPresent = true,
        RadioState = BluetoothRadioState.On,
        AdapterName = adapter,
        Address = "AA:BB:CC:DD:EE:FF",
        Manufacturer = "Intel",
        Connectable = true,
        Discoverable = false,
        Devices = deviceCount == 0
            ? []
            : [new BluetoothDeviceMetrics("Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true)],
    };

    private static int BatteryBufferBytes() => BluetoothBatteryProbe.MaxDeviceIdBufferChars * sizeof(char);

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!predicate() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        await Assert.That(predicate()).IsTrue();
    }

    [Test]
    public async Task Bluetooth_format_normalizes_addresses_extracts_ids_and_maps_categories()
    {
        await Assert.That(BluetoothFormat.TryNormalizeAddress("00:bb:43:1c:7a:7b", out string normalized)).IsTrue();
        await Assert.That(normalized).IsEqualTo("00:BB:43:1C:7A:7B");
        await Assert.That(BluetoothFormat.TryNormalizeAddress("00BB431C7A7B", out string bare)).IsTrue();
        await Assert.That(bare).IsEqualTo("00:BB:43:1C:7A:7B");
        await Assert.That(BluetoothFormat.TryNormalizeAddress("00:bb:43:1c:7a:7g", out _)).IsFalse();
        await Assert.That(BluetoothFormat.TryNormalizeAddress("00:bb:43:1c:7a", out _)).IsFalse();
        await Assert.That(BluetoothFormat.TryNormalizeAddress("00:bb:43:1c:7a:7b:00", out _)).IsFalse();
        await Assert.That(BluetoothFormat.TryNormalizeAddress(null, out _)).IsFalse();
        await Assert.That(BluetoothFormat.TryNormalizeAddress("", out _)).IsFalse();

        await Assert.That(BluetoothFormat.TryAddressFromDeviceId("Bluetooth#Bluetoothbc:cd:99:b3:8f:a2-00:bb:43:1c:7a:7b", out string classic)).IsTrue();
        await Assert.That(classic).IsEqualTo("00:BB:43:1C:7A:7B");
        await Assert.That(BluetoothFormat.TryAddressFromDeviceId("BluetoothLE#BluetoothLEbc:cd:99:b3:8f:a2-98:52:3d:f9:78:e6", out string lowEnergy)).IsTrue();
        await Assert.That(lowEnergy).IsEqualTo("98:52:3D:F9:78:E6");
        await Assert.That(BluetoothFormat.TryAddressFromDeviceId("Bluetooth#NoAddressHere", out _)).IsFalse();

        await Assert.That(BluetoothFormat.FormatAddress(0xBCCD99B38FA2UL)).IsEqualTo("BC:CD:99:B3:8F:A2");
        await Assert.That(BluetoothFormat.FormatAddress(0x000000000001UL)).IsEqualTo("00:00:00:00:00:01");

        await Assert.That(BluetoothFormat.CategoryFromCodMajor(4, false)).IsEqualTo(BluetoothDeviceCategory.Audio);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(1, false)).IsEqualTo(BluetoothDeviceCategory.Computer);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(2, false)).IsEqualTo(BluetoothDeviceCategory.Phone);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(3, false)).IsEqualTo(BluetoothDeviceCategory.Network);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(5, false)).IsEqualTo(BluetoothDeviceCategory.Peripheral);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(7, false)).IsEqualTo(BluetoothDeviceCategory.Wearable);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(6, false)).IsEqualTo(BluetoothDeviceCategory.Other);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(0, false)).IsEqualTo(BluetoothDeviceCategory.Other);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(0, true)).IsEqualTo(BluetoothDeviceCategory.OtherLowEnergy);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(null, true)).IsEqualTo(BluetoothDeviceCategory.OtherLowEnergy);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(9, true)).IsEqualTo(BluetoothDeviceCategory.OtherLowEnergy);
        await Assert.That(BluetoothFormat.CategoryFromCodMajor(4, true)).IsEqualTo(BluetoothDeviceCategory.Audio);

        await Assert.That(BluetoothFormat.ManufacturerLabel(2)).IsEqualTo("Intel");
        await Assert.That(BluetoothFormat.ManufacturerLabel(6)).IsEqualTo("Microsoft");
        await Assert.That(BluetoothFormat.ManufacturerLabel(15)).IsEqualTo("Broadcom");
        await Assert.That(BluetoothFormat.ManufacturerLabel(29)).IsEqualTo("Qualcomm");
        await Assert.That(BluetoothFormat.ManufacturerLabel(0)).IsNull();
        await Assert.That(BluetoothFormat.ManufacturerLabel(0xFFFF)).IsNull();
        await Assert.That(BluetoothFormat.ManufacturerLabel(0x1234)).IsEqualTo("0x1234");
    }

    [Test]
    public async Task Bluetooth_merge_dedups_classic_and_le_prefers_classic_category_and_sorts()
    {
        RawBluetoothDevice[] raw =
        [
            new("aa:bb:cc:dd:ee:01", "Buds", 4, IsLowEnergy: false, IsConnected: false),
            new("AA:BB:CC:DD:EE:01", "Buds", 0, IsLowEnergy: true, IsConnected: false),
            new("AA:BB:CC:DD:EE:02", "Mouse", 5, IsLowEnergy: false, IsConnected: true),
            new("AA:BB:CC:DD:EE:03", "Band", 0, IsLowEnergy: true, IsConnected: null),
            new(null, "Mystery", 0, IsLowEnergy: false, IsConnected: null),
            new(null, "Mystery", 0, IsLowEnergy: false, IsConnected: null),
            new("AA:BB:CC:DD:EE:04", " ", null, IsLowEnergy: false, IsConnected: null),
            new("not-an-address", null, null, IsLowEnergy: false, IsConnected: null),
        ];
        IReadOnlyList<BluetoothDeviceMetrics> merged = BluetoothFormat.MergeAndSort(raw);
        // 4 address devices (01,02,03,04) + 2 weak Mystery (never merged) + 1 unknown address/no name = 7.
        await Assert.That(merged.Count).IsEqualTo(7);

        BluetoothDeviceMetrics buds = merged.FindByAddress("AA:BB:CC:DD:EE:01");
        await Assert.That(buds.Name).IsEqualTo("Buds");
        await Assert.That(buds.Category).IsEqualTo(BluetoothDeviceCategory.Audio).Because("valid classic CoD major wins over the LE entry for the same address");
        await Assert.That(buds.IsLowEnergy).IsTrue();
        await Assert.That(buds.IsConnected == false).IsTrue();

        BluetoothDeviceMetrics mouse = merged.FindByAddress("AA:BB:CC:DD:EE:02");
        await Assert.That(mouse.Category).IsEqualTo(BluetoothDeviceCategory.Peripheral);
        await Assert.That(mouse.IsLowEnergy).IsFalse();
        await Assert.That(mouse.IsConnected == true).IsTrue();

        BluetoothDeviceMetrics band = merged.FindByAddress("AA:BB:CC:DD:EE:03");
        await Assert.That(band.Category).IsEqualTo(BluetoothDeviceCategory.OtherLowEnergy);
        await Assert.That(band.IsConnected).IsNull();

        // Missing name falls back to address, then 未知设备; never merges weak identities.
        BluetoothDeviceMetrics noName = merged.FindByAddress("AA:BB:CC:DD:EE:04");
        await Assert.That(noName.Name).IsEqualTo("AA:BB:CC:DD:EE:04");
        int mysteryCount = 0;
        int unknownNameCount = 0;
        foreach (BluetoothDeviceMetrics device in merged)
        {
            if (device.Address.Length == 0 && device.Name == "Mystery")
            {
                mysteryCount++;
            }

            if (device.Address.Length == 0 && device.Name == "未知设备")
            {
                unknownNameCount++;
            }
        }

        await Assert.That(mysteryCount).IsEqualTo(2);
        await Assert.That(unknownNameCount).IsEqualTo(1);

        // Connected devices sort first; then name, then address.
        await Assert.That(merged[0].Name).IsEqualTo("Mouse");
        await Assert.That(merged[0].IsConnected == true).IsTrue();
    }

    [Test]
    public async Task Bluetooth_source_is_inactive_by_default_ttl_hit_and_inactive_does_zero_calls()
    {
        await Assert.That(WindowsBluetoothSource.Ttl).IsEqualTo(TimeSpan.FromSeconds(2));
        await Assert.That(WindowsBluetoothSource.StaleAfter).IsEqualTo(TimeSpan.FromSeconds(5));
        await Assert.That(WindowsBluetoothSource.UnavailableAfter).IsEqualTo(TimeSpan.FromSeconds(10));

        var time = new StepTimeProvider();
        var collector = new FakeCollector();
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        Result<BluetoothMetrics> inactive = await source.ReadAsync();
        await source.ReadAsync();
        await Assert.That(collector.Calls).IsEqualTo(0);
        await Assert.That(inactive.IsSuccess).IsTrue();
        await Assert.That(inactive.Value!.IsPresent).IsFalse();

        // First activation triggers an immediate refresh.
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);
        await Assert.That(collector.Calls).IsEqualTo(1);
        Result<BluetoothMetrics> read = await source.ReadAsync();
        await Assert.That(read.Value!.IsPresent).IsTrue();
        await Assert.That(read.Value.Devices).HasSingleItem();

        // TTL hit: multiple reads inside 2 s do not refresh again.
        time.Advance(TimeSpan.FromSeconds(1));
        await source.ReadAsync();
        await source.ReadAsync();
        await Assert.That(collector.Calls).IsEqualTo(1);

        // TTL expiry: next read triggers one refresh; after completion new metrics are returned.
        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics("Refreshed Adapter", 0)));
        time.Advance(TimeSpan.FromMilliseconds(1100));
        await source.ReadAsync();
        await WaitUntilAsync(() => source.RefreshCount == 2 && !source.IsRefreshing);
        await Assert.That(collector.Calls).IsEqualTo(2);
        Result<BluetoothMetrics> refreshed = await source.ReadAsync();
        await Assert.That(refreshed.Value!.AdapterName).IsEqualTo("Refreshed Adapter");
        await Assert.That(refreshed.Value.Devices).IsEmpty();

        // Leaving the page stops all platform calls; cache remains until UnavailableAfter then Unavailable.
        source.SetActive(false);
        time.Advance(TimeSpan.FromSeconds(5));
        await source.ReadAsync();
        await Assert.That(collector.Calls).IsEqualTo(2);
        await Assert.That((await source.ReadAsync()).Value!.IsPresent).IsTrue();
        time.Advance(TimeSpan.FromSeconds(6));
        Result<BluetoothMetrics> expired = await source.ReadAsync();
        await Assert.That(expired.Value!.IsPresent).IsFalse();
        await Assert.That(collector.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task Bluetooth_source_ttl_expiry_single_flight_coalesces_concurrent_reads()
    {
        var time = new StepTimeProvider();
        var firstGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int handlerCalls = 0;
        var collector = new FakeCollector
        {
            Handler = async _ =>
            {
                Interlocked.Increment(ref handlerCalls);
                if (handlerCalls == 1)
                {
                    await firstGate.Task.ConfigureAwait(false);
                }

                return Result<BluetoothMetrics>.Success(SampleMetrics());
            },
        };
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        source.SetActive(true);
        await WaitUntilAsync(() => handlerCalls == 1);
        for (int i = 0; i < 5; i++)
        {
            await source.ReadAsync();
            time.Advance(TimeSpan.FromMilliseconds(200));
        }

        await Assert.That(collector.Calls).IsEqualTo(1);
        await Assert.That(collector.MaxConcurrent).IsEqualTo(1);
        firstGate.SetResult(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);

        // TTL expired while active; a burst of reads starts at most one refresh (single-flight).
        time.Advance(TimeSpan.FromSeconds(3));
        for (int i = 0; i < 5; i++)
        {
            await source.ReadAsync();
        }

        await WaitUntilAsync(() => collector.Calls == 2);
        await WaitUntilAsync(() => source.RefreshCount == 2 && !source.IsRefreshing);
        await Assert.That(collector.Calls).IsEqualTo(2);
        await Assert.That(collector.MaxConcurrent).IsEqualTo(1);
    }

    [Test]
    public async Task Bluetooth_source_failure_keeps_last_success_until_unavailable_after_then_recovers()
    {
        var time = new StepTimeProvider();
        var collector = new FakeCollector();
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);
        await Assert.That(source.SuccessCount).IsEqualTo(1);

        // TTL expired, refresh fails: last success is retained within UnavailableAfter.
        time.Advance(TimeSpan.FromSeconds(2100 / 1000d));
        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, "bt-failed", "bluetooth"));
        await source.ReadAsync();
        await WaitUntilAsync(() => source.RefreshCount == 2 && !source.IsRefreshing);
        await Assert.That(source.FailureCount).IsEqualTo(1);
        await Assert.That(source.LastError).IsEqualTo(WinTaskErrorCodes.SourceFailed);
        Result<BluetoothMetrics> retained = await source.ReadAsync();
        await Assert.That(retained.Value!.IsPresent).IsTrue();
        await Assert.That(retained.Value.IsStale).IsTrue().Because("a retained value after a failed refresh is explicitly degraded/stale");
        await Assert.That(retained.Value.ErrorCode).IsEqualTo(WinTaskErrorCodes.SourceFailed);

        // Inactive past UnavailableAfter: cache is no longer returned as usable.
        source.SetActive(false);
        time.Advance(TimeSpan.FromSeconds(9));
        Result<BluetoothMetrics> unavailable = await source.ReadAsync();
        await Assert.That(unavailable.Value!.IsPresent).IsFalse();

        // Re-entering the page triggers immediate refresh; recovery returns fresh metrics.
        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics("Recovered Adapter")));
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 3 && !source.IsRefreshing);
        Result<BluetoothMetrics> recovered = await source.ReadAsync();
        await Assert.That(recovered.Value!.IsPresent).IsTrue();
        await Assert.That(recovered.Value.AdapterName).IsEqualTo("Recovered Adapter");
        await Assert.That(source.SuccessCount).IsEqualTo(2);
    }

    [Test]
    public async Task Bluetooth_source_dispose_cancels_inflight_refresh_and_stops_calls()
    {
        var time = new StepTimeProvider();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var collector = new FakeCollector
        {
            Handler = async cancellationToken =>
            {
                started.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult(true);
                    throw;
                }

                return Result<BluetoothMetrics>.Success(SampleMetrics());
            },
        };
        var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        source.SetActive(true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.That(source.IsRefreshing).IsTrue();
        source.Dispose();
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => !source.IsRefreshing);
        int callsAfterDispose = collector.Calls;
        source.SetActive(true);
        Result<BluetoothMetrics> disposed = await source.ReadAsync();
        await Task.Delay(50);
        await Assert.That(collector.Calls).IsEqualTo(callsAfterDispose);
        await Assert.That(disposed.Value!.IsPresent).IsFalse();
        source.Dispose();
    }

    [Test]
    public async Task Bluetooth_source_offloads_slow_collector_and_does_not_block_set_active()
    {
        var time = new StepTimeProvider();
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var collector = new FakeCollector
        {
            Handler = _ =>
            {
                entered.Set();
                release.Wait(TimeSpan.FromMilliseconds(1500));
                return Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics("Offloaded")));
            },
        };
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        source.SetActive(true);
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(400).Because("SetActive must not synchronously execute WinRT/collector work on the caller thread");

        await WaitUntilAsync(() => entered.IsSet);
        release.Set();
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);
        Result<BluetoothMetrics> read = await source.ReadAsync();
        await Assert.That(read.Value!.AdapterName).IsEqualTo("Offloaded");
    }

    [Test]
    public async Task Bluetooth_source_deactivation_cancels_inflight_refresh_without_counting_failure()
    {
        var time = new StepTimeProvider();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var collector = new FakeCollector
        {
            Handler = async cancellationToken =>
            {
                started.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult(true);
                    throw;
                }

                return Result<BluetoothMetrics>.Success(SampleMetrics());
            },
        };
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        source.SetActive(true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        source.SetActive(false);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => !source.IsRefreshing);
        await Assert.That(source.FailureCount).IsEqualTo(0).Because("leaving the page cancels the in-flight refresh instead of recording a source failure");
        await Assert.That(source.RefreshCount).IsEqualTo(0);

        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics("AfterReentry")));
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);
        Result<BluetoothMetrics> read = await source.ReadAsync();
        await Assert.That(read.Value!.AdapterName).IsEqualTo("AfterReentry");
    }

    [Test]
    public async Task Bluetooth_source_stale_after_window_is_observable_and_unavailable_after_expires_cache()
    {
        var time = new StepTimeProvider();
        var collector = new FakeCollector();
        var ttl = TimeSpan.FromMilliseconds(200);
        var staleAfter = TimeSpan.FromMilliseconds(500);
        var unavailableAfter = TimeSpan.FromMilliseconds(1000);
        using var source = new WindowsBluetoothSource(time, collector, ttl, staleAfter, unavailableAfter);
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);
        source.SetActive(false);

        await Assert.That((await source.ReadAsync()).Value!.IsStale).IsFalse();

        time.Advance(TimeSpan.FromMilliseconds(100));
        await Assert.That((await source.ReadAsync()).Value!.IsStale).IsFalse();

        time.Advance(TimeSpan.FromMilliseconds(400));
        Result<BluetoothMetrics> stale = await source.ReadAsync();
        await Assert.That(stale.Value!.IsPresent).IsTrue();
        await Assert.That(stale.Value.IsStale).IsTrue().Because("age reaches the configured staleAfter threshold");
        await Assert.That(stale.Value.ErrorCode).IsNull();

        time.Advance(TimeSpan.FromMilliseconds(400));
        Result<BluetoothMetrics> stillUsable = await source.ReadAsync();
        await Assert.That(stillUsable.Value!.IsPresent).IsTrue();
        await Assert.That(stillUsable.Value.IsStale).IsTrue();

        time.Advance(TimeSpan.FromMilliseconds(200));
        Result<BluetoothMetrics> expired = await source.ReadAsync();
        await Assert.That(expired.Value!.IsPresent).IsFalse().Because("past UnavailableAfter the cache is no longer presented");
        await Assert.That(expired.Value.ErrorCode).IsNull();
    }

    [Test]
    public async Task Bluetooth_source_failure_respects_backoff_and_recovers_after_window()
    {
        var time = new StepTimeProvider();
        var collector = new FakeCollector();
        using var source = new WindowsBluetoothSource(time, collector, WindowsBluetoothSource.Ttl, WindowsBluetoothSource.StaleAfter, WindowsBluetoothSource.UnavailableAfter);
        source.SetActive(true);
        await WaitUntilAsync(() => source.RefreshCount == 1 && !source.IsRefreshing);

        time.Advance(TimeSpan.FromSeconds(2.1));
        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, "bt-backoff", "bluetooth"));
        await source.ReadAsync();
        await WaitUntilAsync(() => source.RefreshCount == 2 && !source.IsRefreshing);
        await Assert.That(source.FailureCount).IsEqualTo(1);

        collector.Handler = _ => Task.FromResult(Result<BluetoothMetrics>.Success(SampleMetrics("RecoveredAfterBackoff")));
        time.Advance(TimeSpan.FromMilliseconds(500));
        await source.ReadAsync();
        await Task.Delay(50);
        await Assert.That(collector.Calls).IsEqualTo(2).Because("a failed refresh must keep its backoff window");
        Result<BluetoothMetrics> degraded = await source.ReadAsync();
        await Assert.That(degraded.Value!.IsPresent).IsTrue();
        await Assert.That(degraded.Value.IsStale).IsTrue();
        await Assert.That(degraded.Value.ErrorCode).IsEqualTo(WinTaskErrorCodes.SourceFailed);

        time.Advance(TimeSpan.FromSeconds(5));
        await source.ReadAsync();
        await WaitUntilAsync(() => source.RefreshCount == 3 && !source.IsRefreshing);
        Result<BluetoothMetrics> recovered = await source.ReadAsync();
        await Assert.That(recovered.Value!.AdapterName).IsEqualTo("RecoveredAfterBackoff");
        await Assert.That(recovered.Value.IsStale).IsFalse();
        await Assert.That(recovered.Value.ErrorCode).IsNull();
    }

    [Test]
    public async Task Bluetooth_collector_propagates_cancellation_and_battery_buffer_stays_below_loh()
    {
        using var collector = new WinRtBluetoothCollector();
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.That(async () => await collector.CollectAsync(source.Token)).Throws<OperationCanceledException>();
        await Assert.That(BatteryBufferBytes()).IsLessThan(85_000);
        Dictionary<string, int> empty = BluetoothBatteryProbe.ReadBatteries([]);
        await Assert.That(empty.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Bluetooth_battery_property_parser_and_device_matcher_are_strict()
    {
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x3, [100], out int bytePercent)).IsTrue();
        await Assert.That(bytePercent).IsEqualTo(100);
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x3, [0], out int zeroPercent)).IsTrue();
        await Assert.That(zeroPercent).IsEqualTo(0);
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x3, [101], out _)).IsFalse();
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x3, [], out _)).IsFalse();

        byte[] uint32 = [55, 0, 0, 0];
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x7, uint32, out int uintPercent)).IsTrue();
        await Assert.That(uintPercent).IsEqualTo(55);
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x7, [1, 2], out _)).IsFalse();
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x7, [200, 0, 0, 0], out _)).IsFalse();

        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x5, [42, 0], out int ushortPercent)).IsTrue();
        await Assert.That(ushortPercent).IsEqualTo(42);
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x6, [255, 255, 255, 255], out _)).IsFalse();
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x12, System.Text.Encoding.UTF8.GetBytes("100"), out _)).IsFalse().Because("only integer property types are accepted");
        await Assert.That(BluetoothBatteryProbe.TryParseBattery(0x3, [100], out _)).IsTrue();

        await Assert.That(BluetoothBatteryProbe.MatchesDeviceAddress(
            @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&00010094_PID&0004\9&6F1F9D5&3&00BB431C7A7B_C00000000",
            "00:BB:43:1C:7A:7B")).IsTrue();
        await Assert.That(BluetoothBatteryProbe.MatchesDeviceAddress(
            @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&00010094_PID&0004\9&6F1F9D5&3&00BB431C7A7B_C00000000",
            "98:52:3D:F9:78:E6")).IsFalse();
        await Assert.That(BluetoothBatteryProbe.MatchesDeviceAddress(null, "00:BB:43:1C:7A:7B")).IsFalse();
        await Assert.That(BluetoothBatteryProbe.MatchesDeviceAddress("BTHENUM\\DEV_00BB431C7A7B", "not-an-address")).IsFalse();
        await Assert.That(BluetoothBatteryProbe.FormatBattery(86)).IsEqualTo("86%");

        // UI model append-only field: consumers without battery keep null (never a fabricated 0).
        BluetoothDeviceMetrics device = new("Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true);
        await Assert.That(device.BatteryPercent).IsNull();
        await Assert.That((device with { BatteryPercent = 0 }).BatteryPercent).IsEqualTo((int?)0);
    }

    [Test]
    public async Task Bluetooth_real_collector_completes_within_timeout_and_returns_valid_shape()
    {
        using var collector = new WinRtBluetoothCollector();
        Result<BluetoothMetrics> result = await collector.CollectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        if (!result.IsSuccess)
        {
            // Enumeration timeout is an acceptable degraded result on machines without usable Bluetooth services.
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.SourceFailed);
            return;
        }

        BluetoothMetrics metrics = result.Value!;
        if (!metrics.IsPresent)
        {
            await Assert.That(metrics.RadioState).IsEqualTo(BluetoothRadioState.Unknown);
            await Assert.That(metrics.Devices).IsEmpty();
            return;
        }

        await Assert.That(metrics.Devices.Count).IsGreaterThanOrEqualTo(0);
        if (!string.IsNullOrEmpty(metrics.Address))
        {
            await Assert.That(BluetoothFormat.TryNormalizeAddress(metrics.Address, out _)).IsTrue();
        }

        var connectedAddresses = new List<string>();
        for (int i = 0; i < metrics.Devices.Count; i++)
        {
            BluetoothDeviceMetrics device = metrics.Devices[i];
            await Assert.That(device.Name).IsNotEmpty();
            if (device.Address.Length > 0)
            {
                await Assert.That(BluetoothFormat.TryNormalizeAddress(device.Address, out _)).IsTrue();
            }

            if (device.IsConnected == true)
            {
                if (device.BatteryPercent is { } battery)
                {
                    await Assert.That(battery).IsBetween(0, 100);
                }

                if (device.Address.Length > 0)
                {
                    connectedAddresses.Add(device.Address);
                }
            }
            else
            {
                await Assert.That(device.BatteryPercent).IsNull().Because("battery is only attached for connected devices");
            }
        }

        if (metrics.RadioState == BluetoothRadioState.On && connectedAddresses.Count > 0)
        {
            Dictionary<string, int> batteries = BluetoothBatteryProbe.ReadBatteries(connectedAddresses);
            foreach ((string address, int percent) in batteries)
            {
                await Assert.That(connectedAddresses).Contains(address);
                await Assert.That(percent).IsBetween(0, 100);
            }
        }

        if (metrics.RadioState is BluetoothRadioState.Off or BluetoothRadioState.Disabled)
        {
            await Assert.That(metrics.Connectable).IsNull();
            await Assert.That(metrics.Discoverable).IsNull();
        }
    }
}

internal static class BluetoothTestExtensions
{
    public static BluetoothDeviceMetrics FindByAddress(this IReadOnlyList<BluetoothDeviceMetrics> devices, string address)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (string.Equals(devices[i].Address, address, StringComparison.OrdinalIgnoreCase))
            {
                return devices[i];
            }
        }

        throw new InvalidOperationException("Device not found: " + address);
    }
}
