using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Identifies whether the history page is reading local live history or a read-only imported copy.</summary>
public sealed record HistoryViewSource(
    bool IsImported,
    string? FileName,
    string? DatabasePath,
    long? EarliestUnixMs,
    long? LatestUnixMs)
{
    public static HistoryViewSource Live { get; } = new(false, null, null, null, null);
}

public sealed partial class AppModel
{
    private int _historyLoadInFlight;
    private int _historyReloadPending;
    private readonly Lock _historyLoadGate = new();
    private Task _historyLoadTask = Task.CompletedTask;
    private IHistoryService? _importedHistory;
    private int _diagnosisInFlight;
    private long _lastHistoryRefreshMs;
    private long _lastDiagnosisRefreshMs;
    private int _startupImpactInFlight;

    private static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static (long From, long To) ResolveHistoryRange(HistoryRangePreset preset, long anchor) => preset switch
    {
        HistoryRangePreset.Hour1 => (anchor - 3_600_000L, anchor + 1000),
        HistoryRangePreset.Day7 => (anchor - (7 * 86_400_000L), anchor + 1000),
        _ => (anchor - 86_400_000L, anchor + 1000),
    };

    private IHistoryService? ActiveHistory => _importedHistory ?? Runtime.History;

    private long _historyLoadGeneration;
    private long _historyReplayGeneration;

    /// <summary>
    /// Runs an arbitrary IHistoryService call on the dedicated request worker pool so blocking
    /// implementations (synchronous SQLite, fakes, .wtrace export/import) never stop the UI thread.
    /// </summary>
    private static Task<T> RunHistoryRequestAsync<T>(Func<ValueTask<T>> action, CancellationToken cancellationToken = default) =>
        DedicatedAsync.RunAsync(WorkDomain.HistoryRequest, () => action().AsTask().GetAwaiter().GetResult(), cancellationToken);

    private long ResolveHistoryAnchor(long now) =>
        HistorySourceState.Value.IsImported && HistorySourceState.Value.LatestUnixMs is { } latest && latest > 0
            ? latest
            : now;

    public (long From, long To) GetHistoryRangeBounds(HistoryRangePreset preset) =>
        ResolveHistoryRange(preset, ResolveHistoryAnchor(NowUnixMs()));

    /// <summary>Called when the background history store finishes opening after startup.</summary>
    public void OnHistoryServiceReady()
    {
        if (Ui.Peek().Page == AppPage.History)
        {
            _ = LoadHistoryAsync();
        }
    }

    private Task LoadHistoryOnActivateAsync()
    {
        if (_importedHistory is not null && HistoryStatusState.Value.LatestUnixMs is not null && HistoryFrames.Value.Count > 0)
        {
            // Imported read-only copies never change; activating the page must not re-query them
            // unless their page state was released after leaving the history page.
            return Task.CompletedTask;
        }

        if (HistoryFrames.Value.Count > 0
            && HistoryStatusState.Value.LatestUnixMs is not null
            && Environment.TickCount64 - Volatile.Read(ref _lastHistoryRefreshMs) < 10_000)
        {
            return Task.CompletedTask;
        }

        return LoadHistoryAsync();
    }

    /// <summary>
    /// Releases page-exclusive history payloads after leaving the history page. The small
    /// Top-processes/events projections stay cached because the command palette consumes them;
    /// all chart/compare/sparkline/replay buffers are dropped and any in-flight load is invalidated.
    /// </summary>
    public void ReleaseHistoryPageState()
    {
        Interlocked.Increment(ref _historyLoadGeneration);
        InvalidateHistoryReplay();
        lock (_historyLoadGate)
        {
            _historyReloadPending = 0;
        }

        HistoryFrames.Value = Array.Empty<HistoryFramePoint>();
        HistoryCompareFrames.Value = Array.Empty<HistoryFramePoint>();
        HistoryTopSparklines.Value = new Dictionary<string, IReadOnlyList<double?>>(StringComparer.Ordinal);
        HistoryReplayFrame.Value = null;
        HistoryReplayProcesses.Value = Array.Empty<HistoryProcessAggregate>();
        HistoryLoading.Value = false;
        HistoryError.Value = null;
        Volatile.Write(ref _lastHistoryRefreshMs, 0);
    }

    public void SetHistoryRange(HistoryRangePreset preset)
    {
        InvalidateHistoryReplay();
        UpdateUi(s => s with { HistoryRange = preset, HistoryReplayAtUnixMs = null });
        _ = LoadHistoryAsync();
    }

    public void SetHistoryMetric(HistoryMetricKind metric) =>
        UpdateUi(s => s with { HistoryMetric = metric });

    public void SetHistorySearch(string search) => UpdateUi(s => s with { HistorySearch = search ?? string.Empty });

    public void ToggleHistoryCompare()
    {
        UpdateUi(s => s with { HistoryCompare = !s.HistoryCompare });
        _ = LoadHistoryAsync();
    }

    public void ToggleHistoryWatchedOnly()
    {
        UpdateUi(s => s with { HistoryWatchedOnly = !s.HistoryWatchedOnly });
        _ = LoadHistoryAsync();
    }

    public void CloseHistoryReplay()
    {
        InvalidateHistoryReplay();
        UpdateUi(s => s with { HistoryReplayAtUnixMs = null });
    }

    private void InvalidateHistoryReplay()
    {
        Interlocked.Increment(ref _historyReplayGeneration);
        HistoryReplayFrame.Value = null;
        HistoryReplayProcesses.Value = Array.Empty<HistoryProcessAggregate>();
    }

    public Task LoadHistoryAsync()
    {
        IHistoryService? history = ActiveHistory;
        if (history is null)
        {
            HistoryError.Value = "当前环境不支持本地历史";
            return Task.CompletedTask;
        }

        lock (_historyLoadGate)
        {
            if (_historyLoadInFlight == 1)
            {
                _historyReloadPending = 1;
                // Invalidate the in-flight request immediately so its results are discarded even
                // before the queued reload actually starts.
                Interlocked.Increment(ref _historyLoadGeneration);
                return _historyLoadTask;
            }

            _historyLoadInFlight = 1;
            _historyLoadTask = LoadHistoryWorkerAsync(history);
            return _historyLoadTask;
        }
    }

