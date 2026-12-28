using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Storage;

namespace WinTask.Engine.Tests;

public sealed class RulesStartupMcpTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WinTaskRulesTests-" + Guid.NewGuid().ToString("N"));

    public RulesStartupMcpTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private sealed class RecordingRuleStore : IRuleStore
    {
        public bool FailSaves { get; set; }

        public List<ProcessRule> Saved { get; private set; } = [];

        public ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ProcessRule>>.Success(Saved.ToArray()));

        public ValueTask<Result<bool>> SaveAsync(IReadOnlyList<ProcessRule> rules, CancellationToken cancellationToken = default)
        {
            if (FailSaves)
            {
                return ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "磁盘写入失败", "rules-save"));
            }

            Saved = new List<ProcessRule>(rules);
            return ValueTask.FromResult(Result<bool>.Success(true));
        }
    }

    private sealed class RecordingAuditSink : ICommandAuditLog
    {
        public List<CommandAuditEntry> Entries { get; } = [];

        public void Record(CommandAuditEntry entry) => Entries.Add(entry);
    }

    private sealed class RecordingActionService : IProcessActionService, IProcessPriorityReader
    {
        public List<ProcessCommand> Commands { get; } = [];

        public CommandOutcome Outcome { get; set; } = CommandOutcome.Ok("ok");

        public ProcessPriorityLevel CurrentPriority { get; set; } = ProcessPriorityLevel.Normal;

        public Result<ProcessPriorityLevel>? ReadResult { get; set; }

        public Queue<CommandOutcome>? OutcomeQueue { get; set; }

        public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            if (OutcomeQueue is { Count: > 0 })
            {
                return ValueTask.FromResult(OutcomeQueue.Dequeue());
            }

            return ValueTask.FromResult(Outcome);
        }

        public ValueTask<Result<ProcessPriorityLevel>> GetPriorityAsync(ProcessKey target, string? targetName = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ReadResult ?? Result<ProcessPriorityLevel>.Success(CurrentPriority));
    }

    private static async Task<SnapshotStore> BuildSnapshotStoreAsync(string processName, string path, uint pid = 123)
    {
        var source = new FakeProcessSource();
        source.Processes.Add(new RawProcessSample(
            new ProcessKey(pid, 50_000_000), 4, processName, path, 1000, 3, 10, 8, 1, 2048, 2048, 0, 0, 0, 0, 0, 0, 0, false, false, false, false, false, null, null));
        var store = new SnapshotStore();
        var sampler = new SamplingCoordinator(new SamplingSources(source), store, new ManualTimeProvider());
        await sampler.SampleOnceAsync();
        await sampler.SampleOnceAsync();
        sampler.Dispose();
        return store;
    }

    [Test]
    public async Task Rule_service_persists_crud_applies_counts_and_rolls_back()
    {
        string path = Path.Combine(_directory, "rules.json");
        var store = new JsonRuleStore(path);
        var actions = new RecordingActionService();
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);

        Result<ProcessRule> added = await service.UpsertAsync(new ProcessRule("", "Demo lower", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));
        await Assert.That(added.IsSuccess).IsTrue();
        await Assert.That(File.Exists(path)).IsTrue();
        await Assert.That(service.Rules).HasSingleItem();

        var reloaded = new RuleService(store, actions, snapshots);
        Result<IReadOnlyList<ProcessRule>> loaded = await reloaded.LoadAsync();
        await Assert.That(loaded.IsSuccess).IsTrue();
        await Assert.That(reloaded.Rules).HasSingleItem();
        await Assert.That(reloaded.Rules[0].Pattern).IsEqualTo("demo.exe");

        RuleRunSummary summary = await reloaded.ApplyToCurrentAsync();
        await Assert.That(summary.Matched).IsEqualTo(1);
        await Assert.That(summary.Succeeded).IsEqualTo(1);
        await Assert.That(actions.Commands.Count).IsEqualTo(1);
        await Assert.That(actions.Commands[0].Kind).IsEqualTo(ProcessCommandKind.SetPriority);
        await Assert.That(actions.Commands[0].Priority).IsEqualTo(ProcessPriorityLevel.BelowNormal);

        // Access denied is counted separately and does not crash.
        actions.Outcome = CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限", "test");
        RuleRunSummary denied = await reloaded.ApplyToCurrentAsync();
        await Assert.That(denied.AccessDenied).IsEqualTo(1);
        await Assert.That(denied.Succeeded).IsEqualTo(0);

        actions.Outcome = CommandOutcome.Ok("ok");
        RuleRunSummary again = await reloaded.ApplyToCurrentAsync();
        await Assert.That(again.Succeeded).IsEqualTo(1);
        actions.Commands.Clear();
        Result<int> rolledBack = await reloaded.RollbackLastAsync();
        await Assert.That(rolledBack.IsSuccess).IsTrue();
        await Assert.That(rolledBack.Value).IsEqualTo(1);
        await Assert.That(actions.Commands.Exists(c => c.Kind == ProcessCommandKind.SetPriority && c.Priority == ProcessPriorityLevel.Normal)).IsTrue();

        Result<bool> disabled = await reloaded.SetEnabledAsync(loaded.Value[0].Id, false);
        await Assert.That(disabled.IsSuccess).IsTrue();
        RuleRunSummary skipped = await reloaded.ApplyToCurrentAsync();
        await Assert.That(skipped.Matched).IsEqualTo(0);

        await Assert.That(await reloaded.DeleteAsync(loaded.Value[0].Id)).IsTrue();
        await Assert.That(reloaded.Rules).IsEmpty();

        Result<string> exported = await reloaded.ExportAsync();
        await Assert.That(exported.IsSuccess).IsTrue();
        Result<IReadOnlyList<ProcessRule>> imported = await reloaded.ImportAsync("[{\"id\":\"r1\",\"displayName\":\"Path rule\",\"matchKind\":\"path\",\"pattern\":\"C:\\\\Tools\\\\*\",\"actionKind\":\"efficiencyMode\",\"efficiencyEnabled\":true,\"enabled\":true}]");
        await Assert.That(imported.IsSuccess).IsTrue();
        await Assert.That(reloaded.Rules[0].MatchKind).IsEqualTo(RuleMatchKind.Path);
        await Assert.That(RuleService.Matches(reloaded.Rules[0], "demo.exe", @"C:\Tools\demo.exe")).IsTrue();
        Result<IReadOnlyList<ProcessRule>> badImport = await reloaded.ImportAsync("not json");
        await Assert.That(badImport.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Rule_store_rejects_oversized_save_without_touching_existing_file()
    {
        string path = Path.Combine(_directory, "rules-size.json");
        var store = new JsonRuleStore(path);
        Result<bool> initial = await store.SaveAsync([new ProcessRule("keep", "Keep", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.High)]);
        await Assert.That(initial.IsSuccess).IsTrue();

        var huge = new ProcessRule("", "Huge", RuleMatchKind.Name, new string('x', 600 * 1024), RuleActionKind.Priority, ProcessPriorityLevel.High);
        Result<bool> rejected = await store.SaveAsync([huge]);
        await Assert.That(rejected.IsSuccess).IsFalse();
        await Assert.That(rejected.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        Result<IReadOnlyList<ProcessRule>> loaded = await store.LoadAsync();
        await Assert.That(loaded.IsSuccess).IsTrue();
        await Assert.That(loaded.Value.Count).IsEqualTo(1);
        await Assert.That(loaded.Value[0].Id).IsEqualTo("keep");
    }

    [Test]
    public async Task Rule_store_normalizes_save_and_load_and_rejects_invalid_or_oversized_input()
    {
        string path = Path.Combine(_directory, "rules-normalize.json");
        var store = new JsonRuleStore(path);
        string longName = new('n', 180);
        Result<bool> saved = await store.SaveAsync([
            new ProcessRule("  r1  ", longName, RuleMatchKind.Name, "  demo*.exe  ", RuleActionKind.Priority, ProcessPriorityLevel.High),
            new ProcessRule("r2", "   ", RuleMatchKind.Path, @"  C:\Tools\*  ", RuleActionKind.EfficiencyMode),
        ]);
        await Assert.That(saved.IsSuccess).IsTrue();
        string written = await File.ReadAllTextAsync(path);
        await Assert.That(written).Contains("\"pattern\": \"demo*.exe\"").WithComparison(StringComparison.Ordinal);

        Result<IReadOnlyList<ProcessRule>> loaded = await store.LoadAsync();
        await Assert.That(loaded.IsSuccess).IsTrue();
        await Assert.That(loaded.Value.Count).IsEqualTo(2);
        await Assert.That(loaded.Value[0].Id).IsEqualTo("r1");
        await Assert.That(loaded.Value[0].DisplayName.Length).IsEqualTo(ProcessRuleNormalization.MaxDisplayNameLength);
        await Assert.That(loaded.Value[0].Pattern).IsEqualTo("demo*.exe");
        await Assert.That(loaded.Value[1].DisplayName).IsEqualTo(@"C:\Tools\*");

        await File.WriteAllTextAsync(path, """
            [
              {"id":"ok ","displayName":"","matchKind":"name","pattern":"  app.exe  ","actionKind":"priority","priority":"belowNormal"},
              {"id":"blank","displayName":"Blank","matchKind":"name","pattern":"   ","actionKind":"priority"},
              null
            ]
            """);
        Result<IReadOnlyList<ProcessRule>> normalized = await store.LoadAsync();
        await Assert.That(normalized.IsSuccess).IsTrue();
        await Assert.That(normalized.Value.Count).IsEqualTo(1);
        await Assert.That(normalized.Value[0].Id).IsEqualTo("ok");
        await Assert.That(normalized.Value[0].Pattern).IsEqualTo("app.exe");
        await Assert.That(normalized.Value[0].DisplayName).IsEqualTo("app.exe");

        Result<bool> invalidSave = await store.SaveAsync([new ProcessRule("x", "X", RuleMatchKind.Name, "  ", RuleActionKind.Priority)]);
        await Assert.That(invalidSave.IsSuccess).IsFalse();
        await Assert.That(invalidSave.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        var tooMany = new List<ProcessRule>();
        for (int i = 0; i < ProcessRuleNormalization.MaxRules + 1; i++)
        {
            tooMany.Add(new ProcessRule("id" + i, "N" + i, RuleMatchKind.Name, "p" + i + ".exe", RuleActionKind.Priority));
        }

        Result<bool> countRejected = await store.SaveAsync(tooMany);
        await Assert.That(countRejected.IsSuccess).IsFalse();
        await Assert.That(countRejected.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        string hugePath = Path.Combine(_directory, "rules-huge-load.json");
        await File.WriteAllTextAsync(hugePath, new string(' ', (int)JsonRuleStore.MaxRulesBytes + 16));
        Result<IReadOnlyList<ProcessRule>> hugeLoad = await new JsonRuleStore(hugePath).LoadAsync();
        await Assert.That(hugeLoad.IsSuccess).IsFalse();
        await Assert.That(hugeLoad.Error!.Code).IsEqualTo(WinTaskErrorCodes.SettingsCorrupt);

        string blockingFile = Path.Combine(_directory, "rules-blocking-file");
        await File.WriteAllTextAsync(blockingFile, "not a directory");
        Result<bool> badPath = await new JsonRuleStore(Path.Combine(blockingFile, "rules.json")).SaveAsync([
            new ProcessRule("ok", "Ok", RuleMatchKind.Name, "app.exe", RuleActionKind.Priority),
        ]);
        await Assert.That(badPath.IsSuccess).IsFalse();
        await Assert.That(badPath.Error!.Code).IsIn([WinTaskErrorCodes.SourceFailed, WinTaskErrorCodes.PermissionDenied]);
    }

    [Test]
    public async Task Rule_priority_reads_real_value_and_rolls_back_only_changed_priority()
    {
        string path = Path.Combine(_directory, "rules-priority.json");
        var store = new JsonRuleStore(path);
        var actions = new RecordingActionService { CurrentPriority = ProcessPriorityLevel.Idle };
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("", "Demo lower", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));

        RuleRunSummary summary = await service.ApplyToCurrentAsync();
        await Assert.That(summary.Succeeded).IsEqualTo(1);
        await Assert.That(actions.Commands).HasSingleItem();
        await Assert.That(actions.Commands[0].Priority).IsEqualTo(ProcessPriorityLevel.BelowNormal);

        actions.Commands.Clear();
        Result<int> rollback = await service.RollbackLastAsync();
        await Assert.That(rollback.IsSuccess).IsTrue();
        await Assert.That(rollback.Value).IsEqualTo(1);
        await Assert.That(actions.Commands).HasSingleItem();
        await Assert.That(actions.Commands[0].Kind).IsEqualTo(ProcessCommandKind.SetPriority);
        await Assert.That(actions.Commands[0].Priority).IsEqualTo(ProcessPriorityLevel.Idle);
    }

    [Test]
    public async Task Rule_priority_fails_closed_when_current_priority_cannot_be_read()
    {
        string path = Path.Combine(_directory, "rules-priority-read.json");
        var store = new JsonRuleStore(path);
        var actions = new RecordingActionService
        {
            ReadResult = Result<ProcessPriorityLevel>.Failure(WinTaskErrorCodes.NeedsElevation, "需要管理员权限", "test"),
        };
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("", "Demo lower", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));

        RuleRunSummary summary = await service.ApplyToCurrentAsync();
        await Assert.That(summary.Matched).IsEqualTo(1);
        await Assert.That(summary.AccessDenied).IsEqualTo(1);
        await Assert.That(summary.Succeeded).IsEqualTo(0);
        await Assert.That(actions.Commands).IsEmpty();
    }

    [Test]
    public async Task Rule_priority_noop_does_not_issue_command_or_record_rollback()
    {
        string path = Path.Combine(_directory, "rules-priority-noop.json");
        var store = new JsonRuleStore(path);
        var actions = new RecordingActionService { CurrentPriority = ProcessPriorityLevel.BelowNormal };
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("", "Demo lower", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));

        RuleRunSummary summary = await service.ApplyToCurrentAsync();
        await Assert.That(summary.Succeeded).IsEqualTo(1);
        await Assert.That(actions.Commands).IsEmpty();
        Result<int> rollback = await service.RollbackLastAsync();
        await Assert.That(rollback.Value).IsEqualTo(0);
        await Assert.That(actions.Commands).IsEmpty();
    }

    [Test]
    public async Task Rule_efficiency_rollback_only_restores_efficiency_mode()
    {
        string path = Path.Combine(_directory, "rules-efficiency-rollback.json");
        var store = new JsonRuleStore(path);
        var actions = new RecordingActionService();
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("", "Demo efficient", RuleMatchKind.Name, "demo.exe", RuleActionKind.EfficiencyMode, ProcessPriorityLevel.Normal, true));

        RuleRunSummary summary = await service.ApplyToCurrentAsync();
        await Assert.That(summary.Succeeded).IsEqualTo(1);
        await Assert.That(actions.Commands).HasSingleItem();
        await Assert.That(actions.Commands[0].Kind).IsEqualTo(ProcessCommandKind.SetEfficiencyMode);
        await Assert.That(actions.Commands[0].EnableEfficiencyMode).IsTrue();

        actions.Commands.Clear();
        Result<int> rollback = await service.RollbackLastAsync();
        await Assert.That(rollback.Value).IsEqualTo(1);
        await Assert.That(actions.Commands).HasSingleItem();
        await Assert.That(actions.Commands[0].Kind).IsEqualTo(ProcessCommandKind.SetEfficiencyMode);
        await Assert.That(actions.Commands[0].EnableEfficiencyMode).IsFalse();
    }

    private sealed class FakeStartupStore : IStartupStore
    {
        public List<StartupItem> Items { get; } = [];

        public double? LastBiosSeconds => null;

        public ValueTask<Result<IReadOnlyList<StartupItem>>> QueryAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<StartupItem>>.Success(Items));

        public ValueTask<CommandOutcome> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok());

        public ValueTask<CommandOutcome> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok());
    }

    [Test]
    public async Task Startup_impact_service_classifies_login_timeline_or_returns_unknown()
    {
        long now = 1_800_000_000_000;
        var time = new ManualTimeProvider();
        // ManualTimeProvider starts at 2026-12-21; use its own now for realism.
        now = time.GetUtcNow().ToUnixTimeMilliseconds();
        string dbPath = Path.Combine(_directory, "impact.sqlite");
        Result<SqliteHistoryStore> opened = SqliteHistoryStore.TryOpen(dbPath);
        await using SqliteHistoryStore store = opened.Value;
        var explorer = new ProcessKey(100, 1_000_000);
        var heavy = new ProcessKey(200, 2_000_000);
        var light = new ProcessKey(300, 3_000_000);
        long anchor = now - 60_000;
        await store.AppendAsync(new HistoryWriteBatch(
            Frame: new HistoryFramePoint(anchor, 20, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            ProcessSamples:
            [
                new HistoryProcessSample(anchor + 5000, heavy, "heavy.exe", 30, 600L * 1024 * 1024, 0, 0, 0, ProcessPowerLevel.High),
                new HistoryProcessSample(anchor + 5000, light, "light.exe", 1, 10L * 1024 * 1024, 0, 0, 0, ProcessPowerLevel.Low),
            ],
            Lifecycle: [new HistoryProcessLifecycle(explorer, "explorer.exe", anchor, null, 4)]));

        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("heavy", "Heavy", null, null, true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Apps\\heavy.exe\"", @"C:\Apps\heavy.exe", false, false));
        startup.Items.Add(new StartupItem("light", "Light", null, null, true, StartupLocationKind.RegistryCurrentUser, "light.exe", @"C:\Apps\light.exe", false, false));
        startup.Items.Add(new StartupItem("missing", "Missing", null, null, true, StartupLocationKind.RegistryCurrentUser, "missing.exe", @"C:\Apps\missing.exe", false, false));

        await using var history = new HistoryService(store, null, new HistorySettings(), time, startMaintenance: false);
        Result<IReadOnlyList<HistoryProcessLifecycle>> lifecycleCheck = await history.QueryLifecycleAsync(new HistoryLifecycleQuery(now - (24 * 60 * 60 * 1000L), now + 1000, 2000));
        await Assert.That(lifecycleCheck.IsSuccess).IsTrue();
        await Assert.That(lifecycleCheck.Value.Count).IsEqualTo(1);
        await Assert.That(lifecycleCheck.Value[0].Name).IsEqualTo("explorer.exe");
        await Assert.That(lifecycleCheck.Value[0].StartUnixMs).IsEqualTo(anchor);
        Result<IReadOnlyList<HistoryProcessAggregate>> processCheck = await history.QueryProcessesAsync(new HistoryProcessQuery(anchor, anchor + 120_000, 10));
        await Assert.That(processCheck.IsSuccess).IsTrue();
        await Assert.That(processCheck.Value.Count).IsEqualTo(2);
        var impactService = new StartupImpactService(startup, history, time);
        Result<IReadOnlyList<StartupImpact>> result = await impactService.AnalyzeAsync();
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value.Count).IsEqualTo(3);
        StartupImpact heavyImpact = FindImpact(result.Value, "heavy");
        await Assert.That(heavyImpact.Level).IsEqualTo(StartupImpactLevel.High).Because(heavyImpact.Evidence ?? "no evidence");
        await Assert.That(FindImpact(result.Value, "light").Level).IsEqualTo(StartupImpactLevel.Low);
        await Assert.That(FindImpact(result.Value, "missing").Level).IsEqualTo(StartupImpactLevel.Unknown);
        await Assert.That(FindImpact(result.Value, "missing").Evidence!).Contains("N/A");

        // A process with missing CPU/memory/disk metrics must be Unknown (N/A), never Low/0.
        await store.AppendAsync(new HistoryWriteBatch(
            ProcessSamples:
            [
                new HistoryProcessSample(anchor + 7000, new ProcessKey(400, 4_000_000), "incomplete.exe", null, null, null, null, null, null),
            ]));
        startup.Items.Add(new StartupItem("incomplete", "Incomplete", null, null, true, StartupLocationKind.RegistryCurrentUser, "incomplete.exe", @"C:\Apps\incomplete.exe", false, false));
        Result<IReadOnlyList<StartupImpact>> withIncomplete = await impactService.AnalyzeAsync();
        await Assert.That(withIncomplete.IsSuccess).IsTrue();
        StartupImpact incomplete = FindImpact(withIncomplete.Value, "incomplete");
        await Assert.That(incomplete.Level).IsEqualTo(StartupImpactLevel.Unknown);
        await Assert.That(incomplete.Evidence!).Contains("N/A");

        var emptyStore = new FakeStartupStore();
        emptyStore.Items.Add(startup.Items[0]);
        var noHistoryService = new StartupImpactService(emptyStore, null, time);
        Result<IReadOnlyList<StartupImpact>> noHistory = await noHistoryService.AnalyzeAsync();
        await Assert.That(noHistory.IsSuccess).IsFalse();
    }

    private static StartupImpact FindImpact(IReadOnlyList<StartupImpact> impacts, string id)
    {
        for (int i = 0; i < impacts.Count; i++)
        {
            if (impacts[i].ItemId == id)
            {
                return impacts[i];
            }
        }

        throw new InvalidOperationException("impact not found");
    }

    [Test]
    public async Task Cli_parser_validates_commands_options_and_envelope()
    {
        Result<CliOptions> processes = CliParser.Parse(["processes", "--json", "--limit", "10"]);
        await Assert.That(processes.IsSuccess).IsTrue();
        await Assert.That(processes.Value.Command).IsEqualTo(CliCommand.Processes);
        await Assert.That(processes.Value.Json).IsTrue();
        await Assert.That(processes.Value.Limit).IsEqualTo(10);

        Result<CliOptions> history = CliParser.Parse(["history", "--range", "7d"]);
        await Assert.That(history.IsSuccess).IsTrue();
        await Assert.That(history.Value.Range).IsEqualTo("7d");

        Result<CliOptions> english = CliParser.Parse(["processes", "--lang", "en"]);
        await Assert.That(english.IsSuccess).IsTrue();
        await Assert.That(english.Value.Language).IsEqualTo(LanguagePreference.English);
        Result<CliOptions> chinese = CliParser.Parse(["processes", "--lang", "zh-cn"]);
        await Assert.That(chinese.IsSuccess).IsTrue();
        await Assert.That(chinese.Value.Language).IsEqualTo(LanguagePreference.SimplifiedChinese);
        await Assert.That(CliParser.Parse(["processes", "--lang", "fr"]).IsSuccess).IsFalse();

        Result<CliOptions> export = CliParser.Parse(["export", "history", "--format", "wtrace", "--output", "out.wtrace", "--overwrite", "--no-redact"]);
        await Assert.That(export.IsSuccess).IsTrue();
        await Assert.That(export.Value.ExportSource).IsEqualTo("history");
        await Assert.That(export.Value.Format).IsEqualTo("wtrace");
        await Assert.That(export.Value.Overwrite).IsTrue();
        await Assert.That(export.Value.Redact).IsFalse();

        await Assert.That(CliParser.Parse(["history", "--range", "30d"]).IsSuccess).IsFalse();
        await Assert.That(CliParser.Parse(["export", "history"]).IsSuccess).IsFalse();
        await Assert.That(CliParser.Parse(["unknown"]).IsSuccess).IsFalse();
        await Assert.That(CliParser.Parse(["processes", "--bogus"]).IsSuccess).IsFalse();
        await Assert.That(CliParser.Parse([]).Value.Command).IsEqualTo(CliCommand.Help);

        string success = CliEnvelope.Success("processes", "[]", 123);
        await Assert.That(success).Contains("\"schemaVersion\":1");
        await Assert.That(success).Contains("\"ok\":true");
        string failure = CliEnvelope.Failure("history", WinTaskErrorCodes.AccessDenied, "denied \"x\"", "test");
        await Assert.That(failure).Contains("\"ok\":false");
        await Assert.That(failure).Contains("E_ACCESS_DENIED");
    }

    private sealed class FakeMcpData : IMcpDataSource
    {
        public TimeSpan Delay { get; set; }

        public bool ThrowQueueFull { get; set; }

        public bool ThrowUnexpected { get; set; }

        public TaskCompletionSource<McpPerformanceInfo?>? PendingPerformance { get; set; }

        public ValueTask<IReadOnlyList<McpProcessInfo>> QueryProcessesAsync(int limit, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<McpProcessInfo>>(
            [
                new McpProcessInfo(42, 100, "demo.exe", 12.5, 4096, 0, 0, 0),
            ]);

        public async ValueTask<McpPerformanceInfo?> QueryPerformanceAsync(CancellationToken cancellationToken = default)
        {
            if (PendingPerformance is not null)
            {
                return await PendingPerformance.Task.ConfigureAwait(false);
            }

            if (ThrowQueueFull)
            {
                throw new WorkQueueFullException("management", 32, 32);
            }

            if (ThrowUnexpected)
            {
                throw new InvalidOperationException("boom");
            }

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
            }

            return new McpPerformanceInfo(12.5, 40, 8000, 16000, 2, 10);
        }

        public ValueTask<IReadOnlyList<McpHistoryFrameInfo>> QueryHistoryAsync(long fromUnixMs, long toUnixMs, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<McpHistoryFrameInfo>>([new McpHistoryFrameInfo(fromUnixMs, 10, 40, 5, 1, 100, 2, 0)]);

        public ValueTask<IReadOnlyList<McpDiagnosisInfo>> QueryDiagnosisAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<McpDiagnosisInfo>>([new McpDiagnosisInfo("cpu.saturation", "CPU 高负载", "summary", "Warning", 0.8, "Available")]);

        public ValueTask<IReadOnlyList<McpServiceInfo>> QueryServicesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<McpServiceInfo>>(
            [
                new McpServiceInfo("AlphaSvc", "Alpha Service", "Running", "Automatic", false, 1234, false),
            ]);

        public ValueTask<IReadOnlyList<McpStartupInfo>> QueryStartupAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<McpStartupInfo>>(
            [
                new McpStartupInfo("Alpha Startup", "Alpha Publisher", true, "RegistryCurrentUser", false, false),
            ]);
    }

    [Test]
    public async Task Mcp_protocol_is_read_only_whitelisted_and_rejects_explicitly()
    {
        var protocol = new McpProtocol(timeoutMs: 100);
        var data = new FakeMcpData();

        string? init = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}", data);
        await Assert.That(init).Contains("protocolVersion");
        await Assert.That(init).Contains("WinTask");
        await Assert.That(init).Contains("\"version\":\"" + AppRuntime.DefaultVersion + "\"");
        await Assert.That(await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", data)).IsNull();

        string? tools = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}", data);
        await Assert.That(tools).Contains("list_processes");
        await Assert.That(tools).Contains("get_performance");
        await Assert.That(tools).Contains("query_history");
        await Assert.That(tools).Contains("get_diagnosis");
        await Assert.That(tools).Contains("list_services");
        await Assert.That(tools).Contains("list_startup");
        await Assert.That(tools).Contains("\"readOnlyHint\":true");
        await Assert.That(tools!).DoesNotContain("kill").Because("MCP interface is read-only");

        string? list = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"list_processes\",\"arguments\":{\"limit\":5}}}", data);
        await Assert.That(list).Contains("demo.exe");
        await Assert.That(list!).DoesNotContain("commandLine");
        await Assert.That(list!).DoesNotContain("userName");
        await Assert.That(list!).DoesNotContain("path");

        string? services = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":31,\"method\":\"tools/call\",\"params\":{\"name\":\"list_services\",\"arguments\":{}}}", data);
        await Assert.That(services).Contains("AlphaSvc");
        await Assert.That(services).Contains("startType");
        await Assert.That(services!).DoesNotContain("account");
        await Assert.That(services!).DoesNotContain("imagePath");
        await Assert.That(services!).DoesNotContain("localSystem");

        string? startup = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":32,\"method\":\"tools/call\",\"params\":{\"name\":\"list_startup\",\"arguments\":{}}}", data);
        await Assert.That(startup).Contains("Alpha Startup");
        await Assert.That(startup).Contains("RegistryCurrentUser");
        await Assert.That(startup!).DoesNotContain("command");
        await Assert.That(startup!).DoesNotContain("targetPath");

        string? rejectedTool = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"end_process\",\"arguments\":{}}}", data);
        await Assert.That(rejectedTool).Contains("tool not allowed");
        await Assert.That(rejectedTool).Contains("-32601");

        string? rejectedMethod = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"resources/write\"}", data);
        await Assert.That(rejectedMethod).Contains("method not allowed");

        string? invalidRange = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"query_history\",\"arguments\":{\"fromUnixMs\":100,\"toUnixMs\":50}}}", data);
        await Assert.That(invalidRange).Contains("invalid history range");

        data.Delay = TimeSpan.FromMilliseconds(500);
        string? timeout = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"get_performance\",\"arguments\":{}}}", data);
        await Assert.That(timeout).Contains("timed out");
        await Assert.That(timeout).Contains("-32000");

        data.Delay = TimeSpan.Zero;
        string oversized = new(' ', McpProtocol.MaxRequestBytes + 1);
        string? tooLarge = await protocol.HandleLineAsync(oversized, data);
        await Assert.That(tooLarge).Contains("request too large");

        string? parseError = await protocol.HandleLineAsync("{bad json", data);
        await Assert.That(parseError).Contains("-32700");
    }

    [Test]
    public async Task Mcp_protocol_isolates_queue_full_source_faults_and_hard_timeouts()
    {
        var protocol = new McpProtocol(timeoutMs: 100);
        var data = new FakeMcpData();
        const string Call = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"get_performance\",\"arguments\":{}}}";

        data.ThrowQueueFull = true;
        string? busy = await protocol.HandleLineAsync(Call, data);
        await Assert.That(busy).Contains("-32003");
        await Assert.That(busy).Contains("busy");

        data.ThrowQueueFull = false;
        data.ThrowUnexpected = true;
        string? internalError = await protocol.HandleLineAsync(Call, data);
        await Assert.That(internalError).Contains("-32603");
        await Assert.That(internalError).Contains("internal error");

        data.ThrowUnexpected = false;
        data.PendingPerformance = new TaskCompletionSource<McpPerformanceInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();
        string? timedOut = await protocol.HandleLineAsync(Call, data);
        stopwatch.Stop();
        await Assert.That(timedOut).Contains("-32000");
        await Assert.That(timedOut).Contains("timed out");
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(1500).Because("protocol timeout must not depend on data source cancellation");
        data.PendingPerformance = null;

        string? next = await protocol.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}", data);
        await Assert.That(next).Contains("{}");
    }

    [Test]
    public async Task Mcp_pipe_server_handles_concurrent_clients_abrupt_disconnects_and_idle_timeout()
    {
        string pipeName = "WinTaskMcpTest-" + Guid.NewGuid().ToString("N");
        var data = new FakeMcpData();
        await using var server = new McpPipeServer(pipeName, data, new McpProtocol(timeoutMs: 2000), idleTimeoutMs: 150, maxConnections: 3);
        server.Start();

        using NamedPipeClientStream idle = await ConnectPipeAsync(pipeName);
        using NamedPipeClientStream c1 = await ConnectPipeAsync(pipeName);
        using NamedPipeClientStream c2 = await ConnectPipeAsync(pipeName);
        using var w1 = new StreamWriter(c1, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var r1 = new StreamReader(c1, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        using var w2 = new StreamWriter(c2, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var r2 = new StreamReader(c2, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        data.Delay = TimeSpan.FromMilliseconds(120);
        await w1.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"get_performance\",\"arguments\":{}}}");
        await w2.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"get_performance\",\"arguments\":{}}}");
        string? first = await r1.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        string? second = await r2.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.That(first).Contains("\"id\":1");
        await Assert.That(second).Contains("\"id\":2");
        await Assert.That(first).Contains("12.5");

        data.Delay = TimeSpan.Zero;
        NamedPipeClientStream partial = await ConnectPipeAsync(pipeName);
        await partial.WriteAsync(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\","));
        await partial.FlushAsync();
        await partial.DisposeAsync();

        using NamedPipeClientStream afterAbrupt = await ConnectPipeAsync(pipeName);
        using var aw = new StreamWriter(afterAbrupt, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var ar = new StreamReader(afterAbrupt, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        await aw.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"initialize\",\"params\":{}}");
        string? recovered = await ar.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.That(recovered).Contains("protocolVersion");
    }

    [Test]
    public async Task Mcp_pipe_server_dispose_is_idempotent_bounded_and_rejects_restart()
    {
        string pipeName = "WinTaskMcpTest-" + Guid.NewGuid().ToString("N");
        var data = new FakeMcpData
        {
            PendingPerformance = new TaskCompletionSource<McpPerformanceInfo?>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var server = new McpPipeServer(pipeName, data, new McpProtocol(timeoutMs: 5000), idleTimeoutMs: 5000, maxConnections: 2);
        server.Start();
        using NamedPipeClientStream client = await ConnectPipeAsync(pipeName);
        using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"get_performance\",\"arguments\":{}}}");
        await Task.Delay(80);

        var stopwatch = Stopwatch.StartNew();
        Task dispose1 = server.DisposeAsync().AsTask();
        Task dispose2 = server.DisposeAsync().AsTask();
        await Task.WhenAll(dispose1, dispose2).WaitAsync(TimeSpan.FromSeconds(2));
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(1500).Because("dispose must not wait for a hung client/tool call");
        await Assert.That(async () => server.Start()).Throws<ObjectDisposedException>();
        data.PendingPerformance = null;
    }

    [Test]
    public async Task Mcp_pipe_server_recovers_after_repeated_abrupt_client_cycles()
    {
        string pipeName = "WinTaskMcpTest-" + Guid.NewGuid().ToString("N");
        await using var server = new McpPipeServer(pipeName, new FakeMcpData(), idleTimeoutMs: 500, maxConnections: 2);
        server.Start();
        for (int i = 0; i < 12; i++)
        {
            using NamedPipeClientStream client = await ConnectPipeAsync(pipeName);
            if (i % 2 == 0)
            {
                using var writer = new StreamWriter(client, new UTF8Encoding(false), 128, leaveOpen: true) { AutoFlush = true };
                await writer.WriteAsync(i % 4 == 0 ? "{\"jsonrpc\":" : "partial");
            }
        }

        using NamedPipeClientStream final = await ConnectPipeAsync(pipeName);
        using var finalWriter = new StreamWriter(final, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var finalReader = new StreamReader(final, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        await finalWriter.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":99,\"method\":\"ping\"}");
        string? pong = await finalReader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.That(pong).Contains("\"id\":99");
        await Assert.That(pong).Contains("{}");
    }

    private static async Task<NamedPipeClientStream> ConnectPipeAsync(string pipeName)
    {
        var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        for (int attempt = 0; attempt < 150; attempt++)
        {
            try
            {
                await stream.ConnectAsync(100);
                return stream;
            }
            catch (TimeoutException)
            {
                await Task.Delay(20);
            }
            catch (IOException)
            {
                await Task.Delay(20);
            }
        }

        stream.Dispose();
        throw new TimeoutException("MCP pipe server did not accept a client");
    }

    [Test]
    public async Task Mcp_pipe_server_answers_same_user_client()
    {
        string pipeName = "WinTaskMcpTest-" + Guid.NewGuid().ToString("N");
        await using var server = new McpPipeServer(pipeName, new FakeMcpData());
        server.Start();
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        bool connected = false;
        for (int attempt = 0; attempt < 50 && !connected; attempt++)
        {
            try
            {
                await client.ConnectAsync(100);
                connected = true;
            }
            catch (TimeoutException)
            {
                await Task.Delay(20);
            }
        }

        await Assert.That(connected).IsTrue();
        using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        await writer.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
        string? line = await reader.ReadLineAsync();
        await Assert.That(line).IsNotNull();
        await Assert.That(line!).Contains("protocolVersion");
        await writer.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"end_process\",\"arguments\":{}}}");
        string? rejected = await reader.ReadLineAsync();
        await Assert.That(rejected!).Contains("tool not allowed");
    }

    [Test]
    public async Task Mcp_pipe_server_rejects_oversized_line_and_reaccepts_next_client()
    {
        string pipeName = "WinTaskMcpTest-" + Guid.NewGuid().ToString("N");
        await using var server = new McpPipeServer(pipeName, new FakeMcpData());
        server.Start();

        async Task<NamedPipeClientStream> ConnectAsync()
        {
            var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            for (int attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    await stream.ConnectAsync(100);
                    return stream;
                }
                catch (TimeoutException)
                {
                    await Task.Delay(20);
                }
            }

            stream.Dispose();
            throw new TimeoutException("MCP pipe server did not accept a client");
        }

        using (NamedPipeClientStream first = await ConnectAsync())
        {
            using var writer = new StreamWriter(first, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(first, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
            await writer.WriteLineAsync(new string('x', McpProtocol.MaxRequestBytes + 64));
            string? response = await reader.ReadLineAsync();
            await Assert.That(response).IsNotNull();
            await Assert.That(response!).Contains("request too large");
        }

        using NamedPipeClientStream second = await ConnectAsync();
        using var secondWriter = new StreamWriter(second, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var secondReader = new StreamReader(second, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
        await secondWriter.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"initialize\",\"params\":{}}");
        string? initialized = await secondReader.ReadLineAsync();
        await Assert.That(initialized).IsNotNull();
        await Assert.That(initialized!).Contains("protocolVersion");
    }

    [Test]
    public async Task Rule_realtime_and_protected_targets_are_denied_through_command_policy_and_audited()
    {
        var store = new RecordingRuleStore();
        var actions = new RecordingActionService { CurrentPriority = ProcessPriorityLevel.Idle };
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var audit = new RecordingAuditSink();
        var dispatcher = new CommandDispatcher(actions, audit: audit);
        var service = new RuleService(store, actions, snapshots, dispatcher: dispatcher);

        await service.UpsertAsync(new ProcessRule("", "Realtime", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.Realtime));
        RuleRunSummary realtime = await service.ApplyToCurrentAsync();
        await Assert.That(realtime.Failed).IsEqualTo(1);
        await Assert.That(actions.Commands).IsEmpty();

        var disabled = service.Rules[0];
        await service.SetEnabledAsync(disabled.Id, false);
        await service.UpsertAsync(new ProcessRule("", "Protected", RuleMatchKind.Name, "csrss.exe", RuleActionKind.Priority, ProcessPriorityLevel.High));
        SnapshotStore protectedSnapshots = await BuildSnapshotStoreAsync("csrss.exe", @"C:\Windows\System32\csrss.exe");
        var protectedService = new RuleService(store, actions, protectedSnapshots, dispatcher: dispatcher);
        await protectedService.LoadAsync();
        RuleRunSummary denied = await protectedService.ApplyToCurrentAsync();
        await Assert.That(denied.Failed).IsEqualTo(1);
        await Assert.That(denied.AccessDenied).IsEqualTo(0);
        await Assert.That(actions.Commands).IsEmpty();
        await Assert.That(audit.Entries.Count).IsGreaterThan(0);
        await Assert.That(audit.Entries[^1].Success).IsFalse();

        // A successful rule action is executed through the same audited dispatcher.
        var cleanStore = new RecordingRuleStore();
        var cleanActions = new RecordingActionService { CurrentPriority = ProcessPriorityLevel.Idle };
        var cleanService = new RuleService(cleanStore, cleanActions, snapshots, dispatcher: dispatcher);
        await cleanService.UpsertAsync(new ProcessRule("", "Lower", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));
        audit.Entries.Clear();
        RuleRunSummary applied = await cleanService.ApplyToCurrentAsync();
        await Assert.That(applied.Succeeded).IsEqualTo(1);
        await Assert.That(audit.Entries).HasSingleItem();
        await Assert.That(audit.Entries[0].Success).IsTrue();
        await Assert.That(audit.Entries[0].WasConfirmed).IsFalse();
    }

    [Test]
    public async Task Rule_crud_save_failure_keeps_previous_immutable_candidate_in_memory()
    {
        var store = new RecordingRuleStore();
        var actions = new RecordingActionService();
        SnapshotStore snapshots = await BuildSnapshotStoreAsync("demo.exe", @"C:\Tools\demo.exe");
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("keep", "Keep", RuleMatchKind.Name, "demo.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));

        store.FailSaves = true;
        Result<ProcessRule> failedUpsert = await service.UpsertAsync(new ProcessRule("new", "New", RuleMatchKind.Name, "other.exe", RuleActionKind.Priority, ProcessPriorityLevel.High));
        await Assert.That(failedUpsert.IsSuccess).IsFalse();
        await Assert.That(service.Rules.Count).IsEqualTo(1);
        await Assert.That(service.Rules[0].Id).IsEqualTo("keep");

        Result<bool> failedToggle = await service.SetEnabledAsync("keep", false);
        await Assert.That(failedToggle.IsSuccess).IsFalse();
        await Assert.That(service.Rules[0].Enabled).IsTrue();

        bool deleted = await service.DeleteAsync("keep");
        await Assert.That(deleted).IsFalse();
        await Assert.That(service.Rules.Count).IsEqualTo(1);

        store.FailSaves = false;
        Result<ProcessRule> saved = await service.UpsertAsync(new ProcessRule("new", "New", RuleMatchKind.Name, "other.exe", RuleActionKind.Priority, ProcessPriorityLevel.High));
        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(service.Rules.Count).IsEqualTo(2);
        await Assert.That(store.Saved.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Confirmation_nonce_is_one_time_and_audit_records_actual_elevated_channel()
    {
        var actions = new RecordingActionService();
        var privilege = new RecordingPrivilegeBroker();
        var audit = new RecordingAuditSink();
        var dispatcher = new CommandDispatcher(actions, privilege, audit);
        ProcessRow row = new(
            new ProcessKey(500, 5000),
            "demo.exe",
            "运行中",
            null,
            null,
            null,
            null,
            null,
            null,
            IsElevated: true,
            Flags: ProcessFlags.Elevated);
        var context = new CommandPolicyContext(SelfPid: 999, IsElevated: false, TargetCount: 2);

        string nonce = CommandDispatcher.CreateConfirmationNonce();
        CommandOutcome first = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = row.Key, TargetName = row.Name, Priority = ProcessPriorityLevel.High, ConfirmationNonce = nonce },
            row,
            context);
        await Assert.That(first.Success).IsTrue();
        await Assert.That(privilege.Requests).HasSingleItem();
        await Assert.That(audit.Entries).HasSingleItem();
        await Assert.That(audit.Entries[0].Elevated).IsTrue().Because("audit records the actual helper channel, not the policy hint");
        await Assert.That(audit.Entries[0].WasConfirmed).IsTrue();

        CommandOutcome replay = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = row.Key, TargetName = row.Name, Priority = ProcessPriorityLevel.High, ConfirmationNonce = nonce },
            row,
            context);
        await Assert.That(replay.Success).IsFalse();
        await Assert.That(replay.ErrorCode).IsEqualTo(WinTaskErrorCodes.ConfirmationRequired);
        await Assert.That(privilege.Requests).HasSingleItem();

        CommandOutcome forged = await dispatcher.ExecuteAsync(
            new ProcessCommand { Kind = ProcessCommandKind.SetPriority, Target = row.Key, TargetName = row.Name, Priority = ProcessPriorityLevel.High, ConfirmationNonce = "confirm-1" },
            row,
            context);
        await Assert.That(forged.Success).IsFalse();
        await Assert.That(forged.ErrorCode).IsEqualTo(WinTaskErrorCodes.ConfirmationRequired);
    }

    private sealed class RecordingPrivilegeBroker : IPrivilegeBroker
    {
        public List<ElevatedCommandRequest> Requests { get; } = [];

        public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<bool>.Success(false));

        public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return ValueTask.FromResult(CommandOutcome.Ok("elevated"));
        }
    }

    [Test]
    public async Task Rule_rollback_counts_only_entries_whose_restore_succeeds()
    {
        var store = new RecordingRuleStore();
        var actions = new RecordingActionService { CurrentPriority = ProcessPriorityLevel.Idle };
        var source = new FakeProcessSource();
        source.Processes.Add(new RawProcessSample(new ProcessKey(101, 101_000), 0, "demo1.exe", @"C:\Tools\demo1.exe", 1000, 3, 10, 8, 1, 2048, 2048, 0, 0, 0, 0, 0, 0, 0, false, false, false, false));
        source.Processes.Add(new RawProcessSample(new ProcessKey(102, 102_000), 0, "demo2.exe", @"C:\Tools\demo2.exe", 2000, 3, 10, 8, 1, 2048, 2048, 0, 0, 0, 0, 0, 0, 0, false, false, false, false));
        var snapshots = new SnapshotStore();
        var sampler = new SamplingCoordinator(new SamplingSources(source), snapshots, new ManualTimeProvider());
        await sampler.SampleOnceAsync();
        await sampler.SampleOnceAsync();
        sampler.Dispose();
        var service = new RuleService(store, actions, snapshots);
        await service.UpsertAsync(new ProcessRule("", "Demo lower", RuleMatchKind.Name, "demo*.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal));

        RuleRunSummary applied = await service.ApplyToCurrentAsync();
        await Assert.That(applied.Succeeded).IsEqualTo(2);
        actions.Commands.Clear();
        actions.OutcomeQueue = new Queue<CommandOutcome>([
            CommandOutcome.Ok("restored"),
            CommandOutcome.Fail(WinTaskErrorCodes.ProcessGone, "exited", "test"),
        ]);
        Result<int> rollback = await service.RollbackLastAsync();
        await Assert.That(rollback.IsSuccess).IsTrue();
        await Assert.That(rollback.Value).IsEqualTo(1);
        await Assert.That(actions.Commands.Count).IsEqualTo(2);
    }
}
