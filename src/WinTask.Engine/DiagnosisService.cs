using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Background Why Slow service. Captures the latest snapshot, recent history, leak hints and
/// optional wait chains, then runs the deterministic rule engine within its 20 ms budget.
/// </summary>
public sealed class DiagnosisService : IDiagnosisService, IDisposable
{
    private readonly SnapshotStore _snapshots;
    private readonly IHistoryService? _history;
    private readonly IWaitChainProbe? _waitChainProbe;
    private readonly HistorySettings _historySettings;
    private readonly TimeProvider _timeProvider;
    private readonly DiagnosisEngine _engine;
    private readonly LeakDetector _leakDetector;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DiagnosisReport _latest = DiagnosisReport.Empty();
    private bool _disposed;

    public DiagnosisService(
        SnapshotStore snapshots,
        IHistoryService? history,
        IWaitChainProbe? waitChainProbe,
        HistorySettings historySettings,
        TimeProvider? timeProvider = null,
        DiagnosisEngine? engine = null,
        LeakDetector? leakDetector = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(historySettings);
        _snapshots = snapshots;
        _history = history;
        _waitChainProbe = waitChainProbe;
        _historySettings = historySettings;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _engine = engine ?? new DiagnosisEngine();
        _leakDetector = leakDetector ?? new LeakDetector();
    }

    public DiagnosisReport Latest => Volatile.Read(ref _latest);

    public IReadOnlyList<LeakHint> LatestLeakHints => _leakDetector.LatestHints;

    public DiagnosisEngine Engine => _engine;

    public async ValueTask<DiagnosisReport> AnalyzeAsync(ProcessKey? focusProcess = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            using SnapshotLease? lease = _snapshots.AcquireLatest();
            if (lease is null)
            {
                DiagnosisReport empty = DiagnosisReport.Empty(now);
                Volatile.Write(ref _latest, empty);
                return empty;
            }

            ProcessSnapshot snapshot = lease.Snapshot;
            long timestamp = snapshot.TimestampUnixMs > 0 ? snapshot.TimestampUnixMs : now;
            var processes = new List<ProcessRow>(snapshot.Count);
            ProcessColumns columns = snapshot.Columns;
            for (int i = 0; i < snapshot.Count; i++)
            {
                processes.Add(columns.Row(i).ToRow());
            }

            IReadOnlyList<LeakHint> leakHints = _historySettings.LeakHintsEnabled
                ? _leakDetector.Observe(snapshot, timestamp, _historySettings.IgnoredLeakKeys)
                : Array.Empty<LeakHint>();

            IReadOnlyList<HistoryFramePoint> frames = Array.Empty<HistoryFramePoint>();
            IReadOnlyList<HistoryProcessAggregate> historyProcesses = Array.Empty<HistoryProcessAggregate>();
            bool historyAvailable = false;
            if (_history is not null)
            {
                Result<IReadOnlyList<HistoryFramePoint>> frameResult = await _history.QueryFramesAsync(
                    new HistoryFrameQuery(timestamp - 300_000, timestamp + 1000, 120),
                    cancellationToken).ConfigureAwait(false);
                if (frameResult.IsSuccess)
                {
                    frames = frameResult.Value;
                    historyAvailable = frames.Count > 0;
                }

                Result<IReadOnlyList<HistoryProcessAggregate>> processResult = await _history.QueryProcessesAsync(
                    new HistoryProcessQuery(timestamp - 600_000, timestamp + 1000, 20),
                    cancellationToken).ConfigureAwait(false);
                if (processResult.IsSuccess)
                {
                    historyProcesses = processResult.Value;
                }
            }

            Dictionary<ProcessKey, WaitChainResult>? waitChains = null;
            if (_waitChainProbe is not null && !_disposed)
            {
                waitChains = await ProbeWaitChainsAsync(processes, focusProcess, cancellationToken).ConfigureAwait(false);
            }

            var input = new DiagnosisInput(
                timestamp,
                snapshot.System,
                processes,
                frames,
                historyProcesses,
                waitChains,
                leakHints,
                historyAvailable);
            DiagnosisReport report = _engine.Analyze(input);
            Volatile.Write(ref _latest, report);
            return report;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<ProcessKey, WaitChainResult>?> ProbeWaitChainsAsync(
        List<ProcessRow> processes,
        ProcessKey? focusProcess,
        CancellationToken cancellationToken)
    {
        var candidates = new List<ProcessKey>();
        if (focusProcess is { } focus)
        {
            candidates.Add(focus);
        }
        else
        {
            for (int i = 0; i < processes.Count && candidates.Count < 2; i++)
            {
                ProcessRow row = processes[i];
                if (row.IsSuspended || row.Flags.HasFlag(ProcessFlags.Frozen))
                {
                    candidates.Add(row.Key);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        Dictionary<ProcessKey, WaitChainResult>? results = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(400));
                Result<WaitChainResult> result = await _waitChainProbe!.QueryAsync(candidates[i], 0, timeout.Token).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    (results ??= [])[candidates[i]] = result.Value;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Wait chain probe timed out; diagnosis continues without it.
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                // Probe failure is non-fatal for diagnosis.
            }
        }

        return results;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}