    private async Task LoadHistoryWorkerAsync(IHistoryService history)
    {
        long generation = Interlocked.Increment(ref _historyLoadGeneration);
        Volatile.Write(ref _lastHistoryRefreshMs, Environment.TickCount64);
        UiState ui = Ui.Peek();
        long now = NowUnixMs();
        (long from, long to) = ResolveHistoryRange(ui.HistoryRange, ResolveHistoryAnchor(now));
        try
        {
            HistoryLoading.Value = true;
            await LoadHistoryCoreAsync(history, ui, from, to, generation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsCurrentHistoryLoad(generation, history))
            {
                HistoryError.Value = "读取历史失败";
            }
        }
        finally
        {
            if (IsCurrentHistoryLoad(generation, history))
            {
                HistoryLoading.Value = false;
            }

            bool reloadPending;
            lock (_historyLoadGate)
            {
                _historyLoadInFlight = 0;
                _historyLoadTask = Task.CompletedTask;
                reloadPending = Interlocked.Exchange(ref _historyReloadPending, 0) == 1;
            }

            if (reloadPending)
            {
                _ = LoadHistoryAsync();
            }
        }
    }

    private bool IsCurrentHistoryLoad(long generation, IHistoryService history) =>
        generation == Interlocked.Read(ref _historyLoadGeneration)
        && ReferenceEquals(history, ActiveHistory);

    private async Task LoadHistoryCoreAsync(IHistoryService history, UiState ui, long from, long to, long generation)
    {
        // All page queries (status/frames/processes/events/compare/sparkline batch) are launched
        // and awaited inside one history-request worker task; the SQLite store still runs reads on
        // its own HistoryRead pool so the page still gets concurrent native IO with a single UI
        // request ticket and one atomic commit point.
        IReadOnlyList<HistoryWatchEntry> watchedEntries = history.WatchedProcesses;
        ProcessKey[] focusKeys = new ProcessKey[watchedEntries.Count];
        for (int i = 0; i < watchedEntries.Count; i++)
        {
            focusKeys[i] = watchedEntries[i].Key;
        }

        HistoryPageLoadResult load = await DedicatedAsync.RunAsync(
            WorkDomain.HistoryRequest,
            () => QueryHistoryPage(history, ui, from, to, focusKeys)).ConfigureAwait(false);
        if (!IsCurrentHistoryLoad(generation, history))
        {
            // A newer range/page/source request superseded this load; discard stale results.
            return;
        }

        HistoryStatus status = load.Status;
        HistoryStatusState.Value = status;
        HistoryViewSource currentSource = HistorySourceState.Value;
        if (currentSource.IsImported
            && (currentSource.EarliestUnixMs != status.EarliestUnixMs || currentSource.LatestUnixMs != status.LatestUnixMs))
        {
            HistorySourceState.Value = currentSource with
            {
                EarliestUnixMs = status.EarliestUnixMs,
                LatestUnixMs = status.LatestUnixMs,
            };
        }

        if (load.Frames.IsSuccess)
        {
            HistoryFrames.Value = load.Frames.Value;
        }
        else
        {
            HistoryFrames.Value = Array.Empty<HistoryFramePoint>();
            HistoryError.Value = load.Frames.Error?.Message ?? "读取历史帧失败";
        }

        HistoryTopProcesses.Value = load.Processes;
        HistoryEvents.Value = load.Events;
        HistoryTopSparklines.Value = load.Sparklines;
        HistoryCompareFrames.Value = load.CompareFrames;
        if (load.Frames.IsSuccess)
        {
            HistoryError.Value = null;
        }
    }

    private static HistoryPageLoadResult QueryHistoryPage(
        IHistoryService history,
        UiState ui,
        long from,
        long to,
        ProcessKey[] focusKeys)
    {
        Task<HistoryStatus> statusTask = history.GetStatusAsync().AsTask();
        Task<Result<IReadOnlyList<HistoryFramePoint>>> framesTask = history.QueryFramesAsync(
            new HistoryFrameQuery(from, to, 240)).AsTask();
        Task<Result<IReadOnlyList<HistoryProcessAggregate>>> processesTask = history.QueryProcessesAsync(
            new HistoryProcessQuery(from, to, 20, focusKeys.Length > 0 ? focusKeys : null)).AsTask();
        Task<Result<IReadOnlyList<HistoryEvent>>> eventsTask = history.QueryEventsAsync(
            new HistoryEventQuery(from, to, 200)).AsTask();
        Task<Result<IReadOnlyList<HistoryFramePoint>>>? compareTask = null;
        if (ui.HistoryCompare)
        {
            long span = to - from;
            compareTask = history.QueryFramesAsync(new HistoryFrameQuery(from - span, from, 240)).AsTask();
        }

        var wait = new List<Task>(6) { statusTask, framesTask, processesTask, eventsTask };
        if (compareTask is not null)
        {
            wait.Add(compareTask);
        }

        Task.WhenAll(wait).GetAwaiter().GetResult();
        HistoryStatus status = statusTask.Result;
        Result<IReadOnlyList<HistoryProcessAggregate>> processesResult = processesTask.Result;
        IReadOnlyList<HistoryProcessAggregate> processes = processesResult.IsSuccess
            ? processesResult.Value
            : Array.Empty<HistoryProcessAggregate>();
        if (ui.HistoryWatchedOnly)
        {
            var watchedKeys = new HashSet<ProcessKey>(focusKeys);
            var filtered = new List<HistoryProcessAggregate>(processes.Count);
            for (int i = 0; i < processes.Count; i++)
            {
                if (watchedKeys.Contains(processes[i].Key))
                {
                    filtered.Add(processes[i]);
                }
            }

            processes = filtered;
        }

        var sparklines = new Dictionary<string, IReadOnlyList<double?>>(StringComparer.Ordinal);
        int sparkCount = Math.Min(processes.Count, 12);
        if (sparkCount > 0)
        {
            long sparkFrom = ui.HistoryRange == HistoryRangePreset.Day7 ? to - (2 * 86_400_000L) : from;
            ProcessKey[] sparkKeys = new ProcessKey[sparkCount];
            for (int i = 0; i < sparkCount; i++)
            {
                sparkKeys[i] = processes[i].Key;
            }

            Result<IReadOnlyDictionary<ProcessKey, IReadOnlyList<HistoryProcessSample>>> batchResult = history
                .QueryProcessSamplesBatchAsync(new HistoryProcessSamplesBatchQuery(sparkKeys, sparkFrom, to, 120))
                .AsTask()
                .GetAwaiter()
                .GetResult();
            if (batchResult.IsSuccess)
            {
                foreach ((ProcessKey key, IReadOnlyList<HistoryProcessSample> list) in batchResult.Value)
                {
                    if (list.Count == 0)
                    {
                        continue;
                    }

                    var series = new double?[list.Count];
                    for (int i = 0; i < list.Count; i++)
                    {
                        series[i] = list[i].CpuPercent;
                    }

                    sparklines[key.ToString()] = series;
                }
            }
        }

        IReadOnlyList<HistoryFramePoint> compareFrames = compareTask is not null && compareTask.Result.IsSuccess
            ? compareTask.Result.Value
            : Array.Empty<HistoryFramePoint>();
        Result<IReadOnlyList<HistoryEvent>> eventsResult = eventsTask.Result;
        return new HistoryPageLoadResult(
            status,
            framesTask.Result,
            processes,
            eventsResult.IsSuccess ? eventsResult.Value : Array.Empty<HistoryEvent>(),
            sparklines,
            compareFrames);
    }

