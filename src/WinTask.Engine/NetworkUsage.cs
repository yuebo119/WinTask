using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Active network adapter capacity and aggregate utilization. Used by the process table header
/// summary and per-process percent mode so both share the same link-capacity denominator.
/// Physical adapters win over virtual/VPN adapters to avoid double counting and inflated capacity.
/// </summary>
public readonly record struct NetworkUtilizationSummary(
    double CapacityMbps,
    double? TotalMbps,
    double? UtilizationPercent);

public static class NetworkUtilization
{
    public static NetworkUtilizationSummary FromAdapters(IReadOnlyList<NetworkAdapterMetrics>? adapters)
    {
        if (adapters is null || adapters.Count == 0)
        {
            return new NetworkUtilizationSummary(0d, null, null);
        }

        bool hasPhysical = false;
        for (int i = 0; i < adapters.Count; i++)
        {
            if (IsCandidate(adapters[i]) && !adapters[i].IsVirtual)
            {
                hasPhysical = true;
                break;
            }
        }

        double capacityMbps = 0d;
        double totalMbps = 0d;
        int selected = 0;
        int measured = 0;
        for (int i = 0; i < adapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = adapters[i];
            if (!IsCandidate(adapter) || (hasPhysical && adapter.IsVirtual))
            {
                continue;
            }

            capacityMbps += adapter.LinkSpeedBitsPerSecond / 1_000_000d;
            selected++;
            bool sendValid = adapter.SendMbps.HasValue && double.IsFinite(adapter.SendMbps.Value);
            bool receiveValid = adapter.ReceiveMbps.HasValue && double.IsFinite(adapter.ReceiveMbps.Value);
            if (sendValid && receiveValid)
            {
                totalMbps += adapter.SendMbps.Value + adapter.ReceiveMbps.Value;
                measured++;
            }
        }

        bool allMeasured = selected > 0 && measured == selected;
        double? aggregate = allMeasured ? totalMbps : null;
        double? percent = allMeasured && capacityMbps > 0d
            ? Math.Clamp(totalMbps / capacityMbps * 100d, 0d, 100d)
            : null;
        return new NetworkUtilizationSummary(capacityMbps, aggregate, percent);
    }

    private static bool IsCandidate(NetworkAdapterMetrics adapter) =>
        adapter.IsUp && adapter.LinkSpeedBitsPerSecond > 0;
}
