using System;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Deterministic synthetic rows used by Phase 0 UI/performance verification.</summary>
public static class ProcessRowFactory
{
    private static readonly string[] s_apps =
    [
        "Blender",
        "Microsoft Edge",
        "ZCode",
        "Visual Studio Code",
        "Docker Desktop",
        "Steam",
        "Figma",
        "Windows Terminal",
        "OneDrive",
        "Spotify",
    ];

    private static readonly string[] s_groups =
    [
        "Blender",
        "Microsoft Edge",
        "ZCode",
        "Visual Studio Code",
        "Docker Desktop",
        "Steam",
        "Figma",
        "Windows Terminal",
        "Background",
        "Windows",
    ];

    public static ProcessRow[] CreateSynthetic(int count, int seed = 20261220) =>
        Materialize(CreateSyntheticColumns(count, seed), count);

    /// <summary>Builds deterministic synthetic data directly in columnar storage (no per-row objects).</summary>
    public static ProcessColumns CreateSyntheticColumns(int count, int seed = 20261220)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var random = new Random(seed);
        var columns = new ProcessColumns(count);
        columns.EnsureCapacity(count);
        for (int i = 0; i < count; i++)
        {
            string app = s_apps[i % s_apps.Length];
            string group = s_groups[i % s_groups.Length];
            string status = i % 31 == 0 ? "无响应" : i % 11 == 0 ? "效率模式" : "运行中";
            bool missing = i % 23 == 0;
            double? cpu = missing ? null : Math.Round(random.NextDouble() * 64, 1);
            double? memory = i % 37 == 0 ? null : Math.Round(12 + random.NextDouble() * 900, 1) * 1024 * 1024;
            double? disk = i % 41 == 0 ? null : Math.Round(random.NextDouble() * 40, 2) * 1024 * 1024;
            double? network = i % 43 == 0 ? null : Math.Round(random.NextDouble() * 24, 2);
            double? gpu = i % 29 == 0 ? null : Math.Round(random.NextDouble() * 80, 1);
            ProcessPowerLevel? power = cpu is null
                ? null
                : (ProcessPowerLevel)Math.Min(4, (int)(cpu.Value / 13));

            columns.Keys[i] = new ProcessKey((uint)(1000 + i), 133_000_000_000_000_000L + i * 10_000L);
            columns.Names[i] = $"{app} #{i + 1:D4}";
            columns.Statuses[i] = status;
            columns.CpuPercents[i] = cpu;
            columns.MemoryBytes[i] = memory;
            columns.DiskBytesPerSecond[i] = disk;
            columns.NetworkMbps[i] = network;
            columns.GpuPercents[i] = gpu;
            columns.Powers[i] = power;
            bool isWindowsGroup = string.Equals(group, "Windows", StringComparison.Ordinal);
            bool isBackgroundGroup = string.Equals(group, "Background", StringComparison.Ordinal);
            bool hasWindow = !isWindowsGroup && !isBackgroundGroup;
            columns.Paths[i] = isWindowsGroup
                ? $@"C:\Windows\System32\{app.Replace(" ", string.Empty, StringComparison.Ordinal)}.exe"
                : $@"C:\Program Files\{app}\{app.Replace(" ", string.Empty, StringComparison.Ordinal)}.exe";
            columns.GroupNames[i] = group;
            ProcessFlags flags = hasWindow ? ProcessFlags.HasVisibleWindow : ProcessFlags.None;
            if (status == "效率模式")
            {
                flags |= ProcessFlags.EfficiencyMode;
            }
            else if (status == "无响应")
            {
                flags |= ProcessFlags.Hung;
            }

            columns.Flags[i] = flags;
        }

        columns.Count = count;
        return columns;
    }

    private static ProcessRow[] Materialize(ProcessColumns columns, int count)
    {
        var rows = new ProcessRow[count];
        for (int i = 0; i < count; i++)
        {
            rows[i] = columns.Row(i).ToRow();
        }

        return rows;
    }
}