    private sealed record HistoryPageLoadResult(
        HistoryStatus Status,
        Result<IReadOnlyList<HistoryFramePoint>> Frames,
        IReadOnlyList<HistoryProcessAggregate> Processes,
        IReadOnlyList<HistoryEvent> Events,
        IReadOnlyDictionary<string, IReadOnlyList<double?>> Sparklines,
        IReadOnlyList<HistoryFramePoint> CompareFrames);

    public async Task ReplayHistoryAsync(long timestampUnixMs)
    {
        IHistoryService? history = ActiveHistory;
        if (history is null)
        {
            return;
        }

        long replayGeneration = Interlocked.Increment(ref _historyReplayGeneration);
        long sourceGeneration = Interlocked.Read(ref _historyLoadGeneration);
        var context = new RequestContext(replayGeneration, sourceGeneration, null, CancellationToken.None);
        HistoryReplayFrame.Value = null;
        HistoryReplayProcesses.Value = Array.Empty<HistoryProcessAggregate>();
        UpdateUi(s => s with { Page = AppPage.History, HistoryReplayAtUnixMs = timestampUnixMs });
        Settings.ProcessTable.SelectedPage = AppPage.History;
        Result<IReadOnlyList<HistoryFramePoint>> frames = await RunHistoryRequestAsync(
            () => history.QueryFramesAsync(new HistoryFrameQuery(timestampUnixMs - 60_000, timestampUnixMs + 60_000, 24))).ConfigureAwait(false);
        if (!IsCurrentReplay(context, sourceGeneration, history))
        {
            return;
        }

        HistoryFramePoint? nearest = null;
        if (frames.IsSuccess)
        {
            for (int i = 0; i < frames.Value.Count; i++)
            {
                HistoryFramePoint frame = frames.Value[i];
                if (nearest is null || Math.Abs(frame.TimestampUnixMs - timestampUnixMs) < Math.Abs(nearest.TimestampUnixMs - timestampUnixMs))
                {
                    nearest = frame;
                }
            }
        }

        HistoryReplayFrame.Value = nearest;
        Result<IReadOnlyList<HistoryProcessAggregate>> processes = await RunHistoryRequestAsync(
            () => history.QueryProcessesAsync(new HistoryProcessQuery(timestampUnixMs - 60_000, timestampUnixMs + 60_000, 10))).ConfigureAwait(false);
        if (!IsCurrentReplay(context, sourceGeneration, history))
        {
            return;
        }

        HistoryReplayProcesses.Value = processes.IsSuccess ? processes.Value : Array.Empty<HistoryProcessAggregate>();
        ShowToast("已回放到 " + FormatHistoryTime(timestampUnixMs) + "：图表标记与 Top 进程已同步", NoticeKind.Info);
    }

    private bool IsCurrentReplay(RequestContext context, long sourceGeneration, IHistoryService history) =>
        context.IsCurrent(
            Interlocked.Read(ref _historyReplayGeneration),
            sourceGeneration)
        && ReferenceEquals(history, ActiveHistory)
        && Interlocked.Read(ref _historyLoadGeneration) == sourceGeneration;

