using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace WinTask.Windows;

/// <summary>Immutable per-logical-processor frequency sample plus the aggregate _Total clock and collection timestamp.</summary>
internal sealed record CpuFrequencySnapshot(double?[] Values, long SampledAtTimestamp, double? MeasuredBaseMhz, double? TotalMhz = null);

/// <summary>Freshness rules shared by the PDH CPU frequency snapshot and its consumers.</summary>
internal static class CpuFrequencyFreshness
{
    public const int SampleIntervalMs = 700;
    public const double MinimumMaxAgeMs = 2500d;

    /// <summary>max(3 × 700 ms, 2.5 s), matching the project freshness rule style.</summary>
    public static double MaxAgeMs => Math.Max(3d * SampleIntervalMs, MinimumMaxAgeMs);

    public static bool IsFresh(long sampledAtTimestamp, long nowTimestamp, double maxAgeMs)
    {
        if (maxAgeMs < 0 || nowTimestamp < sampledAtTimestamp || Stopwatch.Frequency <= 0)
        {
            return false;
        }

        double ageMs = (nowTimestamp - sampledAtTimestamp) * 1000d / Stopwatch.Frequency;
        return double.IsFinite(ageMs) && ageMs <= maxAgeMs;
    }
}

/// <summary>
/// Single-writer/multi-reader immutable snapshot slot. Only successful samples publish a new
/// snapshot, so a failed collection never refreshes the timestamp.
/// </summary>
internal sealed class CpuFrequencySnapshotStore
{
    private CpuFrequencySnapshot? _latest;

    public CpuFrequencySnapshot? Latest => Volatile.Read(ref _latest);

    public void Publish(CpuFrequencySnapshot snapshot) => Volatile.Write(ref _latest, snapshot);

    public bool TryGetFresh(long nowTimestamp, double maxAgeMs, [NotNullWhen(true)] out CpuFrequencySnapshot? snapshot)
    {
        CpuFrequencySnapshot? latest = Volatile.Read(ref _latest);
        if (latest is not null && CpuFrequencyFreshness.IsFresh(latest.SampledAtTimestamp, nowTimestamp, maxAgeMs))
        {
            snapshot = latest;
            return true;
        }

        snapshot = null;
        return false;
    }
}
