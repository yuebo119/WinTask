using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Policy → confirmation → standard/elevated execution → redacted audit.
/// Destructive commands never retry automatically; expected failures return structured outcomes.
/// </summary>
public sealed class CommandDispatcher
{
    private readonly IProcessActionService _actions;
    private readonly IPrivilegeBroker? _privilege;
    private readonly ICommandAuditLog? _audit;
    private readonly TimeProvider _timeProvider;

    public CommandDispatcher(
        IProcessActionService actions,
        IPrivilegeBroker? privilege = null,
        ICommandAuditLog? audit = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _actions = actions;
        _privilege = privilege;
        _audit = audit;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<CommandOutcome> ExecuteAsync(
        ProcessCommand command,
        ProcessRow? target,
        CommandPolicyContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        CommandPolicyDecision decision = CommandPolicy.Evaluate(command, target, context);
        if (!decision.IsAllowed)
        {
            Audit(command, decision, success: false, decision.DenyCode);
            return CommandOutcome.Fail(decision.DenyCode ?? WinTaskErrorCodes.InvalidState, decision.DenyReason ?? "命令被策略拒绝", "policy");
        }

        bool confirmed = !string.IsNullOrEmpty(command.ConfirmationNonce);
        if (decision.Confirmation == ConfirmationRequirement.Required && !confirmed)
        {
            Audit(command, decision, success: false, WinTaskErrorCodes.ConfirmationRequired);
            return CommandOutcome.Fail(WinTaskErrorCodes.ConfirmationRequired, "该操作需要先确认", "policy");
        }

        CommandOutcome outcome;
        if (decision.NeedsAdministrator)
        {
            if (_privilege is null)
            {
                outcome = CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "该操作需要管理员权限", "policy");
            }
            else
            {
                var request = new ElevatedCommandRequest(
                    command,
                    command.ConfirmationNonce ?? string.Empty,
                    command.RequestId ?? Guid.NewGuid().ToString("N"));
                outcome = await _privilege.RunElevatedAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            try
            {
                // Action implementations perform Win32 verification/termination synchronously;
                // keep them off the UI thread on the dedicated bounded actions worker.
                outcome = await DedicatedAsync.RunAsync(
                    WorkDomain.Actions,
                    () => _actions.ExecuteAsync(command, cancellationToken).AsTask().GetAwaiter().GetResult(),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                outcome = CommandOutcome.Fail(WinTaskErrorCodes.Cancelled, "操作已取消", "execute");
            }
            catch (Exception ex)
            {
                outcome = CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "execute");
            }

            // Access denied on a standard-integrity attempt: escalate once through the one-shot UAC helper
            // when the command is in the helper whitelist. The helper re-verifies identity/protection.
            if (!outcome.Success && outcome.ErrorCode == WinTaskErrorCodes.NeedsElevation && _privilege is not null && IsHelperWhitelisted(command.Kind))
            {
                var elevatedRequest = new ElevatedCommandRequest(
                    command,
                    command.ConfirmationNonce ?? string.Empty,
                    command.RequestId ?? Guid.NewGuid().ToString("N"));
                outcome = await _privilege.RunElevatedAsync(elevatedRequest, cancellationToken).ConfigureAwait(false);
            }
        }

        Audit(command, decision, outcome.Success, outcome.ErrorCode);
        return outcome;
    }

    private void Audit(ProcessCommand command, CommandPolicyDecision decision, bool success, string? errorCode)
    {
        if (_audit is null)
        {
            return;
        }

        try
        {
            _audit.Record(new CommandAuditEntry(
                _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(),
                command.Kind,
                command.Target,
                success,
                errorCode,
                decision.NeedsAdministrator,
                !string.IsNullOrEmpty(command.ConfirmationNonce)));
        }
        catch
        {
            // Audit sinks must never break command execution.
        }
    }

    /// <summary>Creates a fresh one-time confirmation nonce for a confirmed command.</summary>
    public static string CreateConfirmationNonce() => Guid.NewGuid().ToString("N");

    /// <summary>Command kinds covered by the 0.1.0 elevated helper whitelist.</summary>
    public static bool IsHelperWhitelisted(ProcessCommandKind kind) => kind is
        ProcessCommandKind.EndProcess or
        ProcessCommandKind.EndProcessTree or
        ProcessCommandKind.SetPriority or
        ProcessCommandKind.SetEfficiencyMode or
        ProcessCommandKind.Suspend or
        ProcessCommandKind.Resume or
        ProcessCommandKind.RestartExplorer;
}
