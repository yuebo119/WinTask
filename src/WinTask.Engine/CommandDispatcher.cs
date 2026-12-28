using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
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
    private const long ConfirmationNonceLifetimeMs = 10 * 60_000;
    private static readonly byte[] s_nonceKey = RandomNumberGenerator.GetBytes(32);
    private static readonly Dictionary<string, long> s_consumedNonces = new(StringComparer.Ordinal);
    private static readonly Lock s_nonceGate = new();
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
            Audit(command, success: false, decision.DenyCode, elevated: false, confirmed: false);
            return CommandOutcome.Fail(decision.DenyCode ?? WinTaskErrorCodes.InvalidState, decision.DenyReason ?? "命令被策略拒绝", "policy");
        }

        bool confirmed = ValidateConfirmationNonce(command.ConfirmationNonce);
        if (decision.Confirmation == ConfirmationRequirement.Required && !confirmed)
        {
            Audit(command, success: false, WinTaskErrorCodes.ConfirmationRequired, elevated: false, confirmed: false);
            return CommandOutcome.Fail(WinTaskErrorCodes.ConfirmationRequired, "该操作需要先确认", "policy");
        }

        CommandOutcome outcome;
        bool executedElevated = false;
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
                executedElevated = true;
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
            catch (WorkQueueFullException)
            {
                outcome = CommandOutcome.Fail(WinTaskErrorCodes.Busy, "操作队列繁忙，请稍后重试", "execute");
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
                executedElevated = true;
            }
        }

        Audit(command, outcome.Success, outcome.ErrorCode, executedElevated, confirmed);
        return outcome;
    }

    private void Audit(ProcessCommand command, bool success, string? errorCode, bool elevated, bool confirmed)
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
                elevated,
                confirmed));
        }
        catch
        {
            // Audit sinks must never break command execution.
        }
    }

    /// <summary>Creates a signed, timestamped, one-time confirmation nonce for a confirmed command.</summary>
    public static string CreateConfirmationNonce()
    {
        byte[] payload = new byte[24];
        BinaryPrimitives.WriteInt64LittleEndian(payload, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        RandomNumberGenerator.Fill(payload.AsSpan(8));
        byte[] signature = HMACSHA256.HashData(s_nonceKey, payload);
        return Base64UrlEncode(payload) + "." + Base64UrlEncode(signature.AsSpan(0, 16));
    }

    private static bool ValidateConfirmationNonce(string? nonce)
    {
        if (string.IsNullOrEmpty(nonce) || nonce.Length > 128)
        {
            return false;
        }

        int dot = nonce.IndexOf('.');
        if (dot <= 0 || dot != nonce.LastIndexOf('.'))
        {
            return false;
        }

        byte[]? payload = Base64UrlDecode(nonce[..dot]);
        byte[]? signature = Base64UrlDecode(nonce[(dot + 1)..]);
        if (payload is null || payload.Length != 24 || signature is null || signature.Length != 16)
        {
            return false;
        }

        byte[] expected = HMACSHA256.HashData(s_nonceKey, payload);
        if (!CryptographicOperations.FixedTimeEquals(signature, expected.AsSpan(0, 16)))
        {
            return false;
        }

        long timestamp = BinaryPrimitives.ReadInt64LittleEndian(payload);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (timestamp > now + 60_000 || now - timestamp > ConfirmationNonceLifetimeMs)
        {
            return false;
        }

        lock (s_nonceGate)
        {
            if (s_consumedNonces.ContainsKey(nonce))
            {
                return false;
            }

            s_consumedNonces[nonce] = now;
            if (s_consumedNonces.Count > 4096)
            {
                var expired = new List<string>();
                foreach (KeyValuePair<string, long> pair in s_consumedNonces)
                {
                    if (now - pair.Value > ConfirmationNonceLifetimeMs)
                    {
                        expired.Add(pair.Key);
                    }
                }

                for (int i = 0; i < expired.Count; i++)
                {
                    s_consumedNonces.Remove(expired[i]);
                }
            }
        }

        return true;
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[]? Base64UrlDecode(string text)
    {
        string padded = text.Replace('-', '+').Replace('_', '/');
        padded += (padded.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty,
        };
        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return null;
        }
    }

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
