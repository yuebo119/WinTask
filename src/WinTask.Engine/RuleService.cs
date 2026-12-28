using System;
using System.Collections.Generic;
using System.Linq;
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
    private readonly CommandDispatcher _dispatcher;
    private readonly SnapshotStore _snapshots;
    private readonly TimeProvider _timeProvider;
    private readonly uint _selfPid;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private List<ProcessRule> _rules = [];
    private RuleRunSummary _lastRun = RuleRunSummary.Empty(0);
    private List<PreviousRuleState> _previousStates = [];

    private sealed record PreviousRuleState(
        ProcessKey Key,
        string Name,
        bool IsProtected,
        RuleActionKind ActionKind,
        ProcessPriorityLevel? Priority,
        bool? Efficiency);

    public RuleService(
        IRuleStore store,
        IProcessActionService actions,
        SnapshotStore snapshots,
        TimeProvider? timeProvider = null,
        CommandDispatcher? dispatcher = null,
        uint selfPid = 0)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(snapshots);
        _store = store;
        _actions = actions;
        _snapshots = snapshots;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dispatcher = dispatcher ?? new CommandDispatcher(actions, timeProvider: _timeProvider);
        _selfPid = selfPid;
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
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Result<IReadOnlyList<ProcessRule>> result = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return result;
            }

            var loaded = new List<ProcessRule>();
            for (int i = 0; i < result.Value.Count && loaded.Count < 100; i++)
            {
                ProcessRule? rule = Normalize(result.Value[i]);
                if (rule is not null)
                {
                    loaded.Add(rule);
                }
            }

            lock (_gate)
            {
                _rules = loaded;
            }

            return result;
        }
        finally
        {
            _writeGate.Release();
        }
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

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ProcessRule> candidate = Rules.ToList();
            int existing = candidate.FindIndex(r => string.Equals(r.Id, normalized.Id, StringComparison.Ordinal));
            if (existing >= 0)
            {
                candidate[existing] = normalized;
            }
            else
            {
                if (candidate.Count >= 100)
                {
                    return Result<ProcessRule>.Failure(WinTaskErrorCodes.InvalidState, "规则数量已达上限（100）", "rules-upsert");
                }

                candidate.Add(normalized);
            }

            // Persist the immutable candidate first; only a successful save becomes visible in memory.
            Result<bool> saved = await _store.SaveAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (!saved.IsSuccess)
            {
                return Result<ProcessRule>.Failure(saved.Error!);
            }

            lock (_gate)
            {
                _rules = candidate;
            }

            return Result<ProcessRule>.Success(normalized);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ProcessRule> candidate = Rules.ToList();
            if (candidate.RemoveAll(r => string.Equals(r.Id, id, StringComparison.Ordinal)) == 0)
            {
                return false;
            }

            Result<bool> saved = await _store.SaveAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (!saved.IsSuccess)
            {
                return false;
            }

            lock (_gate)
            {
                _rules = candidate;
            }

            return true;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<Result<bool>> SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ProcessRule> candidate = Rules.ToList();
            int index = candidate.FindIndex(r => string.Equals(r.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "找不到规则", "rules-toggle");
            }

            candidate[index] = candidate[index] with { Enabled = enabled };
            Result<bool> saved = await _store.SaveAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (!saved.IsSuccess)
            {
                return saved;
            }

            lock (_gate)
            {
                _rules = candidate;
            }

            return Result<bool>.Success(true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<Result<bool>> SaveAsync(CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _store.SaveAsync(Rules, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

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

            await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                List<ProcessRule> candidate = Rules.ToList();
                foreach (ProcessRule rule in imported)
                {
                    int existing = candidate.FindIndex(r => string.Equals(r.Id, rule.Id, StringComparison.Ordinal));
                    if (existing >= 0)
                    {
                        candidate[existing] = rule;
                    }
                    else if (candidate.Count < 100)
                    {
                        candidate.Add(rule);
                    }
                }

                Result<bool> saved = await _store.SaveAsync(candidate, cancellationToken).ConfigureAwait(false);
                if (!saved.IsSuccess)
                {
                    return Result<IReadOnlyList<ProcessRule>>.Failure(saved.Error!);
                }

                lock (_gate)
                {
                    _rules = candidate;
                }

                return Result<IReadOnlyList<ProcessRule>>.Success(imported);
            }
            finally
            {
                _writeGate.Release();
            }
        }
        catch (JsonException)
        {
            return Result<IReadOnlyList<ProcessRule>>.Failure(WinTaskErrorCodes.InvalidArgument, "规则 JSON 格式无效", "rules-import");
        }
    }

    public ValueTask<RuleRunSummary> ApplyToCurrentAsync(CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(
            WorkDomain.Rules,
            () => ApplyCoreAsync(cancellationToken).AsTask().GetAwaiter().GetResult(),
            cancellationToken));

    public ValueTask<RuleRunSummary> ApplyAtStartupAsync(CancellationToken cancellationToken = default) =>
        ApplyToCurrentAsync(cancellationToken);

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
                ProcessRow targetRow = row.ToRow();
                if (rule.ActionKind == RuleActionKind.Priority)
                {
                    action = "优先级 " + rule.Priority;
                    if (!ProcessPriority.TryToNativeClass(rule.Priority, out _) || rule.Priority == ProcessPriorityLevel.Realtime)
                    {
                        failed++;
                        results.Add(new RuleApplyResult(
                            rule.Id,
                            row.Key,
                            row.Name,
                            action,
                            false,
                            false,
                            rule.Priority == ProcessPriorityLevel.Realtime ? "自动规则不允许实时优先级" : "规则优先级无效",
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
                    outcome = await ExecuteRuleActionAsync(priorityCommand, targetRow, cancellationToken).ConfigureAwait(false);
                    if (outcome.Success)
                    {
                        succeeded++;
                        if (beforePriority != ProcessPriorityLevel.Unknown)
                        {
                            previous.Add(new PreviousRuleState(row.Key, row.Name, row.IsProtected, RuleActionKind.Priority, beforePriority, null));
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
                    outcome = await ExecuteRuleActionAsync(efficiencyCommand, targetRow, cancellationToken).ConfigureAwait(false);
                    if (outcome.Success)
                    {
                        succeeded++;
                        previous.Add(new PreviousRuleState(row.Key, row.Name, row.IsProtected, RuleActionKind.EfficiencyMode, null, beforeEfficiency));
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

    private async ValueTask<CommandOutcome> ExecuteRuleActionAsync(ProcessCommand command, ProcessRow target, CancellationToken cancellationToken)
    {
        try
        {
            var context = new CommandPolicyContext(_selfPid, false, TargetCount: 1, TreeContainsProtected: false);
            return await _dispatcher.ExecuteAsync(command, target, context, cancellationToken).ConfigureAwait(false);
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
            ProcessRow target = new(
                entry.Key,
                entry.Name,
                string.Empty,
                null,
                null,
                null,
                null,
                null,
                null,
                IsProtected: entry.IsProtected,
                Flags: entry.IsProtected ? ProcessFlags.Protected : ProcessFlags.None);
            CommandOutcome outcome;
            if (entry.ActionKind == RuleActionKind.Priority && entry.Priority is { } priority && priority != ProcessPriorityLevel.Unknown)
            {
                outcome = await ExecuteRuleActionAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = entry.Key, TargetName = entry.Name, TargetIsProtected = entry.IsProtected, Priority = priority },
                    target,
                    cancellationToken).ConfigureAwait(false);
            }
            else if (entry.ActionKind == RuleActionKind.EfficiencyMode && entry.Efficiency is { } efficiency)
            {
                outcome = await ExecuteRuleActionAsync(
                    new ProcessCommand { Kind = ProcessCommandKind.SetEfficiencyMode, Target = entry.Key, TargetName = entry.Name, TargetIsProtected = entry.IsProtected, EnableEfficiencyMode = efficiency },
                    target,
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
