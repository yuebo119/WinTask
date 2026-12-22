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
    private List<(ProcessKey Key, ProcessPriorityLevel Priority, bool Efficiency)> _previousStates = [];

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
        var results = new List<RuleApplyResult>();
        var previous = new List<(ProcessKey, ProcessPriorityLevel, bool)>();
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
                ProcessPriorityLevel beforePriority = row.Priority;
                bool beforeEfficiency = row.IsEfficiencyMode;
                ProcessCommand command = rule.ActionKind == RuleActionKind.Priority
                    ? new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = row.Key, Priority = rule.Priority, TargetIsProtected = row.IsProtected }
                    : new ProcessCommand { Kind = ProcessCommandKind.SetEfficiencyMode, Target = row.Key, EnableEfficiencyMode = rule.EfficiencyEnabled, TargetIsProtected = row.IsProtected };
                CommandOutcome outcome;
                try
                {
                    outcome = await _actions.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    outcome = CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "rules-apply");
                }

                string action = rule.ActionKind == RuleActionKind.Priority ? "优先级 " + rule.Priority : (rule.EfficiencyEnabled ? "效率模式开启" : "效率模式关闭");
                if (outcome.Success)
                {
                    succeeded++;
                    previous.Add((row.Key, beforePriority, beforeEfficiency));
                }
                else if (outcome.ErrorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied)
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
                    outcome.Success,
                    outcome.ErrorCode is WinTaskErrorCodes.NeedsElevation or WinTaskErrorCodes.AccessDenied,
                    outcome.Message,
                    beforePriority + "/" + (beforeEfficiency ? "效率" : "普通")));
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

    public async ValueTask<Result<int>> RollbackLastAsync(CancellationToken cancellationToken = default)
    {
        List<(ProcessKey Key, ProcessPriorityLevel Priority, bool Efficiency)> previous;
        lock (_gate)
        {
            previous = new List<(ProcessKey, ProcessPriorityLevel, bool)>(_previousStates);
        }

        int restored = 0;
        for (int i = 0; i < previous.Count; i++)
        {
            var entry = previous[i];
            ProcessCommand priorityCommand = new() { Kind = ProcessCommandKind.SetPriority, Target = entry.Key, Priority = entry.Priority };
            CommandOutcome priorityOutcome = await _actions.ExecuteAsync(priorityCommand, cancellationToken).ConfigureAwait(false);
            ProcessCommand efficiencyCommand = new() { Kind = ProcessCommandKind.SetEfficiencyMode, Target = entry.Key, EnableEfficiencyMode = entry.Efficiency };
            CommandOutcome efficiencyOutcome = await _actions.ExecuteAsync(efficiencyCommand, cancellationToken).ConfigureAwait(false);
            if (priorityOutcome.Success || efficiencyOutcome.Success)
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
            Priority = Enum.IsDefined(rule.Priority) ? rule.Priority : ProcessPriorityLevel.Normal,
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
