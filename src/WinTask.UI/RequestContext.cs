using System.Threading;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Common identity for an asynchronous UI request: monotonic request id, data-source generation,
/// optional target process identity and cancellation token. Results are committed only after the
/// current id/source/target checks pass.
/// </summary>
internal readonly record struct RequestContext(
    long Id,
    long SourceGeneration,
    ProcessKey? Target,
    CancellationToken Token)
{
    public bool IsCurrent(long currentId, long currentSourceGeneration, ProcessKey? currentTarget = null) =>
        !Token.IsCancellationRequested
        && Id == currentId
        && SourceGeneration == currentSourceGeneration
        && (Target is null || Target == currentTarget);
}