    public static string FormatHistoryTime(long unixMs)
    {
        DateTimeOffset local = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        long now = NowUnixMs();
        bool sameYear = DateTimeOffset.Now.Year == local.Year;
        return sameYear
            ? local.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public async Task ExportHistoryAsync(long? fromUnixMs = null, long? toUnixMs = null)
    {
        IHistoryService? history = ActiveHistory;
        if (history is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        string? root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(root))
        {
            root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        string directory = Path.Combine(root, "WinTask", "exports");
        string path = await DedicatedAsync.RunAsync(
            WorkDomain.HistoryRequest,
            () =>
            {
                Directory.CreateDirectory(directory);
                return Path.Combine(
                    directory,
                    "history-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".wtrace");
            }).ConfigureAwait(false);
        Result<HistoryExportResult> result = await RunHistoryRequestAsync(
            () => history.ExportWtTraceAsync(new HistoryExportRequest(path, fromUnixMs, toUnixMs, RedactSensitive: true, Overwrite: false))).ConfigureAwait(false);
        string? exportedPath = result.IsSuccess ? result.Value.OutputPath : null;
        if (result.IsSuccess && result.Value.Success && !string.IsNullOrWhiteSpace(exportedPath))
        {
            ShowToast(
                "已导出 .wtrace（默认脱敏）：" + exportedPath,
                NoticeKind.Success,
                new NoticeAction("打开所在文件夹", () => RevealHistoryFileAsync(exportedPath)));
        }
        else
        {
            ShowToast(result.Error?.Message ?? result.Value?.Error ?? "导出历史失败", NoticeKind.Error);
        }
    }

    public async Task ImportHistoryAsync()
    {
        IHistoryService? history = Runtime.History;
        if (history is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        string? path = PickPathAsync is null ? null : await PickPathAsync(false).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Result<HistoryImportResult> result = await RunHistoryRequestAsync(
            () => history.ImportWtTraceAsync(new HistoryImportRequest(path))).ConfigureAwait(false);
        string? importedPath = result.IsSuccess ? result.Value.DatabasePath : null;
        if (result.IsSuccess && result.Value.Success && !string.IsNullOrWhiteSpace(importedPath))
        {
            bool switched = await SwitchToImportedHistoryAsync(importedPath).ConfigureAwait(false);
            ShowToast(
                string.Create(CultureInfo.InvariantCulture, $"{(switched ? "已导入并切换到只读副本" : "已导入只读副本")}（{result.Value.FramesImported} 帧，{result.Value.SamplesImported} 进程样本）：{importedPath}"),
                switched ? NoticeKind.Success : NoticeKind.Warning,
                new NoticeAction("打开所在文件夹", () => RevealHistoryFileAsync(importedPath)));
        }
        else
        {
            ShowToast(result.Error?.Message ?? result.Value?.Error ?? "导入 .wtrace 失败", NoticeKind.Error);
        }
    }

    private async Task<bool> SwitchToImportedHistoryAsync(string dbPath)
    {
        if (Runtime.OpenHistoryCopy is null)
        {
            ShowToast("当前环境不支持查看导入的历史副本", NoticeKind.Warning);
            return false;
        }

        Result<IHistoryService> opened = await Runtime.OpenHistoryCopy(dbPath).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            ShowToast(opened.Error?.Message ?? "无法打开导入的历史副本", NoticeKind.Error);
            return false;
        }

        IHistoryService? previous = _importedHistory;
        _importedHistory = opened.Value;
        InvalidateHistoryReplay();
        Interlocked.Increment(ref _historyLoadGeneration);
        HistoryStatus status = await RunHistoryRequestAsync(() => opened.Value.GetStatusAsync()).ConfigureAwait(false);
        long? earliest = status.EarliestUnixMs;
        long? latest = status.LatestUnixMs;
        HistorySourceState.Value = new HistoryViewSource(true, Path.GetFileName(dbPath), dbPath, earliest, latest);
        HistoryRangePreset range = earliest is { } from && latest is { } to && to > from
            ? (to - from <= 3_600_000L ? HistoryRangePreset.Hour1 : to - from <= 86_400_000L ? HistoryRangePreset.Hour24 : HistoryRangePreset.Day7)
            : HistoryRangePreset.Hour24;
        CloseSettings();
        UpdateUi(s => s with { Page = AppPage.History, HistoryRange = range, HistoryReplayAtUnixMs = null, HistorySearch = string.Empty });
        Settings.ProcessTable.SelectedPage = AppPage.History;
        await LoadHistoryAsync().ConfigureAwait(false);
        if (previous is IAsyncDisposable disposable)
        {
            try
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Disposing the previous read-only copy is best-effort.
            }
        }

        return true;
    }

    /// <summary>Closes the imported copy and returns to local live history at the current time.</summary>
    public async Task ReturnToLiveHistoryAsync()
    {
        IHistoryService? previous = _importedHistory;
        if (previous is null)
        {
            UpdateUi(s => s with { HistoryReplayAtUnixMs = null });
            await LoadHistoryAsync().ConfigureAwait(false);
            return;
        }

        _importedHistory = null;
        InvalidateHistoryReplay();
        Interlocked.Increment(ref _historyLoadGeneration);
        HistorySourceState.Value = HistoryViewSource.Live;
        UpdateUi(s => s with { HistoryReplayAtUnixMs = null });
        await LoadHistoryAsync().ConfigureAwait(false);
        if (previous is IAsyncDisposable disposable)
        {
            try
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Best-effort cleanup.
            }
        }
    }

    /// <summary>Clears replay/import view, then refreshes local history anchored to the latest data.</summary>
    public async Task TrackLatestHistoryAsync()
    {
        if (_importedHistory is not null)
        {
            await ReturnToLiveHistoryAsync().ConfigureAwait(false);
            ShowToast("已恢复追踪本机实时历史", NoticeKind.Info);
            return;
        }

        InvalidateHistoryReplay();
        UpdateUi(s => s with { HistoryReplayAtUnixMs = null });
        await LoadHistoryAsync().ConfigureAwait(false);
        ShowToast("已追踪最新历史", NoticeKind.Info);
    }

    private async Task RevealHistoryFileAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !await DedicatedAsync.RunAsync(WorkDomain.HistoryRequest, () => File.Exists(path)).ConfigureAwait(false))
        {
            ShowToast("找不到文件", NoticeKind.Warning);
            return;
        }

