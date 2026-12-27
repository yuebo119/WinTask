using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Persistent basic rules (0.3-041): CRUD/import/export, apply to current processes or on startup,
/// with success/denied/failed counts and rollback to the previous priority/efficiency state.
/// </summary>
public sealed class RuleService : IRuleService
{
    private readonly IRuleStore _store;
    private readonly IProcessActionService _actions;
    private readonly SnapshotStore _snapshots;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private readonly List<ProcessRule> _rules = [];
    private RuleRunSummary _lastRun = RuleRunSummary.Empty(0);
    private List<PreviousRuleState> _previousStates = [];

    private sealed record PreviousRuleState(
        ProcessKey Key,
        RuleActionKind ActionKind,
        ProcessPriorityLevel? Priority,
        bool? Efficiency);

    public RuleService(IRuleStore store, IProcessActionService actions, SnapshotStore snapshots, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(snapshots);
        _store = store;
        _actions = actions;
        _snapshots = snapshots;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<ProcessRule> Rules
    {
        get
        {
            lock (_gate)
            {
                return _rules.ToArray();
            }
        }
    }

    public RuleRunSummary LastRun
    {
        get
        {
            lock (_gate)
            {
                return _lastRun;
            }
        }
    }

    public async ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default)
    {
        Result<IReadOnlyList<ProcessRule>> result = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return result;
        }

        lock (_gate)
        {
            _rules.Clear();
            for (int i = 0; i < result.Value.Count && _rules.Count < 100; i++)
            {
                ProcessRule? rule = Normalize(result.Value[i]);
                if (rule is not null)
                {
                    _rules.Add(rule);
                }
            }
        }

