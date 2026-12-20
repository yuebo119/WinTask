using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

public interface IClock
{
    long GetTimestamp();
}

public interface IProcessSource
{
    ValueTask<IReadOnlyList<ProcessRow>> ReadSnapshotAsync(CancellationToken cancellationToken = default);
}

public interface IHistoryStore
{
    ValueTask<Result<int>> CountFramesAsync(long fromUnixMs, long toUnixMs, CancellationToken cancellationToken = default);
}

public interface IPrivilegeBroker
{
    ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default);
}
