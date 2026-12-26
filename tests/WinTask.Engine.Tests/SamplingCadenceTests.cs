using System;
using System.Threading.Tasks;

namespace WinTask.Engine.Tests;

public sealed class SamplingCadenceTests
{
    [Test]
    public async Task Sampling_deadline_compensates_sample_duration_and_resyncs_after_overrun()
    {
        // 1 tick per millisecond: sample starts at 0 and takes 50 ms, next start stays on the 1 s boundary.
        (long nextDue, TimeSpan delay) = SamplingCoordinator.PlanNextTick(0, 50, 1000, 1000);
        await Assert.That(nextDue).IsEqualTo(1000L);
        await Assert.That(delay).IsEqualTo(TimeSpan.FromMilliseconds(950));

        (nextDue, delay) = SamplingCoordinator.PlanNextTick(1000, 1050, 1000, 1000);
        await Assert.That(nextDue).IsEqualTo(2000L);
        await Assert.That(delay).IsEqualTo(TimeSpan.FromMilliseconds(950));

        // A sample that overran the interval resynchronizes to now and restarts immediately.
        (nextDue, delay) = SamplingCoordinator.PlanNextTick(2000, 3200, 1000, 1000);
        await Assert.That(nextDue).IsEqualTo(3200L);
        await Assert.That(delay).IsEqualTo(TimeSpan.Zero);

        // Idle/paused ticks keep the full interval; invalid inputs never spin.
        (nextDue, delay) = SamplingCoordinator.PlanNextTick(0, 0, 1000, 1000);
        await Assert.That(nextDue).IsEqualTo(1000L);
        await Assert.That(delay).IsEqualTo(TimeSpan.FromMilliseconds(1000));
        (nextDue, delay) = SamplingCoordinator.PlanNextTick(0, 0, 0, 1000);
        await Assert.That(nextDue).IsEqualTo(0L);
        await Assert.That(delay).IsEqualTo(TimeSpan.Zero);
    }
}
