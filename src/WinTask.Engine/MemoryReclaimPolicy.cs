using System;
using System.Threading;

namespace WinTask.Engine;

/// <summary>Why a memory reclaim was requested.</summary>
public enum MemoryReclaimReason
{
    PageLeft = 0,
    IdleInactive = 1,
}

/// <summary>The GC action selected for one reclaim.</summary>
public enum MemoryReclaimAction
{
    None = 0,
    BackgroundNonBlocking = 1,
    CompactingBlocking = 2,
    AggressiveCompacting = 3,
}

/// <summary>Mode selected by WT_MEMORY_RECLAIM (0/off disables reclaim for rollback and A/B).</summary>
public enum MemoryReclaimMode
{
    Auto = 0,
    Disabled = 1,
    Background = 2,
    Compacting = 3,
    Aggressive = 4,
}

/// <summary>Decision for one reclaim request; <see cref="Action"/> is None when gated out.</summary>
public readonly record struct MemoryReclaimDecision(MemoryReclaimAction Action, MemoryReclaimReason Reason)
{
    public static MemoryReclaimDecision None => default;

    public bool ShouldReclaim => Action != MemoryReclaimAction.None;
}

/// <summary>
/// Pure gate for controlled memory reclaim: cooldown, allocation-growth threshold, modal/blocked
/// state and active-window strategy. Reclaim is best-effort and must never run a blocking full GC
/// for an active foreground window in Auto mode.
/// </summary>
public sealed class MemoryReclaimPolicy
{
    public const long DefaultCooldownMs = 15_000;
    public const long DefaultMinAllocatedBytes = 16L * 1024 * 1024;

    private readonly object _gate = new();
    private bool _hasBaseline;
    private long _baselineTimestampMs;
    private long _baselineAllocatedBytes;
    private bool _hasReclaimed;
    private long _lastReclaimTimestampMs;
    private long _lastReclaimAllocatedBytes;
    private long _reclaimCount;

    public MemoryReclaimMode Mode { get; set; } = MemoryReclaimMode.Auto;

    public long CooldownMs { get; set; } = DefaultCooldownMs;

    public long MinAllocatedBytes { get; set; } = DefaultMinAllocatedBytes;

    public bool Enabled => Mode != MemoryReclaimMode.Disabled;

    public long ReclaimCount => Interlocked.Read(ref _reclaimCount);

    public static MemoryReclaimMode ParseMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return MemoryReclaimMode.Auto;
        }

        string normalized = value.Trim();
        if (normalized.Equals("0", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("false", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("off", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("none", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("disabled", StringComparison.OrdinalIgnoreCase))
        {
            return MemoryReclaimMode.Disabled;
        }

        if (normalized.Equals("bg", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("background", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("nonblocking", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("a", StringComparison.OrdinalIgnoreCase))
        {
            return MemoryReclaimMode.Background;
        }

        if (normalized.Equals("compact", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("compacting", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("b", StringComparison.OrdinalIgnoreCase))
        {
            return MemoryReclaimMode.Compacting;
        }

        if (normalized.Equals("aggressive", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("aggr", StringComparison.OrdinalIgnoreCase))
        {
            return MemoryReclaimMode.Aggressive;
        }

        return MemoryReclaimMode.Auto;
    }

    /// <summary>Records the startup allocation baseline; the first reclaim only needs growth since here.</summary>
    public void ResetBaseline(long nowMs, long allocatedBytes)
    {
        lock (_gate)
        {
            _hasBaseline = true;
            _baselineTimestampMs = nowMs;
            _baselineAllocatedBytes = allocatedBytes;
            _hasReclaimed = false;
            _lastReclaimTimestampMs = 0;
            _lastReclaimAllocatedBytes = 0;
            Interlocked.Exchange(ref _reclaimCount, 0);
        }
    }

    /// <summary>True when both cooldown and allocation-growth gates currently allow a reclaim.</summary>
    public bool IsReclaimDue(long nowMs, long allocatedBytes)
    {
        lock (_gate)
        {
            if (Mode == MemoryReclaimMode.Disabled || !_hasBaseline)
            {
                return false;
            }

            long referenceTimestamp = _hasReclaimed ? _lastReclaimTimestampMs : _baselineTimestampMs;
            long referenceAllocated = _hasReclaimed ? _lastReclaimAllocatedBytes : _baselineAllocatedBytes;
            if (_hasReclaimed && nowMs - referenceTimestamp < CooldownMs)
            {
                return false;
            }

            return allocatedBytes - referenceAllocated >= MinAllocatedBytes;
        }
    }

    /// <summary>
    /// Evaluates and atomically consumes a reclaim slot. Returns None when blocked, disabled,
    /// cooling down, below the allocation-growth threshold, or when the strategy skips an active
    /// window (Compacting/Aggressive modes only run while inactive).
    /// </summary>
    public MemoryReclaimDecision TryAcquire(
        long nowMs,
        long allocatedBytes,
        MemoryReclaimReason reason,
        bool blocked,
        bool activeWindow)
    {
        if (blocked)
        {
            return MemoryReclaimDecision.None;
        }

        lock (_gate)
        {
            if (Mode == MemoryReclaimMode.Disabled || !_hasBaseline)
            {
                return MemoryReclaimDecision.None;
            }

            long referenceTimestamp = _hasReclaimed ? _lastReclaimTimestampMs : _baselineTimestampMs;
            long referenceAllocated = _hasReclaimed ? _lastReclaimAllocatedBytes : _baselineAllocatedBytes;
            if (_hasReclaimed && nowMs - referenceTimestamp < CooldownMs)
            {
                return MemoryReclaimDecision.None;
            }

            if (allocatedBytes - referenceAllocated < MinAllocatedBytes)
            {
                return MemoryReclaimDecision.None;
            }

            MemoryReclaimAction action = SelectAction(Mode, reason, activeWindow);
            if (action == MemoryReclaimAction.None)
            {
                return MemoryReclaimDecision.None;
            }

            _hasReclaimed = true;
            _lastReclaimTimestampMs = nowMs;
            _lastReclaimAllocatedBytes = allocatedBytes;
            Interlocked.Increment(ref _reclaimCount);
            return new MemoryReclaimDecision(action, reason);
        }
    }

    private static MemoryReclaimAction SelectAction(MemoryReclaimMode mode, MemoryReclaimReason reason, bool activeWindow) =>
        mode switch
        {
            MemoryReclaimMode.Background => MemoryReclaimAction.BackgroundNonBlocking,
            MemoryReclaimMode.Compacting => activeWindow ? MemoryReclaimAction.None : MemoryReclaimAction.CompactingBlocking,
            MemoryReclaimMode.Aggressive => activeWindow ? MemoryReclaimAction.None : MemoryReclaimAction.AggressiveCompacting,
            MemoryReclaimMode.Auto => reason == MemoryReclaimReason.PageLeft && activeWindow
                ? MemoryReclaimAction.BackgroundNonBlocking
                : activeWindow
                    ? MemoryReclaimAction.None
                    : MemoryReclaimAction.CompactingBlocking,
            _ => MemoryReclaimAction.None,
        };
}
