using System;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class BoundedStringPoolTests
{
    [Test]
    public async Task Intern_reuses_existing_instances_and_bounds_capacity()
    {
        var pool = new BoundedStringPool(3);
        string alpha = pool.Intern("alpha".AsSpan());
        string beta = pool.Intern("beta".AsSpan());
        string gamma = pool.Intern("gamma".AsSpan());
        await Assert.That(ReferenceEquals(alpha, pool.Intern("alpha".AsSpan()))).IsTrue();
        await Assert.That(pool.Count).IsEqualTo(3);

        // Touching alpha makes beta the least recently used entry.
        _ = pool.Intern("alpha".AsSpan());
        string delta = pool.Intern("delta".AsSpan());
        await Assert.That(pool.Count).IsEqualTo(3);
        await Assert.That(ReferenceEquals(alpha, pool.Intern("alpha".AsSpan()))).IsTrue();
        await Assert.That(ReferenceEquals(gamma, pool.Intern("gamma".AsSpan()))).IsTrue();
        await Assert.That(ReferenceEquals(delta, pool.Intern("delta".AsSpan()))).IsTrue();
        await Assert.That(ReferenceEquals(beta, pool.Intern("beta".AsSpan()))).IsFalse()
            .Because("the least recently used entry is evicted individually instead of clearing the whole pool");
    }

    [Test]
    public async Task Clear_resets_tracked_entries()
    {
        var pool = new BoundedStringPool(2);
        _ = pool.Intern("alpha".AsSpan());
        pool.Clear();
        await Assert.That(pool.Count).IsEqualTo(0);
    }
}
