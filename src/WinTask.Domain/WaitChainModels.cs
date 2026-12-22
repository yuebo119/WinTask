using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

public enum WaitChainNodeKind
{
    Unknown = 0,
    Thread = 1,
    Process = 2,
    CriticalSection = 3,
    Mutex = 4,
    Semaphore = 5,
    Event = 6,
    Alpc = 7,
    Com = 8,
}

/// <summary>One node in a Wait Chain Traversal result (thread, process, lock or COM/ALPC object).</summary>
public sealed record WaitChainNode(
    int Index,
    WaitChainNodeKind Kind,
    uint Pid,
    uint ThreadId,
    string Name,
    string? ObjectName = null,
    bool IsDeadlock = false,
    bool IsBlocked = true,
    string? StatusText = null)
{
    public bool IsProcessOrThread => Kind is WaitChainNodeKind.Thread or WaitChainNodeKind.Process;
}

public sealed record WaitChainResult(
    ProcessKey Key,
    uint ThreadId,
    IReadOnlyList<WaitChainNode> Nodes,
    bool IsComplete,
    bool TimedOut,
    WinTaskError? Error = null)
{
    public bool HasCycle
    {
        get
        {
            if (Nodes is null)
            {
                return false;
            }

            for (int i = 0; i < Nodes.Count; i++)
            {
                if (Nodes[i].IsDeadlock)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Windows WCT adapter (OpenThreadWaitChainSession/GetThreadWaitChain) port.</summary>
public interface IWaitChainProbe
{
    ValueTask<Result<WaitChainResult>> QueryAsync(ProcessKey key, uint threadId = 0, CancellationToken cancellationToken = default);
}
