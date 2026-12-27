using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Reads PDH Work Unit host/application-owner PID pairs. Instance names are only correlation keys;
/// the authoritative owner is the App Owner Process ID counter value. Invalid, non-finite, fractional,
/// self-referential and conflicting host mappings are ignored so grouping falls back safely.
/// </summary>
public sealed class PdhWorkUnitSource : IWorkUnitOwnershipSource, IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const string HostCounterPath = @"\Work Unit(*)\Host Process ID";
    private const string OwnerCounterPath = @"\Work Unit(*)\App Owner Process ID";
    private const int MaxBufferBytes = 4 * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, uint> _ownersByInstance = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _instanceNamePool = new(StringComparer.Ordinal);
    private readonly HashSet<uint> _ambiguousHosts = [];
    private bool _initStarted;
    private bool _initFailed;
    private bool _disposed;
    private PdhSession? _session;
    private nint _scratch;
    private nuint _scratchSize;

    public unsafe ValueTask<Result<WorkUnitOwnershipBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(Result<WorkUnitOwnershipBatch>.Failure(
                    WinTaskErrorCodes.InvalidState,
                    "Work Unit source disposed",
                    "pdh-workunit"));
            }

            if (_session is null)
            {
                if (_initFailed)
                {
                    if (!_initStarted)
                    {
                        _initStarted = true;
                        _ = DedicatedAsync.RunAsync(WorkDomain.Management, InitializePdh);
                    }

                    return ValueTask.FromResult(Result<WorkUnitOwnershipBatch>.Failure(
                        WinTaskErrorCodes.SourceFailed,
                        "Work Unit counters unavailable",
                        "pdh-workunit"));
                }

                if (!_initStarted)
                {
                    _initStarted = true;
                    // First PDH counter registration can take hundreds of ms on cold start; never block sampling.
                    _ = DedicatedAsync.RunAsync(WorkDomain.Management, InitializePdh);
                }

                return ValueTask.FromResult(Result<WorkUnitOwnershipBatch>.Success(WorkUnitOwnershipBatch.Empty));
            }

            try
            {
                return ValueTask.FromResult(ReadCore());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ValueTask.FromResult(Result<WorkUnitOwnershipBatch>.Failure(
                    WinTaskErrorCodes.SourceFailed,
                    ex.GetType().Name,
                    "pdh-workunit"));
            }
        }
    }

    private unsafe Result<WorkUnitOwnershipBatch> ReadCore()
    {
        PdhSession? session = _session;
        if (session is null || session.Query == 0)
        {
            return Result<WorkUnitOwnershipBatch>.Success(WorkUnitOwnershipBatch.Empty);
        }

        if (NativeMethods.PdhCollectQueryData(session.Query) != 0)
        {
            return Result<WorkUnitOwnershipBatch>.Failure(
                WinTaskErrorCodes.SourceFailed,
                "Work Unit counters unavailable",
                "pdh-workunit");
        }

        _ownersByInstance.Clear();
        _ambiguousHosts.Clear();
        if (session.Owner == 0 || !TryReadCounterArray(session.Owner, out PdhFmtCounterValueItem* ownerItems, out uint ownerCount))
        {
            return Result<WorkUnitOwnershipBatch>.Success(WorkUnitOwnershipBatch.Empty);
        }

        for (uint i = 0; i < ownerCount; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref ownerItems[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !TryReadPid(item.Value.DoubleValue, out uint ownerPid))
            {
                continue;
            }

            ReadOnlySpan<char> name = NameSpan(item.Name);
            if (name.IsEmpty)
            {
                continue;
            }

            _ownersByInstance[InternInstanceName(name)] = ownerPid;
        }

        if (_ownersByInstance.Count == 0
            || session.Host == 0
            || !TryReadCounterArray(session.Host, out PdhFmtCounterValueItem* hostItems, out uint hostCount))
        {
            return Result<WorkUnitOwnershipBatch>.Success(WorkUnitOwnershipBatch.Empty);
        }

        var owners = new Dictionary<uint, uint>();
        var ownerLookup = _ownersByInstance.GetAlternateLookup<ReadOnlySpan<char>>();
        for (uint i = 0; i < hostCount; i++)
        {
            ref readonly PdhFmtCounterValueItem item = ref hostItems[i];
            if (item.Value.CStatus != 0 || item.Name == 0 || !TryReadPid(item.Value.DoubleValue, out uint hostPid))
            {
                continue;
            }

            if (!ownerLookup.TryGetValue(NameSpan(item.Name), out uint ownerPid)
                || ownerPid == 0
                || hostPid == 0
                || ownerPid == hostPid
                || _ambiguousHosts.Contains(hostPid))
            {
                continue;
            }

            if (owners.TryGetValue(hostPid, out uint existing))
            {
                if (existing != ownerPid)
                {
                    owners.Remove(hostPid);
                    _ambiguousHosts.Add(hostPid);
                }

                continue;
            }

            owners[hostPid] = ownerPid;
        }

        return Result<WorkUnitOwnershipBatch>.Success(owners.Count == 0
            ? WorkUnitOwnershipBatch.Empty
            : new WorkUnitOwnershipBatch(owners));
    }

    private string InternInstanceName(ReadOnlySpan<char> name)
    {
        var lookup = _instanceNamePool.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(name, out string? existing))
        {
            return existing;
        }

        string created = new(name);
        if (_instanceNamePool.Count >= 4096)
        {
            _instanceNamePool.Clear();
        }

        _instanceNamePool[created] = created;
        return created;
    }

    private static bool TryReadPid(double value, out uint pid)
    {
        pid = 0;
        if (!double.IsFinite(value) || value <= 0d || value > uint.MaxValue || value != Math.Floor(value))
        {
            return false;
        }

        pid = (uint)value;
        return pid != 0;
    }

    private void InitializePdh()
    {
        PdhSession? session = null;
        try
        {
            session = CreateSession();
        }
        catch (Exception)
        {
            session?.Dispose();
            session = null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                session?.Dispose();
                return;
            }

            if (session is null)
            {
                _session = null;
                _initFailed = true;
                _initStarted = false;
            }
            else
            {
                _session = session;
                _initFailed = false;
            }
        }
    }

    private static PdhSession? CreateSession()
    {
        if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) != 0 || query == 0)
        {
            return null;
        }

        var session = new PdhSession(query)
        {
            Host = AddCounter(query, HostCounterPath),
            Owner = AddCounter(query, OwnerCounterPath),
        };
        if (session.Host == 0 || session.Owner == 0)
        {
            session.Dispose();
            return null;
        }

        return session;
    }

    private static nint AddCounter(nint query, string path)
    {
        if (query == 0)
        {
            return 0;
        }

        return NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) == 0 ? counter : 0;
    }

    private sealed class PdhSession : IDisposable
    {
        public PdhSession(nint query) => Query = query;

        public nint Query { get; private set; }

        public nint Host { get; init; }

        public nint Owner { get; init; }

        public void Dispose()
        {
            if (Query != 0)
            {
                NativeMethods.PdhCloseQuery(Query);
                Query = 0;
            }
        }
    }

    private unsafe bool TryReadCounterArray(nint counter, out PdhFmtCounterValueItem* items, out uint itemCount)
    {
        items = null;
        itemCount = 0;
        if (counter == 0)
        {
            return false;
        }

        uint bufferSize = 0;
        uint count = 0;
        uint status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref count, 0);
        if (status != PdhMoreData || bufferSize == 0 || bufferSize > MaxBufferBytes)
        {
            return false;
        }

        EnsureScratch(bufferSize);
        status = NativeMethods.PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref count, _scratch);
        if (status != 0)
        {
            return false;
        }

        items = (PdhFmtCounterValueItem*)_scratch;
        itemCount = count;
        return true;
    }

    private unsafe void EnsureScratch(uint bytes)
    {
        if ((nuint)bytes <= _scratchSize)
        {
            return;
        }

        nint next = (nint)NativeMemory.Alloc(bytes);
        if (next == 0)
        {
            throw new OutOfMemoryException("Unable to allocate PDH Work Unit counter buffer.");
        }

        if (_scratch != 0)
        {
            NativeMemory.Free((void*)_scratch);
        }

        _scratch = next;
        _scratchSize = bytes;
    }

    private static unsafe ReadOnlySpan<char> NameSpan(nint name)
    {
        char* pointer = (char*)name;
        int length = 0;
        while (pointer[length] != '\0')
        {
            length++;
        }

        return new ReadOnlySpan<char>(pointer, length);
    }

    public unsafe void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            PdhSession? session = _session;
            _session = null;
            session?.Dispose();
            if (_scratch != 0)
            {
                NativeMemory.Free((void*)_scratch);
                _scratch = 0;
                _scratchSize = 0;
            }
        }
    }
}
