using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Estimates startup item contribution in the first 120 seconds after login using local history
/// (0.3-043). Without a login anchor or process samples every item stays N/A (Unknown).
/// </summary>
public sealed class StartupImpactService : IStartupImpactService
{
    private const long WindowMs = DiagnosisThresholds.StartupImpactWindowMs;
    private readonly IStartupStore? _startup;
    private readonly IHistoryService? _history;
    private readonly TimeProvider _timeProvider;

    public StartupImpactService(IStartupStore? startup, IHistoryService? history, TimeProvider? timeProvider = null)
    {
        _startup = startup;
        _history = history;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<Result<IReadOnlyList<StartupImpact>>> AnalyzeAsync(CancellationToken cancellationToken = default)
    {
        if (_startup is null)
        {
            return Result<IReadOnlyList<StartupImpact>>.Failure(WinTaskErrorCodes.NotAvailable, "当前环境不支持启动项枚举", "startup-impact");
        }

        if (_history is null)
        {
            return Result<IReadOnlyList<StartupImpact>>.Failure(WinTaskErrorCodes.HistoryUnavailable, "本地历史未启用，无法评估启动影响", "startup-impact");
        }

        Result<IReadOnlyList<StartupItem>> itemsResult = await _startup.QueryAsync(cancellationToken).ConfigureAwait(false);
        if (!itemsResult.IsSuccess)
        {
            return Result<IReadOnlyList<StartupImpact>>.Failure(itemsResult.Error!);
        }

        List<StartupItem> items = [.. itemsResult.Value];
        if (items.Count == 0)
        {
            return Result<IReadOnlyList<StartupImpact>>.Success(Array.Empty<StartupImpact>());
        }

        long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        long searchFrom = now - (24 * 60 * 60 * 1000L);
        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycle = await _history.QueryLifecycleAsync(
            new HistoryLifecycleQuery(searchFrom, now + 1000, 2000),
            cancellationToken).ConfigureAwait(false);
        if (!lifecycle.IsSuccess || lifecycle.Value.Count == 0)
        {
            return Result<IReadOnlyList<StartupImpact>>.Success(UnknownFor(items));
        }

        long? loginAnchor = FindLoginAnchor(lifecycle.Value, now);
        if (loginAnchor is null)
        {
            return Result<IReadOnlyList<StartupImpact>>.Success(UnknownFor(items));
        }

        long windowStart = loginAnchor.Value;
        long windowEnd = Math.Min(windowStart + WindowMs, now + 1000);
        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await _history.QueryProcessesAsync(
            new HistoryProcessQuery(windowStart, windowEnd, 200),
            cancellationToken).ConfigureAwait(false);
        if (!processes.IsSuccess)
        {
            return Result<IReadOnlyList<StartupImpact>>.Success(UnknownFor(items));
        }

        var byName = new Dictionary<string, HistoryProcessAggregate>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < processes.Value.Count; i++)
        {
            HistoryProcessAggregate aggregate = processes.Value[i];
            if (!string.IsNullOrEmpty(aggregate.Name))
            {
                byName[aggregate.Name] = aggregate;
            }
        }

        var result = new List<StartupImpact>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            StartupItem item = items[i];
            string? executable = ExtractExecutableName(item.TargetPath, item.Command, item.Name);
            if (executable is null || !byName.TryGetValue(executable, out HistoryProcessAggregate? aggregate))
            {
                result.Add(new StartupImpact(item.Id, StartupImpactLevel.Unknown, Evidence: "登录后 0–120 秒无该启动项的进程样本，显示 N/A"));
                continue;
            }

            result.Add(Classify(item.Id, aggregate));
        }

