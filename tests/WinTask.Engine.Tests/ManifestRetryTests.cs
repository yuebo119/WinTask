using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ManifestRetryTests
{
    private const string PackageFullName = "Contoso.App_1.0.0.0_x64__8wekyb3d8bbwe";
    private const string PackageFamily = "Contoso.App_8wekyb3d8bbwe";
    private const string Aumid = "Contoso.App_8wekyb3d8bbwe!App";

    private sealed class SwitchableManifestResolver : IProcessMetadataResolver
    {
        public bool Known { get; set; }

        public bool MultiApp { get; set; }

        public int Calls;

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return ValueTask.FromResult(Result<ProcessMetadata>.Success(new ProcessMetadata(
                key,
                Path: @"C:\Program Files\WindowsApps\Contoso.App\app.exe",
                PackageFullName: PackageFullName,
                PackageFamilyName: PackageFamily,
                ApplicationUserModelId: Aumid,
                PackageIsMultiApp: MultiApp,
                PackageManifestKnown: Known)));
        }
    }

    private sealed class SingleProcessColumns
    {
        public SingleProcessColumns(ProcessKey key)
        {
            Columns = new ProcessColumns(1);
            Columns.EnsureCapacity(1);
            Columns.Count = 1;
            Columns.Keys[0] = key;
            Columns.Names[0] = "app.exe";
            Columns.Flags[0] = ProcessFlags.None;
            Columns.CpuPercents[0] = 5d;
        }

        public ProcessColumns Columns { get; }

        public int Count => 1;
    }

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
    public async Task Unknown_manifest_is_retried_in_background_after_negative_ttl_with_bounded_attempts()
    {
        var time = new ManualTimeProvider();
        var resolver = new SwitchableManifestResolver();
        var service = new ProcessMetadataService(
            resolver,
            maxEntries: 16,
            timeProvider: time,
            manifestRetryInterval: TimeSpan.FromSeconds(30),
            maxManifestRetries: 2);
        var key = new ProcessKey(100, 10_000);
        var holder = new SingleProcessColumns(key);

        service.RequestPrefetch(holder.Columns, holder.Count);
        await WaitUntilAsync(() => service.Count == 1);
        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(service.TryGet(key)!.PackageManifestKnown).IsFalse();
        await Assert.That(service.ManifestRetryTrackedCount).IsEqualTo(1);

        // Within the negative TTL the unknown metadata stays cached and is not re-resolved.
        service.RequestPrefetch(holder.Columns, holder.Count);
        await Task.Delay(80);
        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(service.ManifestRetryEvictions).IsEqualTo(0L);

        // After 30 s the entry is evicted and re-resolved once (background prefetch thread).
        time.Advance(TimeSpan.FromSeconds(31));
        service.RequestPrefetch(holder.Columns, holder.Count);
        await WaitUntilAsync(() => resolver.Calls == 2 && service.Count == 1);
        await Assert.That(service.ManifestRetryEvictions).IsEqualTo(1L);

        // Second retry allowed.
        time.Advance(TimeSpan.FromSeconds(31));
        service.RequestPrefetch(holder.Columns, holder.Count);
        await WaitUntilAsync(() => resolver.Calls == 3 && service.Count == 1);
        await Assert.That(service.ManifestRetryEvictions).IsEqualTo(2L);

        // Retry budget exhausted: stays conservatively unknown, no further resolver calls.
        time.Advance(TimeSpan.FromSeconds(31));
        service.RequestPrefetch(holder.Columns, holder.Count);
        await Task.Delay(120);
        await Assert.That(resolver.Calls).IsEqualTo(3);
        await Assert.That(service.ManifestRetriesGaveUp).IsEqualTo(1L);
        ProcessMetadata cached = service.TryGet(key)!;
        await Assert.That(cached.PackageManifestKnown).IsFalse();
        await Assert.That(cached.PackageIsMultiApp).IsFalse();
        string diagnostics = service.FormatManifestRetryDiagnostics();
        await Assert.That(diagnostics).Contains("manifestRetry.evictions=2");
        await Assert.That(diagnostics).Contains("gaveUp=1");
    }

    [Test]
    public async Task Successful_manifest_retry_upgrades_grouping_from_pkg_to_aumid_and_stays_cached()
    {
        var time = new ManualTimeProvider();
        var resolver = new SwitchableManifestResolver();
        var service = new ProcessMetadataService(
            resolver,
            maxEntries: 16,
            timeProvider: time,
            manifestRetryInterval: TimeSpan.FromSeconds(30),
            maxManifestRetries: 5);
        var key = new ProcessKey(100, 10_000);
        var holder = new SingleProcessColumns(key);

        service.RequestPrefetch(holder.Columns, holder.Count);
        await WaitUntilAsync(() => service.Count == 1);
        var tracker = new ProcessMetricsTracker();
        var batch = new RawProcessBatch(
            [new RawProcessSample(key, 0, "app.exe", null, 0, 1, 1, 8, 1, 1024, 2048, 4096, 0, 0, 0, 0, 0, 0, false, false, false, false)],
            CpuSystemMetrics.Unavailable,
            MemorySystemMetrics.Unavailable,
            1,
            1);
        var columns = new ProcessColumns(1);
        tracker.BuildColumns(batch, null, null, service.Snapshot(), 0, columns);
        await Assert.That(columns.Row(0).GroupKey).IsEqualTo("pkg:" + PackageFamily);
        await Assert.That(columns.Row(0).IdentitySource).IsEqualTo(ProcessIdentitySource.PackageIdentity);

        // Manifest read recovers on retry: known multi-app → next snapshot groups by aumid:.
        resolver.Known = true;
        resolver.MultiApp = true;
        time.Advance(TimeSpan.FromSeconds(31));
        service.RequestPrefetch(holder.Columns, holder.Count);
        await WaitUntilAsync(() => resolver.Calls == 2 && service.Count == 1 && service.TryGet(key)?.PackageManifestKnown == true);
        var updatedColumns = new ProcessColumns(1);
        tracker.BuildColumns(batch, null, null, service.Snapshot(), 0, updatedColumns);
        await Assert.That(updatedColumns.Row(0).GroupKey).IsEqualTo("aumid:" + Aumid);
        await Assert.That(updatedColumns.Row(0).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(updatedColumns.Row(0).GroupKey).DoesNotContain("pkg:");

        // Known manifests are authoritative and no longer tracked for retry.
        await Assert.That(service.ManifestRetryTrackedCount).IsEqualTo(0);
        int callsAfterKnown = resolver.Calls;
        time.Advance(TimeSpan.FromSeconds(31));
        service.RequestPrefetch(holder.Columns, holder.Count);
        await Task.Delay(80);
        await Assert.That(resolver.Calls).IsEqualTo(callsAfterKnown);
    }

    [Test]
    public async Task Conservative_grouping_rules_hold_for_unknown_single_and_inferred_multi_aumids()
    {
        RawProcessSample Raw(uint pid, long creation) =>
            new(new ProcessKey(pid, creation), 0, "app.exe", null, 0, 1, 1, 8, 1, 1024, 2048, 4096, 0, 0, 0, 0, 0, 0, false, false, false, false);
        ProcessMetadata Meta(uint pid, long creation, string aumid, bool known, bool multi) =>
            new(new ProcessKey(pid, creation),
                PackageFullName: PackageFullName,
                PackageFamilyName: PackageFamily,
                ApplicationUserModelId: aumid,
                PackageIsMultiApp: multi,
                PackageManifestKnown: known);

        // Unknown manifest + single observed AUMID: conservative pkg: key.
        ProcessKey firstKey = new(10, 10_010);
        var singleBatch = new RawProcessBatch([Raw(10, 10_010)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var singleColumns = new ProcessColumns(1);
        new ProcessMetricsTracker().BuildColumns(
            singleBatch,
            null,
            null,
            new Dictionary<ProcessKey, ProcessMetadata> { [firstKey] = Meta(10, 10_010, Aumid, known: false, multi: false) },
            0,
            singleColumns);
        await Assert.That(singleColumns.Row(0).GroupKey).IsEqualTo("pkg:" + PackageFamily);

        // Unknown manifest + second distinct AUMID in the same snapshot: inferred multi-app split.
        ProcessKey secondKey = new(11, 10_011);
        var multiRows = new RawProcessBatch([Raw(10, 10_010), Raw(11, 10_011)], CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, 1, 1);
        var inferredColumns = new ProcessColumns(2);
        new ProcessMetricsTracker().BuildColumns(
            multiRows,
            null,
            null,
            new Dictionary<ProcessKey, ProcessMetadata>
            {
                [firstKey] = Meta(10, 10_010, Aumid, known: false, multi: false),
                [secondKey] = Meta(11, 10_011, "Contoso.App_8wekyb3d8bbwe!Second", known: false, multi: false),
            },
            0,
            inferredColumns);
        await Assert.That(inferredColumns.Row(0).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(inferredColumns.Row(1).IdentitySource).IsEqualTo(ProcessIdentitySource.AppUserModelId);
        await Assert.That(inferredColumns.Row(1).GroupKey).Contains("!Second");

        // Known single-app manifest ignores same-family multiple AUMIDs (authoritative IsKnown).
        var knownSingleColumns = new ProcessColumns(2);
        new ProcessMetricsTracker().BuildColumns(
            multiRows,
            null,
            null,
            new Dictionary<ProcessKey, ProcessMetadata>
            {
                [firstKey] = Meta(10, 10_010, Aumid, known: true, multi: false),
                [secondKey] = Meta(11, 10_011, "Contoso.App_8wekyb3d8bbwe!Second", known: true, multi: false),
            },
            0,
            knownSingleColumns);
        await Assert.That(knownSingleColumns.Row(0).GroupKey).IsEqualTo("pkg:" + PackageFamily);
        await Assert.That(knownSingleColumns.Row(1).GroupKey).IsEqualTo("pkg:" + PackageFamily);

        // Known multi-app manifest with one observed AUMID splits by aumid:.
        var knownMultiColumns = new ProcessColumns(1);
        new ProcessMetricsTracker().BuildColumns(
            singleBatch,
            null,
            null,
            new Dictionary<ProcessKey, ProcessMetadata> { [firstKey] = Meta(10, 10_010, Aumid, known: true, multi: true) },
            0,
            knownMultiColumns);
        await Assert.That(knownMultiColumns.Row(0).GroupKey).IsEqualTo("aumid:" + Aumid);
    }
}
