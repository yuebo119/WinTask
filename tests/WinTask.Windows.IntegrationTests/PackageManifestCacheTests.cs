using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class PackageManifestCacheTests
{
    private sealed class StepTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }

    [Test]
    public async Task Package_manifest_cache_negative_ttl_retries_and_known_results_are_authoritative()
    {
        var time = new StepTimeProvider();
        int calls = 0;
        bool succeed = false;
        var cache = new PackageManifestCache(time, TimeSpan.FromSeconds(30), (_, _) =>
        {
            Interlocked.Increment(ref calls);
            return succeed
                ? new PackageManifestInfo("Calculator", null, IsMultiApp: true, IsKnown: true)
                : default;
        });

        PackageManifestInfo first = cache.Get("Contoso.Calc_1.0_x64__abc", "Contoso.Calc_abc!App");
        await Assert.That(first.IsKnown).IsFalse();
        await Assert.That(first.IsMultiApp).IsFalse();
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(cache.Count).IsEqualTo(1);

        // Within the 30 s negative TTL the failure is cached and the loader is not called again.
        PackageManifestInfo cached = cache.Get("Contoso.Calc_1.0_x64__abc", "Contoso.Calc_abc!App");
        await Assert.That(cached.IsKnown).IsFalse();
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(cache.NegativeHits).IsEqualTo(1L);
        await Assert.That(cache.RetryAttempts).IsEqualTo(0L);

        // After the negative TTL the next call retries; success is recorded and becomes authoritative.
        time.Advance(TimeSpan.FromSeconds(31));
        succeed = true;
        PackageManifestInfo recovered = cache.Get("Contoso.Calc_1.0_x64__abc", "Contoso.Calc_abc!App");
        await Assert.That(recovered.IsKnown).IsTrue();
        await Assert.That(recovered.IsMultiApp).IsTrue();
        await Assert.That(recovered.DisplayName).IsEqualTo("Calculator");
        await Assert.That(calls).IsEqualTo(2);
        await Assert.That(cache.RetryAttempts).IsEqualTo(1L);
        await Assert.That(cache.RetrySuccesses).IsEqualTo(1L);

        time.Advance(TimeSpan.FromSeconds(120));
        PackageManifestInfo knownHit = cache.Get("Contoso.Calc_1.0_x64__abc", "Contoso.Calc_abc!App");
        await Assert.That(knownHit.IsKnown).IsTrue();
        await Assert.That(calls).IsEqualTo(2);
        await Assert.That(cache.KnownHits).IsEqualTo(1L);

        // A package update changes PackageFullName → fresh entry instead of reusing the old one.
        time.Advance(TimeSpan.FromSeconds(1));
        PackageManifestInfo updated = cache.Get("Contoso.Calc_2.0_x64__abc", "Contoso.Calc_abc!App");
        await Assert.That(updated.IsKnown).IsTrue();
        await Assert.That(calls).IsEqualTo(3);

        // Invalidate/clear support package uninstall/update cleanup.
        cache.Invalidate("Contoso.Calc_1.0_x64__abc");
        await Assert.That(cache.Count).IsEqualTo(1);
        cache.Clear();
        await Assert.That(cache.Count).IsEqualTo(0);

        string summary = cache.Describe();
        await Assert.That(summary).Contains("manifestCache.entries=0");
        await Assert.That(summary).Contains("retrySuccesses=1");
    }

    [Test]
    public async Task Package_manifest_cache_is_bounded_and_evicts_oldest_entries()
    {
        var time = new StepTimeProvider();
        var cache = new PackageManifestCache(time, TimeSpan.FromSeconds(30), (_, _) =>
            new PackageManifestInfo("App", null, IsMultiApp: false, IsKnown: true));
        for (int i = 0; i < 300; i++)
        {
            cache.Get("Contoso.App_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_x64__abc", null);
        }

        await Assert.That(cache.Count).IsLessThanOrEqualTo(256);
        await Assert.That(cache.Evictions).IsGreaterThanOrEqualTo(44L);
        string summary = cache.Describe();
        await Assert.That(summary).Contains("known=256");
    }

    [Test]
    public async Task Package_manifest_cache_invalidation_removes_order_entries()
    {
        var time = new StepTimeProvider();
        var cache = new PackageManifestCache(time, TimeSpan.FromSeconds(30), (_, _) =>
            new PackageManifestInfo("App", null, IsMultiApp: false, IsKnown: true));
        for (int i = 0; i < 600; i++)
        {
            string name = "Contoso.Cycle_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_x64__abc";
            cache.Get(name, null);
            cache.Invalidate(name);
        }

        await Assert.That(cache.Count).IsEqualTo(0);
        await Assert.That(cache.TrackedOrderCount).IsEqualTo(0).Because("invalidating an entry must synchronously remove its FIFO entry so the order queue stays bounded");

        cache.Get("Contoso.Keep_1.0_x64__abc", null);
        cache.Get("Contoso.Keep_1.0_x64__abc", null);
        await Assert.That(cache.TrackedOrderCount).IsEqualTo(1).Because("known cache hits do not enqueue duplicate order entries");
        cache.Invalidate("Contoso.Keep_1.0_x64__abc");
        await Assert.That(cache.TrackedOrderCount).IsEqualTo(0);
    }

    [Test]
    public async Task Package_manifest_cache_repeated_failures_are_bounded()
    {
        var time = new StepTimeProvider();
        int calls = 0;
        var cache = new PackageManifestCache(time, TimeSpan.MinValue, (_, _) =>
        {
            Interlocked.Increment(ref calls);
            return default;
        });
        // Zero/negative TTL clamps to 0 (each call may retry), but failure count stops after 5 retries
        // (1 initial read + 5 bounded retries = 6 loader calls).
        for (int i = 0; i < 10; i++)
        {
            cache.Get("Contoso.Fail_1.0_x64__abc", null);
        }

        await Assert.That(calls).IsEqualTo(6);
        await Assert.That(cache.NegativeHits).IsGreaterThanOrEqualTo(4L);
    }
}
