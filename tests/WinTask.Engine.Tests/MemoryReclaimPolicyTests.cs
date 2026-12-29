using System.Threading.Tasks;

namespace WinTask.Engine.Tests;

public sealed class MemoryReclaimPolicyTests
{
    private const long Mb = 1024L * 1024;
    private const long Now = 100_000;

    private static MemoryReclaimPolicy Policy(MemoryReclaimMode mode = MemoryReclaimMode.Auto, long baselineAllocated = 100 * Mb)
    {
        var policy = new MemoryReclaimPolicy { Mode = mode };
        policy.ResetBaseline(Now, baselineAllocated);
        return policy;
    }

    [Test]
    public async Task Active_page_leave_uses_nonblocking_action_and_respects_growth_threshold()
    {
        MemoryReclaimPolicy policy = Policy();
        await Assert.That(policy.IsReclaimDue(Now + 3_000, 115 * Mb)).IsFalse().Because("growth below the 16 MB default must not reclaim");

        long allocated = 130 * Mb;
        MemoryReclaimDecision decision = policy.TryAcquire(Now + 3_000, allocated, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(decision.ShouldReclaim).IsTrue();
        await Assert.That(decision.Action).IsEqualTo(MemoryReclaimAction.BackgroundNonBlocking);
        await Assert.That(decision.Reason).IsEqualTo(MemoryReclaimReason.PageLeft);
        await Assert.That(policy.ReclaimCount).IsEqualTo(1L);
    }

    [Test]
    public async Task Inactive_page_leave_and_idle_use_compacting_blocking_and_active_idle_is_skipped()
    {
        MemoryReclaimPolicy pagePolicy = Policy();
        MemoryReclaimDecision pageLeave = pagePolicy.TryAcquire(Now + 1_000, 140 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: false);
        await Assert.That(pageLeave.Action).IsEqualTo(MemoryReclaimAction.CompactingBlocking);

        MemoryReclaimPolicy idlePolicy = Policy();
        MemoryReclaimDecision activeIdle = idlePolicy.TryAcquire(Now + 5_000, 140 * Mb, MemoryReclaimReason.IdleInactive, blocked: false, activeWindow: true);
        await Assert.That(activeIdle.ShouldReclaim).IsFalse().Because("an active foreground window must never get a blocking full GC");

        MemoryReclaimDecision inactiveIdle = idlePolicy.TryAcquire(Now + 5_000, 140 * Mb, MemoryReclaimReason.IdleInactive, blocked: false, activeWindow: false);
        await Assert.That(inactiveIdle.Action).IsEqualTo(MemoryReclaimAction.CompactingBlocking);
    }

    [Test]
    public async Task Cooldown_and_allocated_growth_gates_apply_after_the_first_reclaim()
    {
        MemoryReclaimPolicy policy = Policy();
        MemoryReclaimDecision first = policy.TryAcquire(Now + 1_000, 130 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(first.ShouldReclaim).IsTrue();

        await Assert.That(policy.IsReclaimDue(Now + 10_000, 260 * Mb)).IsFalse().Because("10 s is inside the 15 s cooldown");
        MemoryReclaimDecision cooledTooEarly = policy.TryAcquire(Now + 15_999, 260 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(cooledTooEarly.ShouldReclaim).IsFalse();

        await Assert.That(policy.IsReclaimDue(Now + 17_000, 140 * Mb)).IsFalse().Because("only 10 MB grew since the last reclaim");
        MemoryReclaimDecision smallGrowth = policy.TryAcquire(Now + 17_000, 140 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(smallGrowth.ShouldReclaim).IsFalse();

        MemoryReclaimDecision second = policy.TryAcquire(Now + 17_001, 147 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(second.ShouldReclaim).IsTrue().Because("both cooldown and 16 MB growth are satisfied");
        await Assert.That(policy.ReclaimCount).IsEqualTo(2L);
    }

    [Test]
    public async Task Blocked_or_disabled_policy_never_consumes_a_reclaim_slot()
    {
        MemoryReclaimPolicy policy = Policy();
        MemoryReclaimDecision blocked = policy.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: true, activeWindow: true);
        await Assert.That(blocked.ShouldReclaim).IsFalse();
        await Assert.That(policy.ReclaimCount).IsEqualTo(0L);

        policy.Mode = MemoryReclaimMode.Disabled;
        MemoryReclaimDecision disabled = policy.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(disabled.ShouldReclaim).IsFalse();
        await Assert.That(policy.IsReclaimDue(Now + 1_000, 190 * Mb)).IsFalse();

        policy.Mode = MemoryReclaimMode.Auto;
        MemoryReclaimDecision allowed = policy.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(allowed.ShouldReclaim).IsTrue().Because("the blocked attempt must not have started the cooldown");
    }

    [Test]
    public async Task Forced_modes_select_the_expected_actions_and_compact_modes_skip_active_windows()
    {
        MemoryReclaimPolicy background = Policy(MemoryReclaimMode.Background);
        MemoryReclaimDecision backgroundDecision = background.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(backgroundDecision.Action).IsEqualTo(MemoryReclaimAction.BackgroundNonBlocking);

        MemoryReclaimPolicy compacting = Policy(MemoryReclaimMode.Compacting);
        MemoryReclaimDecision compactActive = compacting.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(compactActive.ShouldReclaim).IsFalse();
        MemoryReclaimDecision compactInactive = compacting.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: false);
        await Assert.That(compactInactive.Action).IsEqualTo(MemoryReclaimAction.CompactingBlocking);

        MemoryReclaimPolicy aggressive = Policy(MemoryReclaimMode.Aggressive);
        MemoryReclaimDecision aggressiveActive = aggressive.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(aggressiveActive.ShouldReclaim).IsFalse();
        MemoryReclaimDecision aggressiveInactive = aggressive.TryAcquire(Now + 1_000, 190 * Mb, MemoryReclaimReason.IdleInactive, blocked: false, activeWindow: false);
        await Assert.That(aggressiveInactive.Action).IsEqualTo(MemoryReclaimAction.AggressiveCompacting);
    }

    [Test]
    public async Task Mode_parsing_accepts_documented_switches_and_defaults_to_auto()
    {
        await Assert.That(MemoryReclaimPolicy.ParseMode(null)).IsEqualTo(MemoryReclaimMode.Auto);
        await Assert.That(MemoryReclaimPolicy.ParseMode("")).IsEqualTo(MemoryReclaimMode.Auto);
        await Assert.That(MemoryReclaimPolicy.ParseMode("0")).IsEqualTo(MemoryReclaimMode.Disabled);
        await Assert.That(MemoryReclaimPolicy.ParseMode(" OFF ")).IsEqualTo(MemoryReclaimMode.Disabled);
        await Assert.That(MemoryReclaimPolicy.ParseMode("bg")).IsEqualTo(MemoryReclaimMode.Background);
        await Assert.That(MemoryReclaimPolicy.ParseMode("nonblocking")).IsEqualTo(MemoryReclaimMode.Background);
        await Assert.That(MemoryReclaimPolicy.ParseMode("compact")).IsEqualTo(MemoryReclaimMode.Compacting);
        await Assert.That(MemoryReclaimPolicy.ParseMode("aggressive")).IsEqualTo(MemoryReclaimMode.Aggressive);
        await Assert.That(MemoryReclaimPolicy.ParseMode("1")).IsEqualTo(MemoryReclaimMode.Auto);
        await Assert.That(MemoryReclaimPolicy.ParseMode("auto")).IsEqualTo(MemoryReclaimMode.Auto);
        await Assert.That(MemoryReclaimPolicy.ParseMode("unknown")).IsEqualTo(MemoryReclaimMode.Auto);
    }

    [Test]
    public async Task Missing_baseline_blocks_reclaim_until_reset()
    {
        var policy = new MemoryReclaimPolicy();
        MemoryReclaimDecision beforeBaseline = policy.TryAcquire(Now, 500 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(beforeBaseline.ShouldReclaim).IsFalse();
        await Assert.That(policy.IsReclaimDue(Now, 500 * Mb)).IsFalse();

        policy.ResetBaseline(Now, 50 * Mb);
        MemoryReclaimDecision afterBaseline = policy.TryAcquire(Now + 1, 80 * Mb, MemoryReclaimReason.PageLeft, blocked: false, activeWindow: true);
        await Assert.That(afterBaseline.ShouldReclaim).IsTrue();
    }
}