        return result;
    }

    public async ValueTask<Result<ProcessRule>> UpsertAsync(ProcessRule rule, CancellationToken cancellationToken = default)
    {
        ProcessRule? normalized = Normalize(rule);
        if (normalized is null)
        {
            return Result<ProcessRule>.Failure(WinTaskErrorCodes.InvalidArgument, "规则名称或匹配模式无效", "rules-upsert");
        }

        if (string.IsNullOrWhiteSpace(normalized.Id))
        {
            normalized = normalized with { Id = Guid.NewGuid().ToString("N"), CreatedUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() };
        }

        lock (_gate)
        {
            int existing = _rules.FindIndex(r => string.Equals(r.Id, normalized.Id, StringComparison.Ordinal));
            if (existing >= 0)
            {
                _rules[existing] = normalized;
            }
            else
            {
                if (_rules.Count >= 100)
                {
                    return Result<ProcessRule>.Failure(WinTaskErrorCodes.InvalidState, "规则数量已达上限（100）", "rules-upsert");
                }

                _rules.Add(normalized);
            }
        }

        Result<bool> saved = await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);
        return saved.IsSuccess ? Result<ProcessRule>.Success(normalized) : Result<ProcessRule>.Failure(saved.Error!);
    }

    public async ValueTask<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        bool removed;
        lock (_gate)
        {
            removed = _rules.RemoveAll(r => string.Equals(r.Id, id, StringComparison.Ordinal)) > 0;
        }

        if (removed)
        {
            await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);
        }

        return removed;
    }

    public async ValueTask<Result<bool>> SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default)
    {
        bool found = false;
        lock (_gate)
        {
            int index = _rules.FindIndex(r => string.Equals(r.Id, id, StringComparison.Ordinal));
            if (index >= 0)
            {
                _rules[index] = _rules[index] with { Enabled = enabled };
                found = true;
            }
        }

        if (!found)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "找不到规则", "rules-toggle");
        }

        Result<bool> saved = await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);
        return saved.IsSuccess ? Result<bool>.Success(true) : saved;
    }

    public async ValueTask<Result<bool>> SaveAsync(CancellationToken cancellationToken = default) =>
        await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);

    public ValueTask<Result<string>> ExportAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string json = JsonSerializer.Serialize(new List<ProcessRule>(Rules), DomainJsonContext.Default.ListProcessRule);
            return ValueTask.FromResult(Result<string>.Success(json));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            return ValueTask.FromResult(Result<string>.Failure(WinTaskErrorCodes.SourceFailed, "规则导出失败", "rules-export"));
        }
    }

    public async ValueTask<Result<IReadOnlyList<ProcessRule>>> ImportAsync(string json, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.InvalidArgument, "规则内容为空", "rules-import");
        }

        try
        {
            List<ProcessRule>? parsed = JsonSerializer.Deserialize(json, DomainJsonContext.Default.ListProcessRule);
            if (parsed is null)
            {
                return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.InvalidArgument, "规则文件无法解析", "rules-import");
            }

            var imported = new List<ProcessRule>();
            for (int i = 0; i < parsed.Count && imported.Count < 100; i++)
            {
                ProcessRule? rule = Normalize(parsed[i]);
                if (rule is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(rule.Id))
                {
                    rule = rule with { Id = Guid.NewGuid().ToString("N") };
                }

                imported.Add(rule);
            }

            lock (_gate)
            {
                foreach (ProcessRule rule in imported)
                {
                    int existing = _rules.FindIndex(r => string.Equals(r.Id, rule.Id, StringComparison.Ordinal));
                    if (existing >= 0)
                    {
                        _rules[existing] = rule;
                    }
                    else if (_rules.Count < 100)
                    {
                        _rules.Add(rule);
                    }
                }
            }

            Result<bool> saved = await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);
            return saved.IsSuccess ? Result<IReadOnlyList<ProcessRule>>.Success(imported) : Result<IReadOnlyList<ProcessRule>>.Failure(saved.Error!);
        }
        catch (JsonException)
        {
            return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.InvalidArgument, "规则 JSON 格式无效", "rules-import");
        }
    }

    public ValueTask<RuleRunSummary> ApplyToCurrentAsync(CancellationToken cancellationToken = default) =>
        ApplyCoreAsync(cancellationToken);

    public ValueTask<RuleRunSummary> ApplyAtStartupAsync(CancellationToken cancellationToken = default) =>
        ApplyCoreAsync(cancellationToken);

    private async ValueTask<RuleRunSummary> ApplyCoreAsync(CancellationToken cancellationToken)
    {
        long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        IReadOnlyList<ProcessRule> rules = Rules;
        using SnapshotLease? lease = _snapshots.AcquireLatest();
        if (lease is null || rules.Count == 0)
        {
            var empty = RuleRunSummary.Empty(now);
            lock (_gate)
            {
                _lastRun = empty;
            }

            return empty;
        }

        ProcessSnapshot snapshot = lease.Snapshot;
        ProcessColumns columns = snapshot.Columns;
        IProcessPriorityReader? priorityReader = _actions as IProcessPriorityReader;
        var results = new List<RuleApplyResult>();
        var previous = new List<PreviousRuleState>();
        int matched = 0;
        int succeeded = 0;
        int accessDenied = 0;
        int failed = 0;
        for (int r = 0; r < rules.Count; r++)
        {
            ProcessRule rule = rules[r];
            if (!rule.Enabled)
            {
                continue;
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ProcessRowView row = columns.Row(i);
                if (!Matches(rule, row.Name, row.Path))
                {
                    continue;
                }

                matched++;
                bool beforeEfficiency = row.IsEfficiencyMode;
                string action;
                CommandOutcome outcome;
                if (rule.ActionKind == RuleActionKind.Priority)
                {
                    action = "优先级 " + rule.Priority;
                    if (!ProcessPriority.TryToNativeClass(rule.Priority, out _))
                    {
                        failed++;
                        results.Add(new RuleApplyResult(
                            rule.Id,
                            row.Key,
                            row.Name,
                            action,
                            false,
                            false,
                            "规则优先级无效",
                            row.Priority + "/" + (beforeEfficiency ? "效率" : "普通")));
                        continue;
                    }

                    // Capture the real current Win32 priority class before changing anything; the
                    // snapshot column is only a fallback for adapters without a priority reader.
                    ProcessPriorityLevel beforePriority = row.Priority;
                    if (priorityReader is not null)
                    {
                        Result<ProcessPriorityLevel> current = await priorityReader.GetPriorityAsync(row.Key, row.Name, cancellationToken).ConfigureAwait(false);
                        if (!current.IsSuccess)
                        {
                            string errorCode = current.Error?.Code ?? WinTaskErrorCodes.SourceFailed;
                            bool denied = errorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied;
                            if (denied)
                            {
                                accessDenied++;
                            }
                            else
                            {
                                failed++;
                            }

                            results.Add(new RuleApplyResult(
                                rule.Id,
                                row.Key,
                                row.Name,
                                action,
                                false,
                                denied,
                                current.Error?.Message ?? "无法读取当前优先级",
                                beforePriority + "/" + (beforeEfficiency ? "效率" : "普通")));
                            continue;
                        }

                        beforePriority = current.Value;
                    }

                    if (beforePriority == rule.Priority)
                    {
                        succeeded++;
                        results.Add(new RuleApplyResult(
                            rule.Id,
                            row.Key,
                            row.Name,
                            action,
                            true,
                            false,
                            "已处于目标优先级",
                            beforePriority + "/" + (beforeEfficiency ? "效率" : "普通")));
                        continue;
                    }

                    ProcessCommand priorityCommand = new()
                    {
                        Kind = ProcessCommandKind.SetPriority,
                        Target = row.Key,
                        Priority = rule.Priority,
                        TargetName = row.Name,
                        TargetIsProtected = row.IsProtected,
                    };
                    outcome = await ExecuteRuleActionAsync(priorityCommand, cancellationToken).ConfigureAwait(false);
                    if (outcome.Success)
                    {
                        succeeded++;
                        if (beforePriority != ProcessPriorityLevel.Unknown)
                        {
                            previous.Add(new PreviousRuleState(row.Key, RuleActionKind.Priority, beforePriority, null));
                        }
                    }
                    else
                    {
                        CountFailure(outcome, ref accessDenied, ref failed);
                    }

                    results.Add(new RuleApplyResult(
                        rule.Id,
                        row.Key,
                        row.Name,
                        action,
                        outcome.Success,
                        outcome.ErrorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied,
                        outcome.Message,
                        beforePriority + "/" + (beforeEfficiency ? "效率" : "普通")));
                }
                else
                {
                    action = rule.EfficiencyEnabled ? "效率模式开启" : "效率模式关闭";
                    if (beforeEfficiency == rule.EfficiencyEnabled)
                    {
                        succeeded++;
                        results.Add(new RuleApplyResult(
                            rule.Id,
                            row.Key,
                            row.Name,
                            action,
                            true,
                            false,
                            "已处于目标效率模式",
                            row.Priority + "/" + (beforeEfficiency ? "效率" : "普通")));
                        continue;
                    }

                    ProcessCommand efficiencyCommand = new()
                    {
                        Kind = ProcessCommandKind.SetEfficiencyMode,
                        Target = row.Key,
                        EnableEfficiencyMode = rule.EfficiencyEnabled,
                        TargetName = row.Name,
                        TargetIsProtected = row.IsProtected,
                    };
                    outcome = await ExecuteRuleActionAsync(efficiencyCommand, cancellationToken).ConfigureAwait(false);
                    if (outcome.Success)
                    {
                        succeeded++;
                        previous.Add(new PreviousRuleState(row.Key, RuleActionKind.EfficiencyMode, null, beforeEfficiency));
                    }
                    else
                    {
                        CountFailure(outcome, ref accessDenied, ref failed);
                    }

                    results.Add(new RuleApplyResult(
                        rule.Id,
                        row.Key,
                        row.Name,
                        action,
                        outcome.Success,
                        outcome.ErrorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied,
                        outcome.Message,
                        row.Priority + "/" + (beforeEfficiency ? "效率" : "普通")));
                }
            }
        }

        var summary = new RuleRunSummary(now, matched, succeeded, accessDenied, failed, results);
        lock (_gate)
        {
            _lastRun = summary;
            _previousStates = previous;
        }

        return summary;
    }

    private async ValueTask<CommandOutcome> ExecuteRuleActionAsync(ProcessCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await _actions.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "rules-apply");
        }
    }

    private static void CountFailure(CommandOutcome outcome, ref int accessDenied, ref int failed)
    {
        if (outcome.ErrorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied)
        {
            accessDenied++;
        }
        else
        {
            failed++;
        }
    }

    public async ValueTask<Result<int>> RollbackLastAsync(CancellationToken cancellationToken = default)
    {
        List<PreviousRuleState> previous;
        lock (_gate)
        {
            previous = new List<PreviousRuleState>(_previousStates);
        }

        int restored = 0;
        for (int i = 0; i < previous.Count; i++)
        {
            PreviousRuleState entry = previous[i];
            CommandOutcome outcome;
            if (entry.ActionKind == RuleActionKind.Priority && entry.Priority is { } priority && priority != ProcessPriorityLevel.Unknown)
            {
                outcome = await ExecuteRuleActionAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = entry.Key, Priority = priority },
                    cancellationToken).ConfigureAwait(false);
            }
            else if (entry.ActionKind == RuleActionKind.EfficiencyMode && entry.Efficiency is { } efficiency)
            {
                outcome = await ExecuteRuleActionAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.SetEfficiencyMode, Target = entry.Key, EnableEfficiencyMode = efficiency },
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                continue;
            }

            if (outcome.Success)
            {
                restored++;
            }
        }

        lock (_gate)
        {
            _previousStates = [];
        }

        return Result<int>.Success(restored);
    }

    private static ProcessRule? Normalize(ProcessRule? rule)
    {
        if (rule is null)
        {
            return null;
        }

        string pattern = rule.Pattern?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(pattern) || pattern.Length > 512)
        {
            return null;
        }

        string name = string.IsNullOrWhiteSpace(rule.DisplayName) ? pattern : rule.DisplayName.Trim();
        return rule with
        {
            Id = rule.Id?.Trim() ?? string.Empty,
            DisplayName = name.Length > 128 ? name[..128] : name,
            Pattern = pattern,
            Priority = Enum.IsDefined(rule.Priority) && rule.Priority != ProcessPriorityLevel.Unknown ? rule.Priority : ProcessPriorityLevel.Normal,
            CreatedUnixMs = rule.CreatedUnixMs > 0 ? rule.CreatedUnixMs : 0,
        };
    }

    public static bool Matches(ProcessRule rule, string name, string? path)
    {
        if (rule.MatchKind == RuleMatchKind.Name)
        {
            return WildcardMatch(pattern: rule.Pattern, candidate: name);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return WildcardMatch(rule.Pattern, path);
    }

    private static bool WildcardMatch(string pattern, string candidate)
    {
        if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        if (pattern.IndexOfAny(['*', '?']) < 0)
        {
            return string.Equals(pattern, candidate, StringComparison.OrdinalIgnoreCase);
        }

        // Simple iterative glob matching (O(n*m)), no regex backtracking risk.
        int p = 0;
        int c = 0;
        int star = -1;
        int match = 0;
        while (c < candidate.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(candidate[c])))
            {
                p++;
                c++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                match = c;
            }
            else if (star >= 0)
            {
                p = star + 1;
                c = ++match;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
