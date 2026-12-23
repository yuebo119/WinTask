using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WinTask.Engine;

/// <summary>Column spec for DOM-rendered management tables (Services / Startup / Connections).</summary>
public sealed record TableColumnSpec(
    string Key,
    string Title,
    double DefaultWidth,
    double MinWidth,
    double MaxWidth,
    bool Elastic = false);

public sealed record TableColumnLayoutResult(
    IReadOnlyDictionary<string, double> Widths,
    string Tracks,
    double TotalWidth);

/// <summary>
/// Fit-to-width column layout shared by the management lists: the elastic column (usually the
/// first) absorbs remaining width, fixed columns shrink proportionally down to their minimums
/// when the viewport is tight, and dragging the elastic column redistributes space among the rest.
/// No horizontal scrollbar is needed because the total width always matches the viewport.
/// </summary>
public static class TableColumnLayout
{
    public static double Clamp(TableColumnSpec spec, double width) =>
        Math.Clamp(width, spec.MinWidth, spec.MaxWidth);

    public static TableColumnLayoutResult Compute(
        IReadOnlyList<TableColumnSpec> specs,
        IReadOnlyDictionary<string, double>? preferred,
        double viewportWidth,
        string? dragKey = null,
        double dragWidth = 0)
    {
        int count = specs.Count;
        var pref = new double[count];
        var min = new double[count];
        var max = new double[count];
        var eff = new double[count];
        int elasticIndex = -1;
        double fixedPrefSum = 0;
        double fixedMinSum = 0;
        double fixedMaxSum = 0;
        for (int i = 0; i < count; i++)
        {
            TableColumnSpec spec = specs[i];
            min[i] = spec.MinWidth;
            max[i] = spec.MaxWidth;
            if (spec.Elastic)
            {
                elasticIndex = i;
                continue;
            }

            double width = preferred is not null && preferred.TryGetValue(spec.Key, out double custom)
                ? Clamp(spec, custom)
                : Math.Clamp(spec.DefaultWidth, spec.MinWidth, spec.MaxWidth);
            pref[i] = width;
            fixedPrefSum += width;
            fixedMinSum += spec.MinWidth;
            fixedMaxSum += spec.MaxWidth;
        }

        double viewport = Math.Max(1d, viewportWidth);
        if (elasticIndex >= 0)
        {
            if (string.Equals(dragKey, specs[elasticIndex].Key, StringComparison.Ordinal) && dragWidth > 0)
            {
                double minElastic = Math.Max(min[elasticIndex], Math.Max(0d, viewport - fixedMaxSum));
                double maxElastic = Math.Max(minElastic, viewport - fixedMinSum);
                double requestedElastic = Math.Clamp(dragWidth, minElastic, maxElastic);
                double remaining = Math.Max(0d, viewport - requestedElastic);
                DistributeFixed(remaining, pref, min, max, eff, elasticIndex, fixedPrefSum, fixedMinSum, fixedMaxSum);
            }
            else
            {
                double[] requested = new double[count];
                Array.Copy(pref, requested, count);
                int dragIndex = -1;
                if (dragKey is not null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (i != elasticIndex && string.Equals(specs[i].Key, dragKey, StringComparison.Ordinal))
                        {
                            requested[i] = Clamp(specs[i], dragWidth);
                            dragIndex = i;
                            break;
                        }
                    }
                }

                double available = Math.Max(0d, viewport - min[elasticIndex]);
                if (dragIndex >= 0)
                {
                    ApplyFixedDrag(dragIndex, requested[dragIndex], available, pref, min, max, eff, elasticIndex, fixedMinSum, fixedPrefSum);
                }
                else if (fixedPrefSum <= available)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (i != elasticIndex)
                        {
                            eff[i] = pref[i];
                        }
                    }
                }
                else if (available >= fixedMinSum && fixedPrefSum > fixedMinSum)
                {
                    double factor = (available - fixedMinSum) / (fixedPrefSum - fixedMinSum);
                    for (int i = 0; i < count; i++)
                    {
                        if (i != elasticIndex)
                        {
                            eff[i] = min[i] + ((pref[i] - min[i]) * factor);
                        }
                    }
                }
                else if (fixedMinSum > 0)
                {
                    double factor = available / fixedMinSum;
                    for (int i = 0; i < count; i++)
                    {
                        if (i != elasticIndex)
                        {
                            eff[i] = min[i] * factor;
                        }
                    }
                }
            }

            double fixedSum = 0;
            for (int i = 0; i < count; i++)
            {
                if (i != elasticIndex)
                {
                    fixedSum += eff[i];
                }
            }

            double elasticWidth = Math.Max(min[elasticIndex], viewport - fixedSum);
            eff[elasticIndex] = Math.Min(viewport, elasticWidth);
        }
        else
        {
            double[] requested = new double[count];
            Array.Copy(pref, requested, count);
            int dragIndex = -1;
            if (dragKey is not null)
            {
                for (int i = 0; i < count; i++)
                {
                    if (string.Equals(specs[i].Key, dragKey, StringComparison.Ordinal))
                    {
                        requested[i] = Clamp(specs[i], dragWidth);
                        dragIndex = i;
                        break;
                    }
                }
            }

            if (dragIndex >= 0)
            {
                ApplyFixedDrag(dragIndex, requested[dragIndex], viewport, pref, min, max, eff, -1, fixedMinSum, fixedPrefSum);
            }
            else if (fixedPrefSum <= viewport)
            {
                Array.Copy(pref, eff, count);
            }
            else if (viewport >= fixedMinSum && fixedPrefSum > fixedMinSum)
            {
                double factor = (viewport - fixedMinSum) / (fixedPrefSum - fixedMinSum);
                for (int i = 0; i < count; i++)
                {
                    eff[i] = min[i] + ((pref[i] - min[i]) * factor);
                }
            }
            else if (fixedMinSum > 0)
            {
                double factor = viewport / fixedMinSum;
                for (int i = 0; i < count; i++)
                {
                    eff[i] = min[i] * factor;
                }
            }
        }

        var widths = new Dictionary<string, double>(count, StringComparer.Ordinal);
        var tracks = new StringBuilder(count * 12);
        double total = 0;
        for (int i = 0; i < count; i++)
        {
            double width = eff[i] < 0 || double.IsNaN(eff[i]) ? 0 : eff[i];
            widths[specs[i].Key] = width;
            if (i > 0)
            {
                tracks.Append(' ');
            }

            tracks.Append(width.ToString("0.##", CultureInfo.InvariantCulture)).Append("px");
            total += width;
        }

        return new TableColumnLayoutResult(widths, tracks.ToString(), total);
    }

    private static void ApplyFixedDrag(
        int dragIndex,
        double target,
        double available,
        double[] pref,
        double[] min,
        double[] max,
        double[] eff,
        int excludedIndex,
        double fixedMinSum,
        double fixedPrefSum)
    {
        double otherMinSum = fixedMinSum - min[dragIndex];
        double otherPrefSum = fixedPrefSum - pref[dragIndex];
        if (available < fixedMinSum)
        {
            double tightFactor = fixedMinSum > 0 ? available / fixedMinSum : 0d;
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != excludedIndex)
                {
                    eff[i] = min[i] * tightFactor;
                }
            }

            return;
        }

        double maxTarget = Math.Max(min[dragIndex], Math.Min(max[dragIndex], available - otherMinSum));
        target = Math.Clamp(target, min[dragIndex], maxTarget);
        eff[dragIndex] = target;
        double budget = Math.Max(0d, available - target);
        double factor = 1d;
        if (budget <= otherMinSum || otherPrefSum <= otherMinSum)
        {
            factor = 0d;
        }
        else if (budget < otherPrefSum)
        {
            factor = (budget - otherMinSum) / (otherPrefSum - otherMinSum);
        }

        for (int i = 0; i < eff.Length; i++)
        {
            if (i != excludedIndex && i != dragIndex)
            {
                eff[i] = min[i] + ((pref[i] - min[i]) * factor);
            }
        }
    }

    private static void DistributeFixed(
        double budget,
        double[] pref,
        double[] min,
        double[] max,
        double[] eff,
        int elasticIndex,
        double prefSum,
        double minSum,
        double maxSum)
    {
        if (budget <= minSum)
        {
            double factor = minSum > 0 ? budget / minSum : 0;
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != elasticIndex)
                {
                    eff[i] = min[i] * factor;
                }
            }

            return;
        }

        if (budget <= prefSum && prefSum > minSum)
        {
            double factor = (budget - minSum) / (prefSum - minSum);
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != elasticIndex)
                {
                    eff[i] = min[i] + ((pref[i] - min[i]) * factor);
                }
            }

            return;
        }

        if (budget <= prefSum)
        {
            for (int i = 0; i < eff.Length; i++)
            {
                if (i != elasticIndex)
                {
                    eff[i] = pref[i];
                }
            }

            return;
        }

        double grow = maxSum > prefSum ? Math.Min(1d, (budget - prefSum) / (maxSum - prefSum)) : 1d;
        for (int i = 0; i < eff.Length; i++)
        {
            if (i != elasticIndex)
            {
                eff[i] = pref[i] + ((max[i] - pref[i]) * grow);
            }
        }
    }
}