        return Result<IReadOnlyList<StartupImpact>>.Success(result);
    }

    private static long? FindLoginAnchor(IReadOnlyList<HistoryProcessLifecycle> lifecycle, long now)
    {
        // Explorer's initial session start is the logon anchor; later explorer restarts must not
        // shift the 0–120 s startup window. Fall back to the earliest non-system process.
        long? explorerEarliest = null;
        long? earliestNonSystem = null;
        for (int i = 0; i < lifecycle.Count; i++)
        {
            HistoryProcessLifecycle record = lifecycle[i];
            if (record.StartUnixMs < now - (24 * 60 * 60 * 1000L) || record.StartUnixMs > now + 60_000)
            {
                continue;
            }

            if (string.Equals(record.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase))
            {
                if (explorerEarliest is null || record.StartUnixMs < explorerEarliest.Value)
                {
                    explorerEarliest = record.StartUnixMs;
                }
            }
            else if (!IsSystemProcess(record.Name) && (earliestNonSystem is null || record.StartUnixMs < earliestNonSystem.Value))
            {
                earliestNonSystem = record.StartUnixMs;
            }
        }

        return explorerEarliest ?? earliestNonSystem;
    }

    private static bool IsSystemProcess(string name) =>
        name.Equals("System", StringComparison.OrdinalIgnoreCase)
        || name.Equals("smss.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("wininit.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("services.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("lsass.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("winlogon.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase);

    private static StartupImpact Classify(string itemId, HistoryProcessAggregate aggregate)
    {
        if (aggregate.AverageCpuPercent is not { } avgCpu
            || aggregate.PeakCpuPercent is not { } peakCpu
            || aggregate.PeakMemoryBytes is not { } memPeak
            || aggregate.AverageDiskBytesPerSecond is null)
        {
            return new StartupImpact(
                itemId,
                StartupImpactLevel.Unknown,
                aggregate.AverageCpuPercent,
                aggregate.PeakCpuPercent,
                null,
                aggregate.PeakMemoryBytes,
                aggregate.SampleCount,
                aggregate.FirstUnixMs,
                "启动项缺少 CPU/内存/磁盘样本，显示 N/A");
        }

        StartupImpactLevel level;
        if (avgCpu >= 20 || peakCpu >= 50 || memPeak >= 500L * 1024 * 1024)
        {
            level = StartupImpactLevel.High;
        }
        else if (avgCpu >= 5 || peakCpu >= 20 || memPeak >= 150L * 1024 * 1024)
        {
            level = StartupImpactLevel.Medium;
        }
        else
        {
            level = StartupImpactLevel.Low;
        }

        string evidence = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"登录后 0–120 秒：平均 CPU {avgCpu:0.0}%，峰值 {peakCpu:0.0}%，内存峰值 {MetricFormatter.FormatBytes(memPeak)}，{aggregate.SampleCount} 个样本");
        return new StartupImpact(itemId, level, aggregate.AverageCpuPercent, aggregate.PeakCpuPercent, null, aggregate.PeakMemoryBytes, aggregate.SampleCount, aggregate.FirstUnixMs, evidence);
    }

    private static string? ExtractExecutableName(string? targetPath, string? command, string name)
    {
        string? candidate = targetPath;
        if (string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(command))
        {
            string trimmed = command.Trim();
            if (trimmed.StartsWith('"'))
            {
                int end = trimmed.IndexOf('"', 1);
                if (end > 1)
                {
                    candidate = trimmed[1..end];
                }
            }
            else
            {
                int space = trimmed.IndexOf(' ');
                candidate = space > 0 ? trimmed[..space] : trimmed;
            }
        }

        if (!string.IsNullOrWhiteSpace(candidate))
        {
            string fileName = Path.GetFileName(candidate.Trim().Replace('/', '\\'));
            if (!string.IsNullOrEmpty(fileName))
            {
                return fileName;
            }
        }

        return string.IsNullOrWhiteSpace(name) ? null : name + ".exe";
    }

    private static List<StartupImpact> UnknownFor(List<StartupItem> items)
    {
        var result = new List<StartupImpact>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            result.Add(new StartupImpact(items[i].Id, StartupImpactLevel.Unknown, Evidence: "暂无登录时间线数据，显示 N/A"));
        }

        return result;
    }
}
