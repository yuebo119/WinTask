using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>On-demand Authenticode signature and SHA-256 hash details (0.3-040).</summary>
public sealed record SignatureInfo(
    ProcessKey Key,
    string? Path,
    bool? IsSigned,
    bool IsValid,
    string? Signer,
    string? HashSha256,
    string? Error = null,
    bool HashComputed = false,
    string? Reason = null);

public interface ISignatureService
{
    ValueTask<Result<SignatureInfo>> GetAsync(ProcessKey key, CancellationToken cancellationToken = default);
}

public enum StartupImpactLevel
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

/// <summary>Login timeline contribution of one startup entry (0.3-043).</summary>
public sealed record StartupImpact(
    string ItemId,
    StartupImpactLevel Level,
    double? CpuPercentAverage = null,
    double? CpuPercentPeak = null,
    long? DiskBytes = null,
    long? MemoryPeakBytes = null,
    int SampleCount = 0,
    long? FirstSeenUnixMs = null,
    string? Evidence = null)
{
    public bool HasData => Level != StartupImpactLevel.Unknown;
}

public interface IStartupImpactService
{
    ValueTask<Result<IReadOnlyList<StartupImpact>>> AnalyzeAsync(CancellationToken cancellationToken = default);
}

public sealed record ProcessDumpRequest(
    ProcessKey Key,
    string OutputPath,
    bool FullMemory = false);

public sealed record ProcessDumpResult(
    bool Success,
    string? OutputPath,
    long SizeBytes,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record UacVirtualizationInfo(
    ProcessKey Key,
    bool Supported,
    bool? Enabled,
    string? Error = null);

/// <summary>Advanced diagnostics (0.3-044): process dump and UAC file virtualization.</summary>
public interface IProcessDiagnosticsService
{
    ValueTask<Result<ProcessDumpResult>> CreateDumpAsync(ProcessDumpRequest request, CancellationToken cancellationToken = default);

    ValueTask<Result<UacVirtualizationInfo>> QueryVirtualizationAsync(ProcessKey key, CancellationToken cancellationToken = default);

    ValueTask<CommandOutcome> SetVirtualizationAsync(ProcessKey key, bool enabled, CancellationToken cancellationToken = default);
}
