using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<RuleMatchKind>))]
public enum RuleMatchKind
{
    Path = 0,
    Name = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter<RuleActionKind>))]
public enum RuleActionKind
{
    Priority = 0,
    EfficiencyMode = 1,
}

/// <summary>Persistent per-path/name rule (0.3-041): set priority class or efficiency mode.</summary>
public sealed record ProcessRule(
    string Id,
    string DisplayName,
    RuleMatchKind MatchKind,
    string Pattern,
    RuleActionKind ActionKind,
    ProcessPriorityLevel Priority = ProcessPriorityLevel.Normal,
    bool EfficiencyEnabled = true,
    bool Enabled = true,
    long CreatedUnixMs = 0);

/// <summary>Shared normalization rules for process rules persisted to rules.json.</summary>
public static class ProcessRuleNormalization
{
    public const int MaxRules = 1000;
    public const int MaxPatternLength = 512;
    public const int MaxDisplayNameLength = 128;

    public static ProcessRule? Normalize(ProcessRule? rule)
    {
        if (rule is null)
        {
            return null;
        }

        string pattern = rule.Pattern?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(pattern)
            || pattern.Length > MaxPatternLength
            || !Enum.IsDefined(rule.MatchKind)
            || !Enum.IsDefined(rule.ActionKind))
        {
            return null;
        }

        string name = string.IsNullOrWhiteSpace(rule.DisplayName) ? pattern : rule.DisplayName.Trim();
        return rule with
        {
            Id = rule.Id?.Trim() ?? string.Empty,
            DisplayName = name.Length > MaxDisplayNameLength ? name[..MaxDisplayNameLength] : name,
            Pattern = pattern,
            Priority = Enum.IsDefined(rule.Priority) && rule.Priority != ProcessPriorityLevel.Unknown ? rule.Priority : ProcessPriorityLevel.Normal,
            CreatedUnixMs = rule.CreatedUnixMs > 0 ? rule.CreatedUnixMs : 0,
        };
    }
}

public sealed record RuleApplyResult(
    string RuleId,
    ProcessKey Key,
    string ProcessName,
    string Action,
    bool Success,
    bool AccessDenied,
    string? Error,
    string? PreviousState = null)
{
    public bool Failed => !Success;
}

public sealed record RuleRunSummary(
    long TimestampUnixMs,
    int Matched,
    int Succeeded,
    int AccessDenied,
    int Failed,
    IReadOnlyList<RuleApplyResult>? Results = null,
    string? Error = null)
{
    public bool IsRejected => !string.IsNullOrEmpty(Error);

    public static RuleRunSummary Empty(long timestampUnixMs) => new(timestampUnixMs, 0, 0, 0, 0, null);
}

/// <summary>Rule persistence port (rules.json under %LOCALAPPDATA%\WinTask).</summary>
public interface IRuleStore
{
    ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<bool>> SaveAsync(IReadOnlyList<ProcessRule> rules, CancellationToken cancellationToken = default);
}

/// <summary>Rule service: CRUD, import/export, startup application and rollback support.</summary>
public interface IRuleService
{
    IReadOnlyList<ProcessRule> Rules { get; }

    ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<ProcessRule>> UpsertAsync(ProcessRule rule, CancellationToken cancellationToken = default);

    ValueTask<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);

    ValueTask<Result<bool>> SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default);

    ValueTask<Result<bool>> SaveAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<string>> ExportAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<IReadOnlyList<ProcessRule>>> ImportAsync(string json, CancellationToken cancellationToken = default);

    ValueTask<RuleRunSummary> ApplyToCurrentAsync(CancellationToken cancellationToken = default);

    ValueTask<RuleRunSummary> ApplyAtStartupAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<int>> RollbackLastAsync(CancellationToken cancellationToken = default);
}
