using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Per-source health with exponential-style backoff (1 → 2 → 5 → 30 seconds) from
/// docs/wintask-architecture-design.md §3.1. A recovered source rebuilds its baseline.
/// </summary>
public sealed class SourceHealthTracker
{
    private static readonly long[] s_backoffMs = [1000, 2000, 5000, 30000];
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public bool ShouldAttempt(string sourceName, long nowUnixMs, long? nowMonotonicMs = null)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(sourceName, out Entry? entry))
            {
                return true;
            }

            long monotonicNow = nowMonotonicMs ?? nowUnixMs;
            return entry.ConsecutiveFailures == 0 || monotonicNow >= entry.NextRetryMonotonicMs;
        }
    }

    /// <summary>Next retry deadline in the caller's clock (Unix ms for legacy callers, monotonic for the coordinator).</summary>
    public long NextRetryUnixMs(string sourceName)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(sourceName, out Entry? entry) ? entry.NextRetryMonotonicMs : 0;
        }
    }

    public void RecordSuccess(string sourceName, long nowUnixMs, long? nowMonotonicMs = null)
    {
        lock (_gate)
        {
            _entries[sourceName] = new Entry(0, nowUnixMs, 0, 0, null);
        }
    }

    public void RecordFailure(string sourceName, long nowUnixMs, string? error, long? nowMonotonicMs = null)
    {
        lock (_gate)
        {
            int failures = _entries.TryGetValue(sourceName, out Entry? prev) ? prev.ConsecutiveFailures + 1 : 1;
            long backoff = s_backoffMs[Math.Min(failures - 1, s_backoffMs.Length - 1)];
            long monotonicNow = nowMonotonicMs ?? nowUnixMs;
            _entries[sourceName] = new Entry(
                failures,
                prev?.LastSuccessUnixMs ?? 0,
                nowUnixMs + backoff,
                monotonicNow + backoff,
                error);
        }
    }

    public SourceHealth GetHealth(string sourceName)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(sourceName, out Entry? entry) || entry.ConsecutiveFailures == 0)
            {
                return SourceHealth.Healthy(sourceName, entry?.LastSuccessUnixMs ?? 0);
            }

            SourceState state = entry.ConsecutiveFailures >= 2 ? SourceState.Unavailable : SourceState.Degraded;
            return new SourceHealth(
                sourceName,
                state,
                entry.LastSuccessUnixMs,
                entry.LastError,
                entry.ConsecutiveFailures,
                entry.NextRetryUnixDisplay);
        }
    }

    public IReadOnlyList<SourceHealth> SnapshotAll()
    {
        lock (_gate)
        {
            var result = new List<SourceHealth>(_entries.Count);
            foreach ((string name, Entry entry) in _entries)
            {
                SourceState state = entry.ConsecutiveFailures == 0
                    ? SourceState.Healthy
                    : entry.ConsecutiveFailures >= 2 ? SourceState.Unavailable : SourceState.Degraded;
                result.Add(new SourceHealth(
                    name,
                    state,
                    entry.LastSuccessUnixMs,
                    entry.LastError,
                    entry.ConsecutiveFailures,
                    entry.NextRetryUnixDisplay));
            }

            // Sources are read concurrently, so completion order is nondeterministic.
            // Publish health in the canonical source order to keep UI/status output stable.
            result.Sort(static (a, b) =>
            {
                int rank = SourceRank(a.SourceName).CompareTo(SourceRank(b.SourceName));
                return rank != 0 ? rank : string.CompareOrdinal(a.SourceName, b.SourceName);
            });
            return result;
        }
    }

    private static int SourceRank(string name) => name switch
    {
        SourceNames.NtSnapshot => 0,
        SourceNames.Gpu => 1,
        SourceNames.Disk => 2,
        SourceNames.Network => 3,
        SourceNames.EtwNetwork => 4,
        SourceNames.Battery => 5,
        SourceNames.WorkUnit => 6,
        SourceNames.Bluetooth => 7,
        _ => 100,
    };

    private sealed record Entry(
        int ConsecutiveFailures,
        long LastSuccessUnixMs,
        long NextRetryUnixDisplay,
        long NextRetryMonotonicMs,
        string? LastError);
}
