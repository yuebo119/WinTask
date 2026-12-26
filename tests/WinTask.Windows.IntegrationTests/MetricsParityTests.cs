using System;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

/// <summary>Pure helpers behind Task Manager parity for memory cache and disk pagefile classification.</summary>
public sealed class MetricsParityTests
{
    [Test]
    public async Task Cached_memory_uses_modified_and_standby_pages()
    {
        var counters = new ulong[13];
        counters[2] = 100; // ModifiedPageCount
        counters[3] = 10; // ModifiedNoWritePageCount
        for (int i = 5; i <= 12; i++)
        {
            counters[i] = 25; // Standby PageCountByPriority[0..7]
        }

        long? cached = NativeProcessSnapshotSource.ComputeCachedBytes(counters, 4096);
        await Assert.That(cached).IsEqualTo((long)(310 * 4096));
        await Assert.That(NativeProcessSnapshotSource.ComputeCachedBytes(counters.AsSpan(0, 12), 4096)).IsNull();
        await Assert.That(NativeProcessSnapshotSource.ComputeCachedBytes(new ulong[13], 4096)).IsNull();
        await Assert.That(NativeProcessSnapshotSource.TryReadCachedBytes(Environment.SystemPageSize)).IsNotNull();
    }

    [Test]
    public async Task Page_file_roots_handle_relative_existing_and_quoted_entries()
    {
        await Assert.That(DiskProbe.ResolvePageFileRoots(["pagefile.sys 0 0 "], null, @"C:\")).IsEquivalentTo([@"C:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots(["D:\\pagefile.sys 0 0"], [@"\??\E:\Windows\pagefile.sys"], @"C:\")).IsEquivalentTo([@"E:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots(["D:\\pagefile.sys 0 0"], [], @"C:\")).IsEmpty();
        await Assert.That(DiskProbe.ResolvePageFileRoots(["\"F:\\My Pagefile\\pagefile.sys\" 1024 2048"], null, @"C:\")).IsEquivalentTo([@"F:\"]);
        await Assert.That(DiskProbe.ResolvePageFileRoots([@"?:\pagefile.sys 0 0"], null, @"C:\")).IsEquivalentTo([@"C:\"]);
    }
}
