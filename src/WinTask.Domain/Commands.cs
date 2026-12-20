namespace WinTask.Domain;

public enum ProcessCommandKind
{
    EndProcess = 0,
    EndProcessTree = 1,
    RestartExplorer = 2,
    SetPriority = 3,
    SetEfficiencyMode = 4,
    Suspend = 5,
    Resume = 6,
    SwitchToWindow = 7,
    OpenFileLocation = 8,
    RunNewTask = 9,
    Copy = 10,
}

/// <summary>A user-issued process command. ProcessKey is the only target identity accepted.</summary>
public sealed record ProcessCommand
{
    public required ProcessCommandKind Kind { get; init; }

    public ProcessKey? Target { get; init; }

    public string? TargetName { get; init; }

    public bool TargetIsProtected { get; init; }

    public ProcessPriorityLevel? Priority { get; init; }

    public bool EnableEfficiencyMode { get; init; }

    public string? ExecutablePath { get; init; }

    public string? Arguments { get; init; }

    public string? WorkingDirectory { get; init; }

    public bool IsFrozen { get; init; }

    public bool IsSelf { get; init; }

    /// <summary>One-time confirmation token bound to a destructive command after the UI dialog.</summary>
    public string? ConfirmationNonce { get; init; }

    public string? RequestId { get; init; }
}

public enum ConfirmationRequirement
{
    None = 0,
    Required = 1,
    HardBlocked = 2,
}

/// <summary>Policy decision produced by the shared command policy (UI, palette and helper all use it).</summary>
public sealed record CommandPolicyDecision(
    bool IsAllowed,
    ConfirmationRequirement Confirmation,
    bool NeedsAdministrator,
    string? DenyCode = null,
    string? DenyReason = null,
    bool IsDestructive = false)
{
    public static CommandPolicyDecision Allow(bool needsAdministrator = false, bool destructive = false) =>
        new(true, ConfirmationRequirement.None, needsAdministrator, IsDestructive: destructive);

    public static CommandPolicyDecision Confirm(bool needsAdministrator = false) =>
        new(true, ConfirmationRequirement.Required, needsAdministrator, IsDestructive: true);

    public static CommandPolicyDecision Deny(string code, string reason) =>
        new(false, ConfirmationRequirement.HardBlocked, false, code, reason);
}

/// <summary>Structured command result. Expected failures never throw across layers.</summary>
public sealed record CommandOutcome(
    bool Success,
    string? ErrorCode = null,
    string? Message = null,
    string? Stage = null,
    int NativeCode = 0,
    bool NeedsRefresh = true)
{
    public static CommandOutcome Ok(string? message = null) => new(true, Message: message);

    public static CommandOutcome Fail(string errorCode, string message, string? stage = null, int nativeCode = 0) =>
        new(false, errorCode, message, stage, nativeCode);
}
