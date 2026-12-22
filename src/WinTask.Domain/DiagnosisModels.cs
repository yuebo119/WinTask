using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

public enum DiagnosisSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2,
}

public enum DiagnosisStatus
{
    Available = 0,
    Partial = 1,
    InsufficientData = 2,
    TimedOut = 3,
}

public enum DiagnosisEvidenceKind
{
    Process = 0,
    Metric = 1,
    HistoryMoment = 2,
    WaitChain = 3,
    Page = 4,
}

public sealed record DiagnosisEvidence(
    string Label,
    string Value,
    DiagnosisEvidenceKind Kind = DiagnosisEvidenceKind.Metric,
    ProcessKey? ProcessKey = null,
    string? ProcessName = null,
    HistoryMetricKind? Metric = null,
    long? TimestampUnixMs = null,
    AppPage? TargetPage = null,
    WaitChainNode? WaitNode = null);

public enum DiagnosisActionKind
{
    OpenProcess = 0,
    OpenHistoryMoment = 1,
    OpenPerformance = 2,
    OpenServices = 3,
    OpenStartup = 4,
    ShowWaitChain = 5,
    CopySummary = 6,
}

public sealed record SuggestedAction(
    string Label,
    DiagnosisActionKind Kind,
    ProcessKey? ProcessKey = null,
    long? TimestampUnixMs = null,
    bool RequiresConfirmation = true,
    string? Description = null);

/// <summary>One deterministic Why Slow diagnosis card. Rule IDs and versions are centralized.</summary>
public sealed record Diagnosis(
    string RuleId,
    string RuleVersion,
    string Title,
    string Summary,
    DiagnosisSeverity Severity,
    double Confidence,
    DiagnosisStatus Status = DiagnosisStatus.Available,
    IReadOnlyList<DiagnosisEvidence>? Evidence = null,
    IReadOnlyList<SuggestedAction>? Actions = null,
    string? Explanation = null)
{
    public bool IsPartial => Status is DiagnosisStatus.Partial or DiagnosisStatus.TimedOut;
}

public sealed record DiagnosisReport(
    IReadOnlyList<Diagnosis> Diagnoses,
    bool IsPartial,
    double ElapsedMs,
    long TimestampUnixMs,
    IReadOnlyList<string>? SkippedRules = null)
{
    public static DiagnosisReport Empty(long timestampUnixMs = 0) => new(Array.Empty<Diagnosis>(), false, 0, timestampUnixMs);
}

public enum LeakKind
{
    Handles = 0,
    ChildProcesses = 1,
    ResidualMemory = 2,
}

/// <summary>Leak hint for a process whose handle/child/memory baseline grew outside normal peaks.</summary>
public sealed record LeakHint(
    ProcessKey Key,
    string Name,
    LeakKind Kind,
    double Growth,
    double Threshold,
    string Explanation,
    long TimestampUnixMs,
    DiagnosisSeverity Severity = DiagnosisSeverity.Warning);

/// <summary>Central thresholds for Why Slow rules (0.3-020).</summary>
public static class DiagnosisThresholds
{
    public const string Version = "1.0";

    // CPU saturation
    public const double CpuSaturationPercent = 85;
    public const double CpuCriticalPercent = 95;
    public const double SingleCoreSaturationPercent = 90;
    public const double CpuDominantProcessShare = 0.4;

    // Memory pressure
    public const double MemoryUsedHighPercent = 90;
    public const double MemoryAvailableLowRatio = 0.08;
    public const double MemoryCommitHighRatio = 0.95;

    // Disk slow
    public const double DiskLatencySlowMs = 25;
    public const double DiskLatencyCriticalMs = 50;
    public const double DiskQueueSlow = 2;
    public const double DiskBusyPercent = 80;
    public const double DiskBusyButLowThroughputBytesPerSecond = 1024 * 1024;

    // GPU / NPU
    public const double GpuBusyPercent = 85;
    public const double GpuCriticalPercent = 95;
    public const double VramHighPercent = 90;

    // Network / leaks / startup
    public const double LeakHandleGrowth = 500;
    public const double LeakChildProcessGrowth = 10;
    public const long LeakResidualMemoryGrowthBytes = 256L * 1024 * 1024;
    public const long RuleTimeoutMs = 20;
    public const long StartupImpactWindowMs = 120_000;
}

public interface IDiagnosisRule
{
    string Id { get; }

    string Version { get; }

    Diagnosis? Evaluate(DiagnosisInput input);
}

/// <summary>
/// Aggregates the current snapshot, recent history and optional wait-chain/leak hints. All inputs
/// are pure data so rules are deterministic and unit-testable.
/// </summary>
public sealed record DiagnosisInput(
    long TimestampUnixMs,
    SystemMetrics System,
    IReadOnlyList<ProcessRow> Processes,
    IReadOnlyList<HistoryFramePoint> HistoryFrames,
    IReadOnlyList<HistoryProcessAggregate> HistoryProcesses,
    IReadOnlyDictionary<ProcessKey, WaitChainResult>? WaitChains = null,
    IReadOnlyList<LeakHint>? LeakHints = null,
    bool HistoryAvailable = false);

public interface IDiagnosisService
{
    ValueTask<DiagnosisReport> AnalyzeAsync(ProcessKey? focusProcess = null, CancellationToken cancellationToken = default);
}