        CommandOutcome outcome = await Runtime.Actions.ExecuteAsync(new ProcessCommand
        {
            Kind = ProcessCommandKind.OpenFileLocation,
            ExecutablePath = path,
        }).ConfigureAwait(false);
        if (!outcome.Success)
        {
            ShowToast(outcome.Message ?? "无法打开所在文件夹", NoticeKind.Warning);
        }
    }

    public void RequestClearHistory()
    {
        if (_importedHistory is not null)
        {
            ShowToast("导入副本为只读；请先点击“返回实时历史”再管理本机历史", NoticeKind.Warning);
            return;
        }

        if (Runtime.History is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        ConfirmAction(
            "清除全部历史",
            "将删除本机保存的所有历史帧、进程样本、进程生命周期和事件。此操作不可撤销。",
            "清除",
            true,
            async () =>
            {
                Result<HistoryDeleteResult> result = await RunHistoryRequestAsync(() => Runtime.History.DeleteAllAsync()).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    ShowToast("已清除本地历史", NoticeKind.Success);
                    await LoadHistoryAsync().ConfigureAwait(false);
                }
                else
                {
                    ShowToast(result.Error?.Message ?? "清除历史失败", NoticeKind.Error);
                }
            });
    }

    public void RequestDeleteProcessHistory(ProcessKey key, string name)
    {
        if (_importedHistory is not null)
        {
            ShowToast("导入副本为只读；请先点击“返回实时历史”再管理本机历史", NoticeKind.Warning);
            return;
        }

        if (Runtime.History is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        ConfirmAction(
            "删除进程历史",
            "将删除 " + name + " 的历史样本、生命周期记录与相关事件。此操作不可撤销。",
            "删除",
            true,
            async () =>
            {
                Result<int> result = await RunHistoryRequestAsync(() => Runtime.History.DeleteProcessAsync(key)).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    ShowToast("已删除 " + name + " 的历史（" + result.Value.ToString(CultureInfo.InvariantCulture) + " 条）", NoticeKind.Success);
                    await LoadHistoryAsync().ConfigureAwait(false);
                }
                else
                {
                    ShowToast(result.Error?.Message ?? "删除进程历史失败", NoticeKind.Error);
                }
            });
    }

    public async Task RunHistoryRetentionAsync()
    {
        if (_importedHistory is not null)
        {
            ShowToast("导入副本为只读；请先点击“返回实时历史”再执行清理", NoticeKind.Warning);
            return;
        }

        if (Runtime.History is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        Result<HistoryRetentionResult> result = await RunHistoryRequestAsync(() => Runtime.History.RunRetentionAsync()).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            ShowToast(
                string.Create(CultureInfo.InvariantCulture, $"已执行清理与聚合：删除 {result.Value.DeletedFrames} 帧，聚合 {result.Value.AggregatedFrames} 分钟帧"),
                NoticeKind.Success);
            await LoadHistoryAsync().ConfigureAwait(false);
        }
        else
        {
            ShowToast(result.Error?.Message ?? "执行历史清理失败", NoticeKind.Error);
        }
    }

    public async Task ToggleWatchProcessAsync(ProcessKey key, string name)
    {
        IHistoryService? history = Runtime.History;
        if (history is null)
        {
            ShowToast("本地历史未启用", NoticeKind.Warning);
            return;
        }

        bool watched = history.WatchedProcesses.Any(w => w.Key == key);
        if (watched)
        {
            await RunHistoryRequestAsync(() => history.UnwatchProcessAsync(key)).ConfigureAwait(false);
            ShowToast("已取消观察 " + name, NoticeKind.Info);
        }
        else
        {
            Result<bool> result = await RunHistoryRequestAsync(() => history.WatchProcessAsync(key, name)).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                ShowToast(result.Error?.Message ?? "无法观察该进程", NoticeKind.Warning);
                return;
            }

            ShowToast("已加入观察列表：" + name + "（跨启动持续记录，容量有界）", NoticeKind.Success);
        }

        _ = SaveSettingsAsync();
        await LoadHistoryAsync().ConfigureAwait(false);
    }

    public void OpenHistoricalProcess(ProcessKey key, string? name = null)
    {
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        ProcessRowView? match = null;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Key.Equals(key))
            {
                match = rows[i];
                break;
            }
        }

        if (match is null)
        {
            ShowToast("该进程已不在当前快照中，无法打开实时详情", NoticeKind.Info);
            return;
        }

        ProcessRowView row = match.Value;
        NavigateToProcess(key, key.Pid, name ?? row.Name);
        OpenDetail(row);
    }

    // ---- Why Slow diagnosis ----

    public async Task LoadDiagnosisAsync(bool force = false)
    {
        IDiagnosisService? diagnosis = Runtime.Diagnosis;
        if (diagnosis is null)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (!force && now - Volatile.Read(ref _lastDiagnosisRefreshMs) < 5_000)
        {
            return;
        }

        if (Interlocked.Exchange(ref _diagnosisInFlight, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _lastDiagnosisRefreshMs, now);
        try
        {
            DiagnosisReport report = await diagnosis.AnalyzeAsync().ConfigureAwait(false);
            RecordDiagnosisReport(report);
            DiagnosisState.Value = report;
            if (diagnosis is DiagnosisService concrete)
            {
                LeakHints.Value = concrete.LatestLeakHints;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Diagnosis is best-effort; failures never break the UI.
        }
        finally
        {
            Interlocked.Exchange(ref _diagnosisInFlight, 0);
        }
    }

    public void DismissDiagnosis(string ruleId) =>
        UpdateUi(s =>
        {
            var dismissed = new HashSet<string>(s.DismissedDiagnosisRules, StringComparer.Ordinal) { ruleId };
            return s with { DismissedDiagnosisRules = dismissed };
        });

    public void SetDiagnosisBannersEnabled(bool enabled) =>
        UpdateSettings(s => s.Diagnosis.ShowBanners = enabled);

    public void OpenWarningCenter() => OpenSettings("alerts");

    public void ToggleSettingsWarningHistory()
    {
        bool expand = !Ui.Peek().SettingsWarningHistoryExpanded;
        if (expand)
        {
            WarningHistoryEntry[] latest;
            lock (_warningHistoryGate)
            {
                List<WarningHistoryEntry> source = Settings.Diagnosis.History;
                int count = Math.Min(source.Count, DiagnosisSettings.MaxHistoryEntries);
                latest = new WarningHistoryEntry[count];
                for (int i = 0; i < count; i++)
                {
                    latest[i] = source[i];
                }
            }

            WarningHistory.Value = latest;
        }

        UpdateUi(s => s with { SettingsWarningHistoryExpanded = expand });
    }

    public void ClearWarningHistory()
    {
        lock (_warningHistoryGate)
        {
            Settings.Diagnosis.History.Clear();
            WarningHistory.Value = Array.Empty<WarningHistoryEntry>();
        }

        _ = SaveSettingsAsync();
    }

    public void OpenWarningHistoryEntry(WarningHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        CloseSettings();
        if (entry.ProcessKey is { } key && !key.IsEmpty)
        {
            OpenHistoricalProcess(key, entry.ProcessName);
            return;
        }

        if (entry.ReplayUnixMs is { } replay)
        {
            SetPage(AppPage.History);
            _ = ReplayHistoryAsync(replay);
            return;
        }

        if (entry.Metric is { } metric)
        {
            SetHistoryMetric(metric);
            SetPage(AppPage.Performance);
            return;
        }

        switch (entry.TargetPage)
        {
            case "performance":
                SetPage(AppPage.Performance);
                break;
            case "services":
                SetPage(AppPage.Services);
                break;
            case "startup":
                SetPage(AppPage.Startup);
                break;
            case "history":
                SetPage(AppPage.History);
                break;
        }
    }

    private void RecordDiagnosisReport(DiagnosisReport report)
    {
        var added = new List<WarningHistoryEntry>();
        lock (_warningHistoryGate)
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.Diagnoses.Count; i++)
            {
                Diagnosis diagnosis = report.Diagnoses[i];
                if (string.IsNullOrWhiteSpace(diagnosis.RuleId))
                {
                    continue;
                }

                current.Add(diagnosis.RuleId);
                if (!_activeDiagnosisRules.Contains(diagnosis.RuleId))
                {
                    added.Add(CreateDiagnosisWarning(diagnosis, report.TimestampUnixMs));
                }
            }

            _activeDiagnosisRules.Clear();
            foreach (string ruleId in current)
            {
                _activeDiagnosisRules.Add(ruleId);
            }

            if (added.Count > 0)
            {
                List<WarningHistoryEntry> history = Settings.Diagnosis.History;
                history.InsertRange(0, added);
                if (history.Count > DiagnosisSettings.MaxHistoryEntries)
                {
                    history.RemoveRange(DiagnosisSettings.MaxHistoryEntries, history.Count - DiagnosisSettings.MaxHistoryEntries);
                }

                WarningHistory.Value = history.ToArray();
            }
        }

        if (added.Count > 0)
        {
            _ = SaveSettingsAsync();
        }
    }

    private static WarningHistoryEntry CreateDiagnosisWarning(Diagnosis diagnosis, long timestampUnixMs)
    {
        ProcessKey? processKey = null;
        string? processName = null;
        long? replayUnixMs = null;
        HistoryMetricKind? metric = null;
        string? targetPage = null;
        if (diagnosis.Evidence is { Count: > 0 } evidence)
        {
            for (int i = 0; i < evidence.Count; i++)
            {
                DiagnosisEvidence item = evidence[i];
                if (processKey is null && item.ProcessKey is { } key && !key.IsEmpty)
                {
                    processKey = key;
                    processName = item.ProcessName;
                }

                if (replayUnixMs is null && item.TimestampUnixMs is { } ts && ts > 0)
                {
                    replayUnixMs = ts;
                }

                if (metric is null && item.Metric is { } evidenceMetric)
                {
                    metric = evidenceMetric;
                }
            }
        }

        if (diagnosis.Actions is { Count: > 0 } actions)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                SuggestedAction action = actions[i];
                switch (action.Kind)
                {
                    case DiagnosisActionKind.OpenProcess:
                    case DiagnosisActionKind.ShowWaitChain:
                        if (processKey is null && action.ProcessKey is { } actionKey && !actionKey.IsEmpty)
                        {
                            processKey = actionKey;
                        }

                        break;
                    case DiagnosisActionKind.OpenHistoryMoment:
                        if (replayUnixMs is null && action.TimestampUnixMs is { } actionTs && actionTs > 0)
                        {
                            replayUnixMs = actionTs;
                        }

                        break;
                    case DiagnosisActionKind.OpenPerformance:
                        targetPage ??= "performance";
                        break;
                    case DiagnosisActionKind.OpenServices:
                        targetPage ??= "services";
                        break;
                    case DiagnosisActionKind.OpenStartup:
                        targetPage ??= "startup";
                        break;
                }
            }
        }

        string severity = diagnosis.Severity switch
        {
            DiagnosisSeverity.Critical => "critical",
            DiagnosisSeverity.Warning => "warning",
            _ => "info",
        };
        return new WarningHistoryEntry(
            timestampUnixMs > 0 ? timestampUnixMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "diagnosis",
            severity,
            diagnosis.Title,
            diagnosis.Summary,
            diagnosis.RuleId,
            processKey,
            processName,
            replayUnixMs,
            metric,
            targetPage);
    }

    private void AppendWarningHistory(WarningHistoryEntry entry)
    {
        lock (_warningHistoryGate)
        {
            List<WarningHistoryEntry> history = Settings.Diagnosis.History;
            if (history.Count > 0
                && history[0].Source == "toast"
                && history[0].Title == entry.Title
                && history[0].Summary == entry.Summary
                && entry.TimestampUnixMs - history[0].TimestampUnixMs < 2000)
            {
                return;
            }

            history.Insert(0, entry);
            if (history.Count > DiagnosisSettings.MaxHistoryEntries)
            {
                history.RemoveRange(DiagnosisSettings.MaxHistoryEntries, history.Count - DiagnosisSettings.MaxHistoryEntries);
            }

            WarningHistory.Value = history.ToArray();
        }

        _ = SaveSettingsAsync();
    }

    public void ExecuteDiagnosisAction(SuggestedAction action)
    {
        switch (action.Kind)
        {
            case DiagnosisActionKind.OpenProcess:
                if (action.ProcessKey is { } key)
                {
                    OpenHistoricalProcess(key);
                }

                break;
            case DiagnosisActionKind.OpenHistoryMoment:
                SetPage(AppPage.History);
                if (action.TimestampUnixMs is { } timestamp)
                {
                    _ = ReplayHistoryAsync(timestamp);
                }

                break;
            case DiagnosisActionKind.OpenPerformance:
                SetPage(AppPage.Performance);
                break;
            case DiagnosisActionKind.OpenServices:
                SetPage(AppPage.Services);
                break;
            case DiagnosisActionKind.OpenStartup:
                SetPage(AppPage.Startup);
                break;
            case DiagnosisActionKind.ShowWaitChain:
                if (action.ProcessKey is { } waitKey)
                {
                    OpenHistoricalProcess(waitKey);
                }

                break;
            case DiagnosisActionKind.CopySummary:
                if (action.Description is { Length: > 0 } text)
                {
                    _ = CopyTextAndToastAsync(text, "已复制诊断摘要");
                }

                break;
        }
    }

    // ---- detail sheet diagnostics: signature, hash, WCT, UAC virtualization ----

    public async Task LoadDetailSignatureAsync(ProcessKey key)
    {
        DetailSignature.Value = null;
        DetailSignatureError.Value = null;
        if (Runtime.Signatures is null)
        {
            DetailSignatureError.Value = "当前环境不支持签名与哈希读取";
            return;
        }

        long requestId = Interlocked.Increment(ref _detailSignatureQueryId);
        DetailSignatureLoading.Value = true;
        try
        {
            Result<SignatureInfo> result = await Runtime.Signatures.GetAsync(key).ConfigureAwait(false);
            if (Volatile.Read(ref _detailSignatureQueryId) != requestId
                || (Ui.Peek().DetailKey != key && Ui.Peek().AdvancedDiagnosticsKey != key.ToString()))
            {
                return;
            }

            if (result.IsSuccess)
            {
                DetailSignature.Value = result.Value;
            }
            else
            {
                DetailSignatureError.Value = result.Error?.Message ?? "无法读取签名与哈希";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Volatile.Read(ref _detailSignatureQueryId) == requestId)
            {
                DetailSignatureError.Value = "无法读取签名与哈希";
            }
        }
        finally
        {
            if (Volatile.Read(ref _detailSignatureQueryId) == requestId)
            {
                DetailSignatureLoading.Value = false;
            }
        }
    }

    public async Task LoadDetailWaitChainAsync(ProcessKey key)
    {
        DetailWaitChain.Value = null;
        DetailWaitChainError.Value = null;
        if (Runtime.WaitChain is null)
        {
            DetailWaitChainError.Value = "当前环境不支持等待链分析（WCT）";
            return;
        }

        long requestId = Interlocked.Increment(ref _detailWaitChainQueryId);
        DetailWaitChainLoading.Value = true;
        try
        {
            Result<WaitChainResult> result = await Runtime.WaitChain.QueryAsync(key).ConfigureAwait(false);
            if (Volatile.Read(ref _detailWaitChainQueryId) != requestId || Ui.Peek().DetailKey != key)
            {
                return;
            }

            if (result.IsSuccess)
            {
                DetailWaitChain.Value = result.Value;
            }
            else
            {
                DetailWaitChainError.Value = result.Error?.Message ?? "等待链查询失败";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Volatile.Read(ref _detailWaitChainQueryId) == requestId)
            {
                DetailWaitChainError.Value = "等待链查询失败";
            }
        }
        finally
        {
            if (Volatile.Read(ref _detailWaitChainQueryId) == requestId)
            {
                DetailWaitChainLoading.Value = false;
            }
        }
    }

    public async Task LoadDetailVirtualizationAsync(ProcessKey key)
    {
        DetailVirtualization.Value = null;
        DetailVirtualizationError.Value = null;
        if (Runtime.ProcessDiagnostics is null)
        {
            DetailVirtualizationError.Value = "当前环境不支持 UAC 虚拟化查询";
            return;
        }

        long requestId = Interlocked.Increment(ref _detailVirtualizationQueryId);
        DetailVirtualizationLoading.Value = true;
        try
        {
            Result<UacVirtualizationInfo> result = await Runtime.ProcessDiagnostics.QueryVirtualizationAsync(key).ConfigureAwait(false);
            if (Volatile.Read(ref _detailVirtualizationQueryId) != requestId || Ui.Peek().DetailKey != key)
            {
                return;
            }

            if (result.IsSuccess)
            {
                DetailVirtualization.Value = result.Value;
                DetailVirtualizationError.Value = result.Value.Supported ? null : result.Value.Error;
            }
            else
            {
                DetailVirtualizationError.Value = result.Error?.Message ?? "无法查询 UAC 虚拟化";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Volatile.Read(ref _detailVirtualizationQueryId) == requestId)
            {
                DetailVirtualizationError.Value = "无法查询 UAC 虚拟化";
            }
        }
        finally
        {
            if (Volatile.Read(ref _detailVirtualizationQueryId) == requestId)
            {
                DetailVirtualizationLoading.Value = false;
            }
        }
    }

    public void RequestCreateDump(ProcessKey key, string name)
    {
        if (Runtime.ProcessDiagnostics is null)
        {
            ShowToast("当前环境不支持创建进程转储", NoticeKind.Warning);
            return;
        }

        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents))
        {
            documents = Path.GetTempPath();
        }

        string directory = Path.Combine(documents, "WinTask", "dumps");
        string safeName = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        string path = Path.Combine(directory, safeName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".dmp");
        ConfirmAction(
            "创建进程转储",
            "将为 " + name + " 创建用户态转储文件：\n" + path + "\n转储可能包含进程内存中的敏感数据，仅保存到本机，不会自动上传；失败不会自动重试。",
            "创建转储",
            false,
            async () =>
            {
                try
                {
                    await DedicatedAsync.RunAsync(WorkDomain.ProcessDump, () => Directory.CreateDirectory(directory)).ConfigureAwait(false);
                    Result<ProcessDumpResult> result = await Runtime.ProcessDiagnostics.CreateDumpAsync(new ProcessDumpRequest(key, path)).ConfigureAwait(false);
                    if (result.IsSuccess && result.Value.Success)
                    {
                        ShowToast("已创建转储：" + result.Value.OutputPath + "（" + MetricFormatter.FormatBytes(result.Value.SizeBytes) + "）", NoticeKind.Success);
                    }
                    else
                    {
                        ShowToast(result.Error?.Message ?? result.Value?.ErrorMessage ?? "创建转储失败", NoticeKind.Error);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    ShowToast("创建转储失败", NoticeKind.Error);
                }
            });
    }

    public void RequestSetVirtualization(ProcessKey key, string name, bool enabled)
    {
        if (Runtime.ProcessDiagnostics is null)
        {
            ShowToast("当前环境不支持 UAC 虚拟化", NoticeKind.Warning);
            return;
        }

        ConfirmAction(
            enabled ? "启用 UAC 文件虚拟化" : "关闭 UAC 文件虚拟化",
            "将修改 " + name + " 的令牌虚拟化设置；需要管理员权限，失败时保持原状态。",
            enabled ? Loc.T("启用") : Loc.T("关闭", "toggle"),
            false,
            async () =>
            {
                CommandOutcome outcome = await Runtime.ProcessDiagnostics.SetVirtualizationAsync(key, enabled).ConfigureAwait(false);
                ShowToast(outcome.Success ? outcome.Message ?? "已更新 UAC 虚拟化" : outcome.Message ?? "切换 UAC 虚拟化失败", outcome.Success ? NoticeKind.Success : NoticeKind.Warning);
                await LoadDetailVirtualizationAsync(key).ConfigureAwait(false);
            });
    }

    // ---- startup impact ----

    private async Task LoadStartupAndImpactAsync()
    {
        await LoadStartupAsync().ConfigureAwait(false);
        await LoadStartupImpactAsync().ConfigureAwait(false);
    }

    public async Task LoadStartupImpactAsync()
    {
        if (Runtime.StartupImpact is null)
        {
            return;
        }

        if (Interlocked.Exchange(ref _startupImpactInFlight, 1) == 1)
        {
            return;
        }

        StartupImpactLoading.Value = true;
        try
        {
            Result<IReadOnlyList<StartupImpact>> result = await Runtime.StartupImpact.AnalyzeAsync().ConfigureAwait(false);
            if (result.IsSuccess)
            {
                StartupImpactState.Value = result.Value;
                StartupImpactError.Value = null;
            }
            else
            {
                StartupImpactError.Value = result.Error?.Message ?? "无法评估启动影响";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StartupImpactError.Value = "无法评估启动影响";
        }
        finally
        {
            StartupImpactLoading.Value = false;
            Interlocked.Exchange(ref _startupImpactInFlight, 0);
        }
    }

    // ---- basic rules ----

    public async Task LoadRulesAsync()
    {
        if (Runtime.Rules is null)
        {
            return;
        }

        await Runtime.Rules.LoadAsync().ConfigureAwait(false);
    }

    public async Task ApplyRulesAsync()
    {
        if (Runtime.Rules is null)
        {
            ShowToast("当前环境不支持持久规则", NoticeKind.Warning);
            return;
        }

        RuleRunSummary summary = await Runtime.Rules.ApplyToCurrentAsync().ConfigureAwait(false);
        RuleSummary.Value = summary;
        if (summary.IsRejected)
        {
            ShowToast(summary.Error ?? "规则执行被拒绝", NoticeKind.Warning);
            return;
        }

        ShowToast(
            string.Create(CultureInfo.InvariantCulture, $"规则已应用：匹配 {summary.Matched}，成功 {summary.Succeeded}，权限不足 {summary.AccessDenied}，失败 {summary.Failed}"),
            summary.Failed > 0 || summary.AccessDenied > 0 ? NoticeKind.Warning : NoticeKind.Success);
        if (summary.Succeeded > 0)
        {
            await LoadDiagnosisAsync(force: true).ConfigureAwait(false);
        }
    }

    public void RequestRollbackRules()
    {
        if (Runtime.Rules is null)
        {
            ShowToast("当前环境不支持持久规则", NoticeKind.Warning);
            return;
        }

        ConfirmAction("回滚上次规则应用", "将把上次成功应用过规则的进程恢复为应用前的优先级与效率模式状态。", "回滚", false, async () =>
        {
            Result<int> result = await Runtime.Rules.RollbackLastAsync().ConfigureAwait(false);
            ShowToast(result.IsSuccess ? "已回滚 " + result.Value.ToString(CultureInfo.InvariantCulture) + " 个进程" : result.Error?.Message ?? "回滚失败", result.IsSuccess ? NoticeKind.Success : NoticeKind.Error);
        });
    }

    public async Task SaveRuleAsync(ProcessRule rule)
    {
        if (Runtime.Rules is null)
        {
            ShowToast("当前环境不支持持久规则", NoticeKind.Warning);
            return;
        }

        Result<ProcessRule> result = await Runtime.Rules.UpsertAsync(rule).ConfigureAwait(false);
        ShowToast(result.IsSuccess ? "已保存规则" : result.Error?.Message ?? "保存规则失败", result.IsSuccess ? NoticeKind.Success : NoticeKind.Error);
    }

    public async Task DeleteRuleAsync(string id)
    {
        if (Runtime.Rules is null)
        {
            return;
        }

        if (await Runtime.Rules.DeleteAsync(id).ConfigureAwait(false))
        {
            ShowToast("已删除规则", NoticeKind.Info);
        }
    }

    public async Task ToggleRuleAsync(string id, bool enabled)
    {
        if (Runtime.Rules is null)
        {
            return;
        }

        Result<bool> result = await Runtime.Rules.SetEnabledAsync(id, enabled).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            ShowToast(result.Error?.Message ?? "更新规则失败", NoticeKind.Warning);
        }
    }

    public async Task<string?> ExportRulesAsync()
    {
        if (Runtime.Rules is null)
        {
            return null;
        }

        Result<string> result = await Runtime.Rules.ExportAsync().ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            ShowToast(result.Error?.Message ?? "导出规则失败", NoticeKind.Error);
            return null;
        }

        if (CopyTextAsync is not null)
        {
            await CopyTextAsync(result.Value).ConfigureAwait(false);
            ShowToast("规则 JSON 已复制到剪贴板", NoticeKind.Success);
        }

        return result.Value;
    }

    public async Task ImportRulesAsync(string json)
    {
        if (Runtime.Rules is null)
        {
            ShowToast("当前环境不支持持久规则", NoticeKind.Warning);
            return;
        }

        Result<IReadOnlyList<ProcessRule>> result = await Runtime.Rules.ImportAsync(json).ConfigureAwait(false);
        ShowToast(result.IsSuccess ? "已导入 " + result.Value.Count.ToString(CultureInfo.InvariantCulture) + " 条规则" : result.Error?.Message ?? "导入规则失败", result.IsSuccess ? NoticeKind.Success : NoticeKind.Error);
    }

    public void OpenRuleEditor() => UpdateUi(s => s with
    {
        RuleEditorOpen = true,
        RuleDraftName = string.Empty,
        RuleDraftPattern = string.Empty,
        RuleDraftMatchKind = RuleMatchKind.Name,
        RuleDraftActionKind = RuleActionKind.Priority,
        RuleDraftPriority = ProcessPriorityLevel.BelowNormal,
        RuleDraftEfficiencyEnabled = true,
    });

    public void CloseRuleEditor() => UpdateUi(s => s with { RuleEditorOpen = false });

    public void SetRuleDraftName(string value) => UpdateUi(s => s with { RuleDraftName = value ?? string.Empty });

    public void SetRuleDraftPattern(string value) => UpdateUi(s => s with { RuleDraftPattern = value ?? string.Empty });

    public void SetRuleDraftMatchKind(RuleMatchKind kind) => UpdateUi(s => s with { RuleDraftMatchKind = kind });

    public void SetRuleDraftActionKind(RuleActionKind kind) => UpdateUi(s => s with { RuleDraftActionKind = kind });

    public void SetRuleDraftPriority(ProcessPriorityLevel priority) => UpdateUi(s => s with { RuleDraftPriority = priority });

    public void SetRuleDraftEfficiencyEnabled(bool enabled) => UpdateUi(s => s with { RuleDraftEfficiencyEnabled = enabled });

    public async Task SaveRuleDraftAsync()
    {
        UiState ui = Ui.Peek();
        string pattern = ui.RuleDraftPattern.Trim();
        if (pattern.Length == 0)
        {
            ShowToast("请输入要匹配的进程名或路径", NoticeKind.Warning);
            return;
        }

        var rule = new ProcessRule(
            string.Empty,
            ui.RuleDraftName.Trim(),
            ui.RuleDraftMatchKind,
            pattern,
            ui.RuleDraftActionKind,
            ui.RuleDraftPriority,
            ui.RuleDraftEfficiencyEnabled,
            Enabled: true,
            CreatedUnixMs: 0);
        await SaveRuleAsync(rule).ConfigureAwait(false);
        CloseRuleEditor();
    }

    public async Task ImportRulesFromFileAsync()
    {
        if (Runtime.Rules is null)
        {
            ShowToast("当前环境不支持持久规则", NoticeKind.Warning);
            return;
        }

        string? path = PickPathAsync is null ? null : await PickPathAsync(false).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            string json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            await ImportRulesAsync(json).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowToast("无法读取规则文件", NoticeKind.Error);
        }
    }
}
