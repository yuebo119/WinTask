using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text.Testing;
using AwAUI.UI;
using TUnit.Assertions.Enums;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI.HeadlessTests;

[NotInParallel("HeadlessUi")]
public sealed class ProcessTableHeadlessTests
{
    private sealed class UiHost
    {
        public RenderPipeline Pipeline { get; }
        public ManualUIClock? Clock { get; }
        public UIRoot Root { get; }

        public UiHost(Node root, float width = 1240, float height = 800, bool manualClock = false)
        {
            Pipeline = new RenderPipeline(new TestTextEngine());
            Pipeline.SetViewport(new Size(width, height), 1f);
            Clock = manualClock ? new ManualUIClock() : null;
            Root = Clock is null
                ? new UIRoot { Pipeline = Pipeline }
                : new UIRoot { Pipeline = Pipeline, Clock = Clock };
            Root.Mount(root);
            for (int i = 0; i < 8 && Root.NeedsFrame; i++)
            {
                Root.RunFrame();
            }
        }

        public void AdvanceHover(int milliseconds)
        {
            if (Clock is null)
            {
                return;
            }

            for (int elapsed = 0; elapsed < milliseconds; elapsed += 16)
            {
                Clock.Advance(TimeSpan.FromMilliseconds(16));
                RunFrames(8);
            }
        }

        public List<Element> FindAll(Func<Element, bool> predicate)
        {
            var result = new List<Element>();
            var stack = new Stack<Element>();
            stack.Push(Root.RootElement);
            while (stack.Count > 0)
            {
                Element e = stack.Pop();
                if (predicate(e))
                {
                    result.Add(e);
                }

                for (int i = e.Children.Count - 1; i >= 0; i--)
                {
                    stack.Push(e.Children[i]);
                }
            }

            return result;
        }

        public void RunFrames(int count = 6)
        {
            for (int i = 0; i < count && Root.NeedsFrame; i++)
            {
                Root.RunFrame();
            }
        }

        public void Resize(float width, float height)
        {
            Pipeline.SetViewport(new Size(width, height), 1f);
            for (int i = 0; i < 6; i++)
            {
                Root.RunFrame();
            }
        }
    }

    private static AppSettings ChineseSettings()
    {
        var settings = new AppSettings();
        settings.Language.Preference = LanguagePreference.SimplifiedChinese;
        return settings;
    }

    private static AppSettings ChineseAppsSettings()
    {
        AppSettings settings = ChineseSettings();
        settings.ProcessTable.ViewMode = ProcessViewMode.Apps;
        return settings;
    }

    private static AppSettings ChineseAppsSectionsSettings()
    {
        AppSettings settings = ChineseAppsSettings();
        settings.ProcessTable.PartitionMode = ProcessPartitionMode.Sections;
        return settings;
    }

    private static ProcessTable CreateTable(ProcessViewRow[] rows, ProcessViewMode mode = ProcessViewMode.List, string? search = null)
    {
        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(1000);
        ProcessViewRow[] view = rows.Length > 0
            ? rows
            : ProcessViewLogic.BuildView(data, search, ProcessSort.Default, mode);
        return new ProcessTable
        {
            Rows = view,
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
    }

    [Test]
    public async Task ProcessTable_realizes_only_visible_rows_for_1000_rows()
    {
        var table = CreateTable([]);
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Element extent = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-spacer"))).HasSingleItem();

        await Assert.That(items.Count).IsBetween(1, 40);
        await Assert.That(extent.GetBoundingClientRect().Height).IsCloseTo(32_000f, 1f);
        await Assert.That(items.Any(e => (e.GetAttribute("aria-label") ?? string.Empty).Contains("Blender", StringComparison.Ordinal))).IsTrue();
        await Assert.That(host.Root.RootElement.TextContent).Contains("CPU").WithComparison(StringComparison.Ordinal);
        await Assert.That(table.LastPaintedRows).IsBetween(1, 40);
        await Assert.That(table.LastPaintedHeatCells).IsGreaterThan(0);
    }

    [Test]
    public async Task ProcessTable_scrolling_to_end_realizes_last_row()
    {
        var table = CreateTable([]);
        var host = new UiHost(table);

        table.ScrollController.JumpTo(0, table.ScrollController.MaxOffset.Y);
        host.RunFrames();

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        await Assert.That(items).Contains(e => e.GetAttribute("aria-posinset") == "1000");
        await Assert.That(items.Count).IsBetween(1, 40);
    }

    [Test]
    public async Task ProcessTable_semantic_rows_stay_unique_after_rebuild_at_scrolled_offset()
    {
        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(1000);
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
        var wrapper = new RebuildHost(view);
        var host = new UiHost(wrapper);

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        scroll.ScrollController.JumpTo(0, 4000);
        host.RunFrames(4);
        wrapper.Version.Value = 1;
        host.RunFrames(8);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        int[] positions = items.Select(e => int.Parse(e.GetAttribute("aria-posinset") ?? "0", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        await Assert.That(positions.Length).IsBetween(1, 40);
        await Assert.That(positions.Distinct().Count()).IsEqualTo(positions.Length);
        await Assert.That(positions.Min()).IsBetween(120, 130);
    }

    [Test]
    public async Task Process_table_incremental_snapshot_refresh_updates_summary_and_labels_without_rebuilding()
    {
        var time = new HeadlessTimeProvider();
        var source = new IncrementalStatsProcessSource(time);
        AppRuntime runtime = CreateRuntime(snapshotSource: source, timeProvider: time);
        await runtime.Sampler.SampleOnceAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        AppSettings settings = ChineseSettings();
        settings.ProcessTable.ViewMode = ProcessViewMode.List;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        string SummaryText() => host.FindAll(e => HasClassToken(e, "wt-head-summary"))[0].TextContent;
        string RowLabels() => string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(SummaryText()).IsEqualTo("20%");
        string firstLabels = RowLabels();
        await Assert.That(firstLabels).Contains("demo.exe").WithComparison(StringComparison.Ordinal);
        long tableBuildBytes = runtime.Meters.TableBuildAllocatedBytes;

        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot();
        host.RunFrames(20);

        await Assert.That(SummaryText()).IsEqualTo("60%").Because("bound header summaries refresh without a table rebuild");
        string secondLabels = RowLabels();
        await Assert.That(secondLabels).IsNotEqualTo(firstLabels).Because("semantic row labels are patched with fresh metrics");
        await Assert.That(runtime.Meters.TableBuildAllocatedBytes).IsEqualTo(tableBuildBytes).Because("metric-only snapshots take the incremental path");
        await Assert.That(host.FindAll(e => e.GetAttribute("part") == "item").Count).IsEqualTo(2);

        // Structural changes still rebuild the table header/body once.
        model.ToggleSort(ProcessColumnKey.Memory);
        host.RunFrames(20);
        await Assert.That(runtime.Meters.TableBuildAllocatedBytes).IsGreaterThan(tableBuildBytes);
    }

    [Test]
    public async Task E13_data_boundary_preserves_explicit_data_and_loc_cache_stays_bounded()
    {
        Loc.Use(LanguagePreference.English);
        try
        {
            await Assert.That(Loc.TranslateFor(LanguagePreference.English, "发现新版本 " + Loc.Data("启动")))
                .IsEqualTo("New version 启动 available");
            await Assert.That(Loc.TranslateFor(LanguagePreference.English, "命令行包含 " + Loc.Data("应用")))
                .IsEqualTo("Command line contains 应用");
            await Assert.That(Loc.TranslateFor(LanguagePreference.English, "Headphones，音频，11:22:33:44:55:66，已连接，电量 —"))
                .IsEqualTo("Headphones, Audio, 11:22:33:44:55:66, Connected, Battery —").Because("unmarked nested UI labels still translate");

            Parallel.For(0, 8, worker =>
            {
                for (int i = 0; i < 1500; i++)
                {
                    string text = "unique-" + worker.ToString(CultureInfo.InvariantCulture) + "-" + i.ToString(CultureInfo.InvariantCulture);
                    _ = Loc.TranslateFor(LanguagePreference.English, text);
                }
            });
            await Assert.That(Loc.CacheEntryCount).IsLessThanOrEqualTo(8192);
        }
        finally
        {
            Loc.Use(LanguagePreference.SimplifiedChinese);
        }

        await Assert.That(Loc.IsEnglish).IsFalse();
    }

    [Test]
    public async Task E13_language_switch_restores_locale_in_finally_after_exception()
    {
        Loc.Use(LanguagePreference.English);
        try
        {
            await Assert.That(Loc.T("进程", "col")).IsEqualTo("Process");
            throw new InvalidOperationException("simulated rendering failure");
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            Loc.Use(LanguagePreference.SimplifiedChinese);
        }

        await Assert.That(Loc.IsEnglish).IsFalse();
        await Assert.That(Loc.T("进程")).IsEqualTo("进程");
        await Assert.That(Loc.TranslateFor(LanguagePreference.English, "进程")).IsEqualTo("Processes");
    }

    [Test]
    public async Task E13_service_and_startup_data_nodes_remain_verbatim_in_english_ui()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("启动", "应用", "描述", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Alpha.exe", "启动组", [], [], false, false));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("应用", "启动", "应用", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Alpha.exe\" --run", @"C:\Alpha.exe", false, false, "HKCU\\Run"));
        AppRuntime runtime = CreateRuntime(services: services, startup: startup);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Language.Preference = LanguagePreference.English;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);
        string servicePage = host.Root.RootElement.TextContent;
        await Assert.That(servicePage).Contains("Services").WithComparison(StringComparison.Ordinal);
        await Assert.That(servicePage).Contains("启动").WithComparison(StringComparison.Ordinal);
        await Assert.That(servicePage).Contains("应用").WithComparison(StringComparison.Ordinal);

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);
        string startupPage = host.Root.RootElement.TextContent;
        await Assert.That(startupPage).Contains("Startup").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupPage).Contains("应用").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupPage).Contains("启动").WithComparison(StringComparison.Ordinal);
        Loc.Use(LanguagePreference.SimplifiedChinese);
    }

    [Test]
    public async Task E13_aria_cache_tracks_language_sensitive_mode_and_view_version()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Loc.Use(LanguagePreference.SimplifiedChinese);
        try
        {
            ProcessRow[] data = ProcessRowFactory.CreateSynthetic(4);
            data[0] = data[0] with { Name = "demo.exe", Path = @"C:\Secret\demo.exe", CommandLine = "--token secret", UserName = "Alice" };
            ProcessViewRow[] rows = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
            ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Status, ProcessColumnKey.Path, ProcessColumnKey.UserName, ProcessColumnKey.Memory];
            var table = new ProcessTable
            {
                Model = model,
                Rows = rows,
                Columns = columns,
                Selected = new HashSet<ProcessKey>(),
                RowHeight = 32,
                Widths = new Dictionary<ProcessColumnKey, double>(),
            };
            var tableHost = new UiHost(new TableHost(table), 1240, 800);
            tableHost.RunFrames(20);
            string LabelText() => string.Join('\n', tableHost.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
            string firstLabels = LabelText();
            await Assert.That(firstLabels).Contains(@"C:\Secret\demo.exe").WithComparison(StringComparison.Ordinal);
            await Assert.That(table.Painter.CacheUsesSensitive).IsTrue();
            await Assert.That(table.Painter.CacheUsesEnglish).IsFalse();
            await Assert.That(table.Painter.CacheViewVersion).IsEqualTo(table.BuildCount);

            model.UpdateSettings(s => s.Privacy.ShowSensitiveInfo = false);
            SyncStandaloneTable(table, model, rows, columns);
            tableHost.RunFrames(20);
            string maskedLabels = LabelText();
            await Assert.That(maskedLabels).Contains(Loc.T("已脱敏")).WithComparison(StringComparison.Ordinal);
            await Assert.That(maskedLabels).DoesNotContain(@"C:\Secret\demo.exe").Because("sensitive fields in ARIA labels follow the privacy switch");
            await Assert.That(table.Painter.CacheUsesSensitive).IsFalse();

            model.UpdateSettings(s => s.Language.Preference = LanguagePreference.English);
            Loc.Use(LanguagePreference.English);
            SyncStandaloneTable(table, model, rows, columns);
            tableHost.RunFrames(20);
            string englishLabels = LabelText();
            await Assert.That(englishLabels).Contains("Running").WithComparison(StringComparison.Ordinal);
            await Assert.That(table.Painter.CacheUsesEnglish).IsTrue();
            await Assert.That(table.Painter.CacheViewVersion).IsEqualTo(table.BuildCount);
            await Assert.That(table.Painter.TextCacheCount).IsLessThanOrEqualTo(256);
            model.UpdateSettings(s => s.Privacy.ShowSensitiveInfo = true);
        }
        finally
        {
            Loc.Use(LanguagePreference.SimplifiedChinese);
        }
    }

    [Test]
    public async Task E15_group_aria_follows_percent_mode_and_visible_columns()
    {
        const double MiB = 1024d * 1024d;
        ProcessRow[] data =
        [
            new(new ProcessKey(900, 10_900), "app.exe", "运行中", 10, 128 * MiB, 1 * MiB, 2, 0, ProcessPowerLevel.Medium,
                Path: @"C:\Apps\app.exe", GroupName: "Demo", DisplayName: "Demo", ApplicationName: "Demo",
                HasVisibleWindow: true, Flags: ProcessFlags.HasVisibleWindow),
            new(new ProcessKey(901, 10_901), "app.exe", "运行中", 30, 128 * MiB, 0, 2, 0, ProcessPowerLevel.Low,
                Path: @"C:\Apps\app.exe", GroupName: "Demo", ParentPid: 900, DisplayName: "渲染进程", ApplicationName: "Demo"),
        ];
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(view.Any(r => r.IsGroup)).IsTrue().Because("two processes with the same executable form an application group");

        ProcessTable CreateTable(ProcessColumnKey[] columns, bool percent)
        {
            AppRuntime runtime = CreateRuntime();
            var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
            var host = new UiHost(page, 1240, 800);
            page.RefreshNow();
            host.RunFrames(10);
            AppModel model = page.Model!;
            model.AutoSave = false;
            ProcessTable table = new()
            {
                Model = model,
                Rows = view,
                Columns = columns,
                Selected = new HashSet<ProcessKey>(),
                RowHeight = 32,
                ResourcePercentMode = percent,
                TotalMemoryBytes = 1024 * MiB,
                TotalNetworkCapacityMbps = 1000,
                Summary = new TableSummary(0, 0, 0, 0, 0) { NetworkCapacityMbps = 1000 },
                Widths = new Dictionary<ProcessColumnKey, double>(),
            };
            return table;
        }

        string GroupLabel(ProcessTable table)
        {
            var tableHost = new UiHost(new TableHost(table), 1240, 800);
            tableHost.RunFrames(20);
            return tableHost.FindAll(e => e.GetAttribute("part") == "item")
                .Select(e => e.GetAttribute("aria-label") ?? string.Empty)
                .First(label => label.Contains("分组", StringComparison.Ordinal));
        }

        ProcessColumnKey[] fullColumns = [ProcessColumnKey.Name, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network, ProcessColumnKey.Status];
        string percentLabel = GroupLabel(CreateTable(fullColumns, percent: true));
        await Assert.That(percentLabel).Contains("内存 25.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(percentLabel).Contains("磁盘列保持实际读写吞吐").WithComparison(StringComparison.Ordinal);
        await Assert.That(percentLabel).Contains("网络 0.4%").WithComparison(StringComparison.Ordinal);

        string actualLabel = GroupLabel(CreateTable(fullColumns, percent: false));
        await Assert.That(actualLabel).Contains("内存 256.0 MB").WithComparison(StringComparison.Ordinal);
        await Assert.That(actualLabel).DoesNotContain("磁盘列保持实际读写吞吐").WithComparison(StringComparison.Ordinal);
        await Assert.That(actualLabel).DoesNotContain("0.4%").WithComparison(StringComparison.Ordinal);

        ProcessColumnKey[] visibleColumns = [ProcessColumnKey.Name, ProcessColumnKey.Memory];
        string trimmedLabel = GroupLabel(CreateTable(visibleColumns, percent: true));
        await Assert.That(trimmedLabel).Contains("内存 25.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(trimmedLabel).DoesNotContain("磁盘").WithComparison(StringComparison.Ordinal);
        await Assert.That(trimmedLabel).DoesNotContain("网络").WithComparison(StringComparison.Ordinal);
        await Assert.That(trimmedLabel).DoesNotContain("状态").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task E15_header_keyboard_supports_tab_sort_and_alt_shift_reorder()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Element MemoryHeader() => host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Element MemoryResizer() => MemoryHeader().Children.First(e => HasClass(e, "wt-col-resizer"));

        Element initialHeader = MemoryHeader();
        await Assert.That(initialHeader.GetAttribute("role")).IsEqualTo("columnheader");
        await Assert.That(initialHeader.GetAttribute("tabindex")).IsEqualTo("0");
        await Assert.That(MemoryResizer().GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(MemoryResizer().GetAttribute("tabindex")).IsEqualTo("0");

        MemoryHeader().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.Enter, "Enter", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(ProcessColumnKey.Memory);
        bool descendingAfterEnter = model.Ui.Peek().Sort.Descending;
        await Assert.That(MemoryHeader().GetAttribute("aria-sort")).IsEqualTo(descendingAfterEnter ? "descending" : "ascending");

        MemoryHeader().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.Space, " ", " ");
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(ProcessColumnKey.Memory);
        await Assert.That(model.Ui.Peek().Sort.Descending).IsNotEqualTo(descendingAfterEnter).Because("Space toggles sort direction like Enter");

        int beforeIndex = model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory);
        MemoryHeader().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowLeft, "ArrowLeft", string.Empty, KeyModifiers.Alt | KeyModifiers.Shift);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory)).IsEqualTo(beforeIndex - 1).Because("Alt+Shift+ArrowLeft moves the focused header left");

        MemoryHeader().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty, KeyModifiers.Alt | KeyModifiers.Shift);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory)).IsEqualTo(beforeIndex).Because("Alt+Shift+ArrowRight moves the focused header right");

        model.UpdateSettings(s => s.Appearance.ReduceMotion = true);
        host.RunFrames(10);
        MemoryHeader().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowLeft, "ArrowLeft", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(ProcessColumnKey.Memory).Because("plain arrows leave sorting untouched");
    }

    [Test]
    public async Task E15_column_resizer_updates_aria_on_keyboard_and_pointer_drag()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Element CpuHeader() => host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element CpuResizer() => CpuHeader().Children.First(e => HasClass(e, "wt-col-resizer"));
        double defaultWidth = ProcessColumnLayout.DefaultWidth(ProcessColumnKey.Cpu);
        string defaultText = Math.Round(defaultWidth).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(CpuResizer().GetAttribute("aria-valuenow")).IsEqualTo(defaultText);
        await Assert.That(CpuResizer().GetAttribute("aria-label")).Contains($"当前 {defaultText} 像素").WithComparison(StringComparison.Ordinal);

        CpuResizer().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty);
        host.RunFrames(20);
        double step = ResizeConstraints.SplitterStep;
        double afterArrow = defaultWidth + step;
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsCloseTo(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Cpu, afterArrow), 1d);
        await Assert.That(CpuResizer().GetAttribute("aria-valuenow")).IsEqualTo(Math.Round(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Cpu, afterArrow)).ToString("0", System.Globalization.CultureInfo.InvariantCulture));

        CpuResizer().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty, KeyModifiers.Shift);
        host.RunFrames(20);
        double afterShift = afterArrow + ResizeConstraints.SplitterLargeStep;
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsCloseTo(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Cpu, afterShift), 1d);
        await Assert.That(CpuResizer().GetAttribute("aria-valuenow")).IsEqualTo(Math.Round(ProcessColumnLayout.ClampWidth(ProcessColumnKey.Cpu, afterShift)).ToString("0", System.Globalization.CultureInfo.InvariantCulture));

        CpuResizer().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.Home, "Home", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Cpu)).IsFalse().Because("Home resets the column width");
        await Assert.That(CpuResizer().GetAttribute("aria-valuenow")).IsEqualTo(defaultText);

        CpuResizer().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.Space, " ", " ");
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Cpu)).IsFalse();

        Rect handle = CpuResizer().GetBoundingClientRect();
        double x = handle.Left + (handle.Width / 2d);
        double y = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x + 40, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(10);
        string duringText = CpuResizer().GetAttribute("aria-valuenow") ?? string.Empty;
        await Assert.That(duringText).IsNotEqualTo(defaultText).Because("aria-valuenow follows the live drag width");
        await Assert.That(CpuResizer().GetAttribute("aria-label")).Contains($"当前 {duringText} 像素").WithComparison(StringComparison.Ordinal);
        await Assert.That(Convert.ToDouble(duringText, System.Globalization.CultureInfo.InvariantCulture)).IsGreaterThan(defaultWidth + 20d);

        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames(10);
        await Assert.That(CpuResizer().GetAttribute("aria-valuenow")).IsEqualTo(defaultText).Because("Escape restores the pre-drag aria value");
        SendPointer(host, RawPointerEventType.Up, x + 40, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Cpu)).IsFalse();
    }

    [Test]
    public async Task E15_section_rows_share_column_drag_offset_and_skip_dragged_column()
    {
        const double MiB = 1024d * 1024d;
        ProcessRow[] data =
        [
            new(new ProcessKey(910, 10_910), "app.exe", "运行中", 12, 128 * MiB, 2 * MiB, 4, 5, ProcessPowerLevel.High,
                Path: @"C:\Apps\app.exe", GroupName: "Demo", DisplayName: "Demo", ApplicationName: "Demo",
                HasVisibleWindow: true, Flags: ProcessFlags.HasVisibleWindow),
            new(new ProcessKey(911, 10_911), "app.exe", "运行中", 4, 64 * MiB, 0, 0, 1, ProcessPowerLevel.Low,
                Path: @"C:\Apps\app.exe", GroupName: "Demo", ParentPid: 910, DisplayName: "渲染进程", ApplicationName: "Demo"),
            new(new ProcessKey(912, 10_912), "worker.exe", "运行中", 6, 256 * MiB, 1 * MiB, 0, 2, ProcessPowerLevel.Medium,
                Path: @"C:\Apps\worker.exe", GroupName: "Worker", DisplayName: "Worker", ApplicationName: "Worker"),
            new(new ProcessKey(913, 10_913), "svchost.exe", "运行中", 1, 32 * MiB, 0, 0, 0, ProcessPowerLevel.Low,
                Path: @"C:\Windows\System32\svchost.exe", GroupName: "svchost", DisplayName: "svchost", ApplicationName: "svchost"),
        ];
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.Apps);
        await Assert.That(view.Any(r => r.IsSection)).IsTrue().Because("section partition view includes section header rows");
        await Assert.That(view.Any(r => r.IsProcess || r.IsGroup)).IsTrue();

        ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Status, ProcessColumnKey.Cpu, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network];
        var table = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            Widths = new Dictionary<ProcessColumnKey, double>(),
        };
        var host = new UiHost(new TableHost(table), 1240, 800);
        host.RunFrames(20);
        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        const int frameHeight = 800;
        byte[] before = RenderFrame(host, 1240, frameHeight);

        Element CpuHeader() => host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element MemoryHeader() => host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Rect cpuRect = CpuHeader().GetBoundingClientRect();
        Rect memoryRect = MemoryHeader().GetBoundingClientRect();
        double startX = cpuRect.Left + (cpuRect.Width / 2d);
        double startY = cpuRect.Top + (cpuRect.Height / 2d);
        double endX = memoryRect.Right + 12d;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 8, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, endX, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(30);

        await Assert.That(table.Painter.LastSectionDraggedCells).IsGreaterThan(0).Because("visible section rows redraw the dragged column at the shared preview offset");
        await Assert.That(table.Painter.LastDataDraggedCells).IsGreaterThan(0).Because("visible data rows also redraw the dragged column");
        await Assert.That(Math.Abs(table.Painter.LastDragOffsetX - table.DragColumnOffsetX)).IsLessThan(0.001d).Because("section and data rows use the same offset");
        await Assert.That(Math.Abs(table.DragColumnOffsetX)).IsGreaterThan(1d);

        byte[] during = RenderFrame(host, 1240, frameHeight);
        Rect movedCpu = CpuHeader().GetBoundingClientRect();
        double rowTop = scrollRect.Top;
        double rowBottom = scrollRect.Top + 32d;
        int diffsInPreviewCell = 0;
        int x0 = (int)Math.Floor(movedCpu.Left + 2d);
        int x1 = (int)Math.Ceiling(movedCpu.Right - 2d);
        int y0 = (int)Math.Floor(rowTop + 2d);
        int y1 = (int)Math.Ceiling(rowBottom - 2d);
        for (int py = Math.Max(0, y0); py < Math.Min(frameHeight, y1); py++)
        {
            for (int px = Math.Max(0, x0); px < Math.Min(1240, x1); px++)
            {
                int offset = ((py * 1240) + px) * 4;
                if (before[offset] != during[offset] || before[offset + 1] != during[offset + 1] || before[offset + 2] != during[offset + 2])
                {
                    diffsInPreviewCell++;
                }
            }
        }

        await Assert.That(diffsInPreviewCell).IsGreaterThan(0).Because("the dragged column preview is painted over the section row band instead of leaving a gap");
        SendPointer(host, RawPointerEventType.Up, endX, startY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
    }

    [Test]
    public async Task Status_column_widths_fit_english_high_contrast_badges_at_150_percent_dpi()
    {
        // Segoe UI 10px semibold measures "Efficiency mode" at 79 px and "Not responding" at 78 px
        // in GDI; the badge text budget is width - 32 (left offset 10, pill padding 14, right margin 8).
        double defaultTextBudget = ProcessColumnLayout.DefaultWidth(ProcessColumnKey.Status) - 32d;
        double minTextBudget = ProcessColumnLayout.MinWidth(ProcessColumnKey.Status) - 32d;
        await Assert.That(defaultTextBudget).IsGreaterThanOrEqualTo(96d)
            .Because("the default 128 px status column leaves 96 px for English badges versus the measured 79 px");
        await Assert.That(minTextBudget).IsGreaterThanOrEqualTo(80d)
            .Because("the minimum 112 px status column still fits the measured 79 px badge text");
        foreach (double viewport in new[] { 800d, 960d, 1240d, 1860d })
        {
            ProcessTableColumnsLayout layout = ProcessTableLayout.Compute(ProcessRow.DefaultColumns, null, viewport);
            int statusIndex = Array.IndexOf(layout.Columns, ProcessColumnKey.Status);
            await Assert.That(statusIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(layout.Widths[statusIndex]).IsGreaterThanOrEqualTo(ProcessColumnLayout.MinWidth(ProcessColumnKey.Status) - 0.01d)
                .Because($"the status column never shrinks below its readable minimum at viewport {viewport}");
        }

        Loc.Use(LanguagePreference.English);
        try
        {
            AppRuntime runtime = CreateRuntime();
            await runtime.Sampler.SampleOnceAsync();
            await runtime.Sampler.SampleOnceAsync();
            AppSettings settings = ChineseSettings();
            settings.Language.Preference = LanguagePreference.English;
            settings.Appearance.HighContrast = true;
            var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
            var pageHost = new UiHost(page, 1240, 800);
            page.RefreshNow();
            pageHost.RunFrames(20);
            AppModel model = page.Model!;
            model.AutoSave = false;

            ProcessRow[] data =
            [
                new(new ProcessKey(950, 10_950), "efficient.exe", "效率模式", 1, 1024, 0, 0, 0, ProcessPowerLevel.Low,
                    IsEfficiencyMode: true, Flags: ProcessFlags.EfficiencyMode),
                new(new ProcessKey(951, 10_951), "suspended.exe", "已挂起", 1, 1024, 0, 0, 0, ProcessPowerLevel.Low,
                    IsSuspended: true, Flags: ProcessFlags.Suspended),
                new(new ProcessKey(952, 10_952), "responding.exe", "运行中", 1, 1024, 0, 0, 0, ProcessPowerLevel.Low),
            ];
            ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
            var table = new ProcessTable
            {
                Model = model,
                Rows = view,
                Columns = ProcessRow.DefaultColumns,
                Selected = new HashSet<ProcessKey>(),
                RowHeight = 32,
                TotalMemoryBytes = 1024d * 1024 * 1024,
            };
            SyncStandaloneTable(table, model, view, [.. ProcessRow.DefaultColumns]);
            var host = new UiHost(new TableHost(table), 1240, 800);
            host.RunFrames(20);
            List<Element> headers = host.FindAll(e => HasClass(e, "wt-pt-head-cell"));
            await Assert.That(headers.Count).IsEqualTo(ProcessRow.DefaultColumns.Count);
            Element statusHeader = headers[1];
            await Assert.That((double)statusHeader.GetBoundingClientRect().Width).IsGreaterThanOrEqualTo(minTextBudget + 30d)
                .Because("150% DPI logical layout keeps the full status column width");
            string labels = string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
            await Assert.That(labels).Contains("Efficiency mode").WithComparison(StringComparison.Ordinal);
            await Assert.That(labels).Contains("Suspended").WithComparison(StringComparison.Ordinal);
            byte[] pixels = RenderFrame(host, 1240, 800);
            await Assert.That(pixels.Any(value => value != 255)).IsTrue().Because("light high-contrast badges paint into the software frame");
        }
        finally
        {
            Loc.Use(LanguagePreference.SimplifiedChinese);
        }
    }

    private static void SyncStandaloneTable(ProcessTable table, AppModel model, ProcessViewRow[] rows, ProcessColumnKey[] columns)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        TableSummary summary = TableSummary.FromSystem(snapshot.System);
        double totalMemory = snapshot.System.Memory.TotalBytes.HasValue ? snapshot.System.Memory.TotalBytes.Value : 0d;
        table.Sync(
            model,
            rows,
            model.Ui.Peek(),
            columns,
            32,
            summary,
            totalMemory,
            summary.NetworkCapacityMbps,
            false,
            false,
            AccentColor.System);
    }

    [Test]
    public async Task Shell_page_forwards_root_frame_requests_to_native_redraw_hook()
    {
        AppRuntime runtime = CreateRuntime();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        page.Model!.AutoSave = false;
        int redrawRequests = 0;
        page.RequestNativeRedraw = () => redrawRequests++;
        page.Model.SetPage(AppPage.Performance);
        host.RunFrames(10);

        await Assert.That(redrawRequests).IsGreaterThan(0).Because("software-rendered interactions must reach the native redraw hook before the next snapshot tick");
    }

    [Test]
    public async Task List_view_reuses_order_for_unrelated_metrics_and_rebuilds_on_sort_key_changes()
    {
        var time = new HeadlessTimeProvider();
        var source = new IncrementalStatsProcessSource(time);
        AppRuntime runtime = CreateRuntime(snapshotSource: source, timeProvider: time);
        await runtime.Sampler.SampleOnceAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        AppSettings settings = ChineseSettings();
        settings.ProcessTable.ViewMode = ProcessViewMode.List;
        settings.ProcessTable.GroupingMode = ProcessGroupingMode.ExecutableName;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.SetSort(new ProcessSort(ProcessColumnKey.Name, Descending: false));
        ProcessViewRow[] first = model.BuildViewRows();
        int rebuilds = model.ViewRebuildCount;
        int reuses = model.ViewOrderReuseCount;

        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        ProcessViewRow[] reused = model.BuildViewRows();
        await Assert.That(model.ViewRebuildCount).IsEqualTo(rebuilds).Because("metrics-only refresh sorted by Name reuses the cached List order");
        await Assert.That(model.ViewOrderReuseCount).IsEqualTo(reuses + 1);
        ProcessViewRow[] expected = ProcessViewLogic.BuildView(
            model.Snapshot.Peek().Rows,
            null,
            new ProcessSort(ProcessColumnKey.Name, Descending: false),
            ProcessViewMode.List,
            model.Ui.Peek().CollapsedGroups,
            null,
            ProcessGroupingMode.ExecutableName,
            settings.ProcessTable.PartitionMode,
            model.Ui.Peek().ExpandedGroups,
            model.Ui.Peek().ExpandedProcesses);
        static string Signature(ProcessViewRow[] rows) =>
            string.Join('|', rows.Select(r => $"{r.Key.Pid}:{r.Row.CpuPercent}:{r.Row.MemoryBytes}:{r.Row.ThreadCount}:{r.Row.HandleCount}:{r.Row.GpuPercent}"));
        await Assert.That(Signature(reused)).IsEqualTo(Signature(expected)).Because("reused order stays element-for-element identical to a fresh sort");
        await Assert.That(reused.Length).IsEqualTo(first.Length);

        // Sorting by a metric whose values changed must rebuild instead of reusing stale order.
        model.SetSort(new ProcessSort(ProcessColumnKey.Cpu, Descending: true));
        _ = model.BuildViewRows();
        int cpuRebuilds = model.ViewRebuildCount;
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        _ = model.BuildViewRows();
        await Assert.That(model.ViewRebuildCount).IsGreaterThan(cpuRebuilds);

        // Active search keeps the full filter path; disabling reuse is the rollback switch.
        model.SetSort(new ProcessSort(ProcessColumnKey.Name, Descending: false));
        model.SetSearch("demo");
        _ = model.BuildViewRows();
        int searchRebuilds = model.ViewRebuildCount;
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        _ = model.BuildViewRows();
        await Assert.That(model.ViewRebuildCount).IsGreaterThan(searchRebuilds);

        model.SetSearch(string.Empty);
        _ = model.BuildViewRows();
        model.ListOrderReuseEnabled = false;
        int disabledRebuilds = model.ViewRebuildCount;
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        _ = model.BuildViewRows();
        await Assert.That(model.ViewRebuildCount).IsGreaterThan(disabledRebuilds);
    }

    private sealed class RebuildHost : Component
    {
        private readonly ProcessViewRow[] _rows;

        public RebuildHost(ProcessViewRow[] rows) => _rows = rows;

        public State<int> Version { get; } = new(0);

        protected override Node Build()
        {
            _ = Version.Value;
            return new Div
            {
                Children =
                [
                    new ProcessTable
                    {
                        Rows = (ProcessViewRow[])_rows.Clone(),
                        Columns = ProcessRow.DefaultColumns,
                        Selected = new HashSet<ProcessKey>(),
                        RowHeight = 32,
                    },
                ],
            };
        }
    }

    [Test]
    public async Task ProcessTable_search_reduces_realized_range()
    {
        var table = CreateTable([], ProcessViewMode.List, "Blender #0001");
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        await Assert.That(items).HasSingleItem();
        await Assert.That(items[0].GetAttribute("aria-label")).Contains("Blender #0001").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task ProcessTable_search_hint_explains_command_line_hit_on_group_and_root()
    {
        const string MarkTextExe = @"C:\Users\Demo\AppData\Local\Programs\marktext\marktext.exe";
        var rows = new ProcessRow[]
        {
            new(new ProcessKey(800, 10_800), "marktext.exe", "运行中", 0, 100, 0, 0, 0, null,
                Path: MarkTextExe, GroupName: "MarkText", DisplayName: "MarkText", ApplicationName: "MarkText",
                HasVisibleWindow: true, Flags: ProcessFlags.HasVisibleWindow,
                CommandLine: "\"" + MarkTextExe + "\" \"C:\\Demo\\projects\\wintask\\README.md\""),
            new(new ProcessKey(801, 10_801), "marktext.exe", "运行中", 0, 50, 0, 0, 0, null,
                Path: MarkTextExe, GroupName: "MarkText", ParentPid: 800, DisplayName: "页面渲染器", ApplicationName: "MarkText",
                CommandLine: "\"" + MarkTextExe + "\" --type=renderer"),
            new(new ProcessKey(900, 10_900), "WinTask.exe", "运行中", 0, 80, 0, 0, 0, null,
                Path: @"C:\Users\Demo\Downloads\WinTask.exe", GroupName: "WinTask", DisplayName: "WinTask", ApplicationName: "WinTask",
                HasVisibleWindow: true, Flags: ProcessFlags.HasVisibleWindow,
                CommandLine: "\"C:\\Users\\Demo\\Downloads\\WinTask.exe\""),
        };
        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, "wintask", ProcessSort.Default, ProcessViewMode.Apps);
        var table = new ProcessTable
        {
            Rows = view,
            SearchText = "wintask",
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("MarkText (marktext.exe) 分组").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("命令行包含 wintask").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("页面渲染器 (marktext.exe)，PID 801").WithComparison(StringComparison.Ordinal);
        string rendererLabel = items.Select(e => e.GetAttribute("aria-label") ?? string.Empty)
            .First(label => label.Contains("PID 801", StringComparison.Ordinal));
        await Assert.That(rendererLabel).DoesNotContain("命令行包含 wintask").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task ProcessTable_hovering_search_hit_renders_detail_card_below_group()
    {
        const string MarkTextExe = @"C:\Users\Demo\AppData\Local\Programs\marktext\marktext.exe";
        var rows = new ProcessRow[]
        {
            new(new ProcessKey(800, 10_800), "marktext.exe", "运行中", 0, 100, 0, 0, 0, null,
                Path: MarkTextExe, GroupName: "MarkText", DisplayName: "MarkText", ApplicationName: "MarkText",
                HasVisibleWindow: true, Flags: ProcessFlags.HasVisibleWindow,
                CommandLine: "\"" + MarkTextExe + "\" \"C:\\Demo\\projects\\wintask\\README.md\""),
            new(new ProcessKey(801, 10_801), "marktext.exe", "运行中", 0, 50, 0, 0, 0, null,
                Path: MarkTextExe, GroupName: "MarkText", ParentPid: 800, DisplayName: "页面渲染器", ApplicationName: "MarkText",
                CommandLine: "\"" + MarkTextExe + "\" --type=renderer"),
        };
        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, "wintask", ProcessSort.Default, ProcessViewMode.Apps);
        var table = new ProcessTable
        {
            Rows = view,
            SearchText = "wintask",
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var host = new UiHost(table);
        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        byte[] before = RenderFrame(host);

        SendPointer(
            host,
            RawPointerEventType.Move,
            scrollRect.Left + 220,
            scrollRect.Top + (32 * 1.5),
            PointerButtons.None,
            PointerButtons.None);
        host.RunFrames(4);
        byte[] after = RenderFrame(host);

        int rowBelowTop = (int)Math.Floor(scrollRect.Top + 32 * 2);
        int rowBelowBottom = (int)Math.Floor(scrollRect.Top + 32 * 3);
        int diff = 0;
        for (int y = rowBelowTop; y < rowBelowBottom; y++)
        {
            for (int x = 0; x < 520; x++)
            {
                int offset = (y * 1240 + x) * 4;
                if (before[offset] != after[offset] || before[offset + 1] != after[offset + 1] || before[offset + 2] != after[offset + 2])
                {
                    diff++;
                }
            }
        }

        await Assert.That(diff).IsGreaterThan(500);
    }

    [Test]
    public async Task ProcessTable_apps_view_renders_group_headers_and_aggregates()
    {
        var table = CreateTable([], ProcessViewMode.Apps);
        var host = new UiHost(table);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        await Assert.That(items.Count).IsBetween(1, 60);
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("ZCode").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("100 个进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("运行中").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task ProcessTable_renders_heat_cells_and_column_resizers()
    {
        var table = CreateTable([], ProcessViewMode.List);
        var host = new UiHost(table);

        List<Element> resizers = host.FindAll(e => HasClass(e, "wt-col-resizer"));
        await Assert.That(resizers.Count).IsEqualTo(ProcessRow.DefaultColumns.Count);
        await Assert.That(resizers).Contains(e => e.GetAttribute("aria-valuenow") is not null);
        await Assert.That(table.LastPaintedHeatCells).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-surface")).Count).IsEqualTo(1);
    }

    [Test]
    public async Task ProcessTable_heat_cells_use_resource_color_families_and_band_intensity()
    {
        const long Gb = 1024L * 1024 * 1024;
        var high = new ProcessRow(new ProcessKey(1, 1001), "A-high.exe", "正在运行", 80, 3 * Gb, 60L * 1024 * 1024, 20, 60, ProcessPowerLevel.High);
        var zero = new ProcessRow(new ProcessKey(2, 1002), "B-zero.exe", "正在运行", 0, 0, 0, 0, 0, ProcessPowerLevel.Low);
        ProcessViewRow[] view = ProcessViewLogic.BuildView([high, zero], null, new ProcessSort(ProcessColumnKey.Name, Descending: false), ProcessViewMode.List);
        ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Cpu, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network, ProcessColumnKey.Gpu];
        var table = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            TotalMemoryBytes = 8 * Gb,
        };
        var host = new UiHost(table);
        byte[] pixels = RenderFrame(host);
        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        List<Element> headers = host.FindAll(e => HasClassToken(e, "wt-pt-head-cell"));
        await Assert.That(headers.Count).IsEqualTo(columns.Length);
        int highY = (int)MathF.Floor(scrollRect.Top + 16f);
        int zeroY = (int)MathF.Floor(scrollRect.Top + 32f + 16f);

        (byte R, byte G, byte B) CellColor(ProcessColumnKey key, int y)
        {
            int index = Array.IndexOf(columns, key);
            int x = (int)MathF.Floor(headers[index].GetBoundingClientRect().Left + 4f);
            int offset = ((y * 1240) + x) * 4;
            return (pixels[offset], pixels[offset + 1], pixels[offset + 2]);
        }

        (byte R, byte G, byte B) cpu = CellColor(ProcessColumnKey.Cpu, highY);
        (byte R, byte G, byte B) memory = CellColor(ProcessColumnKey.Memory, highY);
        (byte R, byte G, byte B) disk = CellColor(ProcessColumnKey.Disk, highY);
        (byte R, byte G, byte B) network = CellColor(ProcessColumnKey.Network, highY);
        (byte R, byte G, byte B) gpu = CellColor(ProcessColumnKey.Gpu, highY);
        await Assert.That(table.LastPaintedHeatCells).IsEqualTo(5).Because("only positive resource cells in the high row are tinted");
        await Assert.That(cpu.B > cpu.G && cpu.G > cpu.R).IsTrue().Because($"CPU uses the blue chart family: {cpu}");
        await Assert.That(memory.B > memory.R && memory.R > memory.G).IsTrue().Because($"Memory uses the purple chart family: {memory}");
        await Assert.That(disk.G > disk.B && disk.B > disk.R).IsTrue().Because($"Disk uses the emerald chart family: {disk}");
        await Assert.That(network.R > network.G && network.G > network.B).IsTrue().Because($"Network uses the amber chart family: {network}");
        await Assert.That(gpu.B > gpu.G && gpu.G > gpu.R).IsTrue().Because($"GPU uses the cyan chart family: {gpu}");
        await Assert.That(cpu).IsNotEqualTo(gpu).Because("CPU and GPU families stay distinguishable");

        foreach (ProcessColumnKey key in new[] { ProcessColumnKey.Cpu, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network, ProcessColumnKey.Gpu })
        {
            (byte R, byte G, byte B) empty = CellColor(key, zeroY);
            await Assert.That((empty.R, empty.G, empty.B)).IsEqualTo(((byte)250, (byte)250, (byte)250)).Because($"zero value {key} has no heat background");
        }
    }

    [Test]
    public async Task ProcessTable_dark_heat_cells_use_one_uniform_tint_per_cell()
    {
        const long Gb = 1024L * 1024 * 1024;
        var high = new ProcessRow(new ProcessKey(1, 1001), "A-high.exe", "正在运行", 80, 3 * Gb, 60L * 1024 * 1024, 20, 60, ProcessPowerLevel.High);
        var zero = new ProcessRow(new ProcessKey(2, 1002), "B-zero.exe", "正在运行", 0, 0, 0, 0, 0, ProcessPowerLevel.Low);
        ProcessViewRow[] view = ProcessViewLogic.BuildView([high, zero], null, new ProcessSort(ProcessColumnKey.Name, Descending: false), ProcessViewMode.List);
        ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Cpu, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network, ProcessColumnKey.Gpu];
        var table = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            TotalMemoryBytes = 8 * Gb,
            Dark = true,
        };
        var host = new UiHost(table);
        byte[] pixels = RenderFrame(host);
        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        List<Element> headers = host.FindAll(e => HasClassToken(e, "wt-pt-head-cell"));
        int headerIndex = Array.IndexOf(columns, ProcessColumnKey.Memory);
        int x = (int)MathF.Floor(headers[headerIndex].GetBoundingClientRect().Left + 4f);

        (byte R, byte G, byte B) At(int y)
        {
            int offset = ((y * 1240) + x) * 4;
            return (pixels[offset], pixels[offset + 1], pixels[offset + 2]);
        }

        (byte R, byte G, byte B) top = At((int)MathF.Floor(scrollRect.Top + 4f));
        (byte R, byte G, byte B) middle = At((int)MathF.Floor(scrollRect.Top + 16f));
        (byte R, byte G, byte B) bottom = At((int)MathF.Floor(scrollRect.Top + 28f));
        await Assert.That(top).IsEqualTo(middle).Because("dark heat cells use one uniform tint instead of a two-tone split");
        await Assert.That(middle).IsEqualTo(bottom).Because("the bottom half matches the top half of the dark heat cell");
        (byte R, byte G, byte B) zeroCell = At((int)MathF.Floor(scrollRect.Top + 32f + 16f));
        await Assert.That(top).IsNotEqualTo(zeroCell).Because("positive resource cells stay visibly tinted in the dark table");
        await Assert.That(top.B).IsGreaterThan(top.R).Because("dark memory heat keeps the cooler violet family tint");
    }

    [Test]
    public async Task ProcessPage_sections_collapse_by_click_and_keep_summary_metrics()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSectionsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        string zcodeKey = Grouping.PathKeyFor(@"C:\Apps\ZCode.exe", 1);
        ProcessViewRow[] initial = model.BuildViewRows();
        ProcessViewRow appSection = initial.First(r => r.IsSection && r.Row.Name == "应用");
        await Assert.That(appSection.IsExpanded).IsTrue();
        await Assert.That(appSection.Row.CpuPercent).IsNotNull();
        await Assert.That(appSection.Row.MemoryBytes).IsNotNull();
        await Assert.That(initial.Any(r => r.IsGroup && r.GroupKey == zcodeKey)).IsTrue();

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        void ClickFirstRow()
        {
            double x = scrollRect.Left + 120;
            double y = scrollRect.Top + 16;
            SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(20);
        }

        ClickFirstRow();
        await Assert.That(model.Ui.Peek().CollapsedGroups.Contains("section:apps")).IsTrue();
        ProcessViewRow[] collapsed = model.BuildViewRows();
        await Assert.That(collapsed.First(r => r.IsSection && r.Row.Name == "应用").IsExpanded).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsProcess && r.GroupKey == zcodeKey)).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsGroup && r.GroupKey == zcodeKey)).IsFalse();
        await Assert.That(collapsed.Any(r => r.IsProcess && r.Row.Pid == 302)).IsTrue();
        string labels = string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains($"应用（{appSection.ChildCount}），已折叠").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).DoesNotContain("ZCode 分组");

        ClickFirstRow();
        await Assert.That(model.Ui.Peek().CollapsedGroups.Contains("section:apps")).IsFalse();
        ProcessViewRow[] expanded = model.BuildViewRows();
        await Assert.That(expanded.First(r => r.IsSection && r.Row.Name == "应用").IsExpanded).IsTrue();
        await Assert.That(expanded.Any(r => r.IsGroup && r.GroupKey == zcodeKey)).IsTrue();
    }

    [Test]
    public async Task ProcessPage_defaults_to_expanded_sections_with_collapsed_groups()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new FoldSectionsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        string alphaKey = Grouping.PathKeyFor(@"C:\Apps\alpha.exe", 1);
        string betaKey = Grouping.PathKeyFor(@"C:\Apps\beta.exe", 1);
        string winprocKey = Grouping.PathKeyFor(@"C:\Windows\System32\winproc.exe", 1);

        ProcessViewRow[] rows = model.BuildViewRows();
        await Assert.That(model.Settings.ProcessTable.ViewMode).IsEqualTo(ProcessViewMode.Apps);
        await Assert.That(model.Settings.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);
        await Assert.That(rows.Any(r => r.IsSection)).IsFalse().Because("the default unified list partition hides section headers");
        await Assert.That(rows.Count(r => r.IsGroup)).IsGreaterThan(0);
        await Assert.That(rows.Any(r => r.IsProcess)).IsFalse().Because("groups start collapsed in the default Apps view");

        model.UpdateSettings(s => s.ProcessTable.PartitionMode = ProcessPartitionMode.Sections);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        string[] sectionKeys = rows.Where(r => r.IsSection).Select(r => r.GroupKey).ToArray();
        await Assert.That(string.Join(",", sectionKeys)).IsEqualTo("section:apps,section:background,section:windows");
        await Assert.That(rows.Where(r => r.IsSection).All(r => r.IsExpanded)).IsTrue().Because("the three top-level sections start expanded");
        await Assert.That(rows.Count(r => r.IsGroup)).IsEqualTo(3);
        await Assert.That(rows.Where(r => r.IsGroup).All(r => !r.IsExpanded)).IsTrue().Because("groups inside every section start collapsed");
        await Assert.That(rows.Any(r => r.IsProcess)).IsFalse();
        await Assert.That(model.Ui.Peek().CollapsedGroups.Count).IsEqualTo(0);
        await Assert.That(model.Ui.Peek().ExpandedGroups.Count).IsEqualTo(0);

        model.ToggleGroupCollapsed(alphaKey);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsGroup && r.GroupKey == alphaKey).IsExpanded).IsTrue();
        await Assert.That(rows.Count(r => r.IsProcess && r.GroupKey == alphaKey)).IsEqualTo(2);
        await Assert.That(rows.Single(r => r.IsGroup && r.GroupKey == betaKey).IsExpanded).IsFalse();
    }

    [Test]
    public async Task Double_clicking_process_group_rows_toggles_expand_collapse_in_all_sections()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new FoldSectionsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        string alphaKey = Grouping.PathKeyFor(@"C:\Apps\alpha.exe", 1);
        string betaKey = Grouping.PathKeyFor(@"C:\Apps\beta.exe", 1);
        string winprocKey = Grouping.PathKeyFor(@"C:\Windows\System32\winproc.exe", 1);
        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        double rowHeight = model.Settings.Appearance.Density == RowDensity.Compact ? 28d : 32d;

        void DoubleClickRow(int index)
        {
            double x = scrollRect.Left + 140;
            double y = scrollRect.Top + index * rowHeight + (rowHeight / 2d);
            for (int click = 0; click < 2; click++)
            {
                SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
                host.RunFrames(1);
                SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
                host.RunFrames(1);
            }

            host.RunFrames(10);
        }

        foreach ((string groupKey, string sectionName) in new[] { (alphaKey, "应用"), (betaKey, "后台进程"), (winprocKey, "Windows 进程") })
        {
            ProcessViewRow[] rows = model.BuildViewRows();
            ProcessViewRow group = rows.Single(r => r.IsGroup && r.GroupKey == groupKey);
            await Assert.That(group.IsExpanded).IsFalse();
            int index = Array.FindIndex(rows, r => r.IsGroup && r.GroupKey == groupKey);
            DoubleClickRow(index);
            rows = model.BuildViewRows();
            await Assert.That(rows.Single(r => r.IsGroup && r.GroupKey == groupKey).IsExpanded).IsTrue().Because($"double-click expands the {sectionName} group");
            await Assert.That(rows.Count(r => r.IsProcess && r.GroupKey == groupKey)).IsEqualTo(2);

            DoubleClickRow(index);
            rows = model.BuildViewRows();
            await Assert.That(rows.Single(r => r.IsGroup && r.GroupKey == groupKey).IsExpanded).IsFalse().Because($"double-click collapses the {sectionName} group");
            await Assert.That(rows.Any(r => r.IsProcess && r.GroupKey == groupKey)).IsFalse();
        }
    }

    [Test]
    public async Task Collapsing_a_section_resets_nested_group_expansion_after_reopen()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new FoldSectionsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSectionsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        string alphaKey = Grouping.PathKeyFor(@"C:\Apps\alpha.exe", 1);
        string betaKey = Grouping.PathKeyFor(@"C:\Apps\beta.exe", 1);
        string winprocKey = Grouping.PathKeyFor(@"C:\Windows\System32\winproc.exe", 1);

        foreach (string groupKey in new[] { alphaKey, betaKey, winprocKey })
        {
            model.ToggleGroupCollapsed(groupKey);
        }

        host.RunFrames(20);
        ProcessViewRow[] rows = model.BuildViewRows();
        await Assert.That(rows.Count(r => r.IsProcess)).IsEqualTo(6);
        await Assert.That(rows.Where(r => r.IsGroup).All(r => r.IsExpanded)).IsTrue();

        (string Section, string Group)[] cases =
        [
            ("section:apps", alphaKey),
            ("section:background", betaKey),
            ("section:windows", winprocKey),
        ];
        foreach ((string section, string group) in cases)
        {
            model.ToggleGroupCollapsed(section);
            host.RunFrames(20);
            rows = model.BuildViewRows();
            await Assert.That(rows.Single(r => r.IsSection && r.GroupKey == section).IsExpanded).IsFalse();
            await Assert.That(rows.Any(r => r.IsGroup && r.GroupKey == group)).IsFalse();
            await Assert.That(rows.Any(r => r.IsProcess && r.GroupKey == group)).IsFalse();
            await Assert.That(model.Ui.Peek().CollapsedGroups.Contains(section)).IsTrue();
            await Assert.That(model.Ui.Peek().ExpandedGroups.Contains(group)).IsFalse().Because("collapsing the section collapses every nested application group");

            model.ToggleGroupCollapsed(section);
            host.RunFrames(20);
            rows = model.BuildViewRows();
            await Assert.That(rows.Single(r => r.IsSection && r.GroupKey == section).IsExpanded).IsTrue();
            await Assert.That(rows.Single(r => r.IsGroup && r.GroupKey == group).IsExpanded).IsFalse().Because("reopening the section keeps nested groups collapsed");
            await Assert.That(rows.Any(r => r.IsProcess && r.GroupKey == group)).IsFalse();
            await Assert.That(model.Ui.Peek().ExpandedGroups.Contains(group)).IsFalse();
        }
    }

    [Test]
    public async Task Tree_view_defaults_collapsed_and_toggling_a_node_expands_one_level()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        model.SetViewMode(ProcessViewMode.Tree);
        host.RunFrames(20);
        ProcessViewRow[] rows = model.BuildViewRows();
        ProcessViewRow zcode = rows.Single(r => r.IsProcess && r.Row.Pid == 100);
        await Assert.That(zcode.ChildCount).IsGreaterThan(0);
        await Assert.That(zcode.IsExpanded).IsFalse().Because("tree nodes start collapsed by default");
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 101)).IsFalse();
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsFalse();

        model.ToggleProcessCollapsed(zcode.Key);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsProcess && r.Row.Pid == 100).IsExpanded).IsTrue();
        ProcessViewRow node = rows.Single(r => r.IsProcess && r.Row.Pid == 101);
        await Assert.That(node.IsExpanded).IsFalse().Because("expanding a parent does not auto-expand its child");
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsFalse();

        model.ToggleProcessCollapsed(node.Key);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsProcess && r.Row.Pid == 101).IsExpanded).IsTrue();
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsTrue();

        model.SetViewMode(ProcessViewMode.Apps);
        host.RunFrames(20);
        model.SetViewMode(ProcessViewMode.Tree);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsTrue().Because("tree expansion state survives switching views");
    }

    [Test]
    public async Task Tree_view_nodes_toggle_with_double_click_like_group_rows()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetViewMode(ProcessViewMode.Tree);
        host.RunFrames(20);

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        double rowHeight = model.Settings.Appearance.Density == RowDensity.Compact ? 28d : 32d;

        int IndexOfPid(uint pid) => Array.FindIndex(model.BuildViewRows(), r => r.IsProcess && r.Row.Pid == pid);
        void DoubleClickRow(int index)
        {
            double x = scrollRect.Left + 140;
            double y = scrollRect.Top + (index * rowHeight) + (rowHeight / 2d);
            for (int click = 0; click < 2; click++)
            {
                SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
                host.RunFrames(1);
                SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
                host.RunFrames(1);
            }

            host.RunFrames(10);
        }

        ProcessViewRow[] rows = model.BuildViewRows();
        int zcodeIndex = IndexOfPid(100);
        await Assert.That(zcodeIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(rows[zcodeIndex].ChildCount).IsGreaterThan(0);
        await Assert.That(rows[zcodeIndex].IsExpanded).IsFalse().Because("tree nodes start collapsed");

        DoubleClickRow(zcodeIndex);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsProcess && r.Row.Pid == 100).IsExpanded).IsTrue().Because("double-click expands the tree node");
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 101)).IsTrue();
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsFalse().Because("expanding a tree parent reveals only one level");
        await Assert.That(model.Ui.Peek().DetailOpen).IsFalse().Because("double-clicking a foldable tree row toggles it instead of opening the detail sheet");

        zcodeIndex = IndexOfPid(100);
        DoubleClickRow(zcodeIndex);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsProcess && r.Row.Pid == 100).IsExpanded).IsFalse().Because("double-click collapses the expanded tree node");
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 101)).IsFalse();
        await Assert.That(model.Ui.Peek().DetailOpen).IsFalse();

        zcodeIndex = IndexOfPid(100);
        DoubleClickRow(zcodeIndex);
        rows = model.BuildViewRows();
        int nodeIndex = IndexOfPid(101);
        await Assert.That(nodeIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(rows[nodeIndex].ChildCount).IsGreaterThan(0);
        DoubleClickRow(nodeIndex);
        rows = model.BuildViewRows();
        await Assert.That(rows.Single(r => r.IsProcess && r.Row.Pid == 101).IsExpanded).IsTrue().Because("nested tree nodes use the same double-click logic");
        await Assert.That(rows.Any(r => r.IsProcess && r.Row.Pid == 102)).IsTrue();
        await Assert.That(model.Ui.Peek().DetailOpen).IsFalse().Because("nested node double-click does not open details");

        int leafIndex = IndexOfPid(500);
        await Assert.That(leafIndex).IsGreaterThanOrEqualTo(0);
        DoubleClickRow(leafIndex);
        await Assert.That(model.Ui.Peek().DetailOpen).IsTrue().Because("leaf process rows keep the existing double-click detail action");
    }

    [Test]
    public async Task PerformancePage_logical_core_cards_use_centered_background_index()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element chart = host.FindAll(e => HasClassToken(e, "wt-core-chart")).First();
        Element indexLayer = host.FindAll(e => HasClassToken(e, "wt-core-index-layer")).First();
        Element indexSvg = host.FindAll(e => HasClassToken(e, "wt-core-index-svg")).First();
        Element svg = host.FindAll(e => HasClassToken(e, "wt-core-chart-svg")).First();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-core-index")).Count).IsEqualTo(0).Because("the background index is now a hollow vector digit instead of filled text");
        await Assert.That(indexSvg.Parent).IsEqualTo(indexLayer);
        await Assert.That(indexLayer.Parent).IsEqualTo(chart).Because("the index sits behind the mini chart inside the chart area");
        await Assert.That(svg.Parent).IsEqualTo(chart);
        await Assert.That(chart.Children.ToList().IndexOf(indexLayer)).IsLessThan(chart.Children.ToList().IndexOf(svg));
        await Assert.That(indexSvg.GetAttribute("aria-hidden")).IsEqualTo("true");
        await Assert.That(indexLayer.TextContent).IsEqualTo(string.Empty);
        Rect chartRect = chart.GetBoundingClientRect();
        Rect layerRect = indexLayer.GetBoundingClientRect();
        Rect indexRect = indexSvg.GetBoundingClientRect();
        await Assert.That(Math.Abs((layerRect.Left + layerRect.Width * 0.5f) - (chartRect.Left + chartRect.Width * 0.5f))).IsLessThan(1.5f).Because("the hollow core index layer is centered in the mini chart");
        await Assert.That(Math.Abs((layerRect.Top + layerRect.Height * 0.5f) - (chartRect.Top + chartRect.Height * 0.5f))).IsLessThan(1.5f);
        await Assert.That(indexRect.Width).IsGreaterThan(10f);
        await Assert.That(indexRect.Height).IsGreaterThan(10f);
        await Assert.That(Math.Abs((indexRect.Left + indexRect.Width * 0.5f) - (chartRect.Left + chartRect.Width * 0.5f))).IsLessThan(1.5f).Because("the hollow digit scales around the chart center");
        await Assert.That(Math.Abs((indexRect.Top + indexRect.Height * 0.5f) - (chartRect.Top + chartRect.Height * 0.5f))).IsLessThan(1.5f);
        Element top = host.FindAll(e => HasClassToken(e, "wt-core-top")).First();
        await Assert.That(top.Children.Any(e => HasClassToken(e, "wt-core-index-svg"))).IsFalse().Because("the index stays out of the top-left label row");
        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-core-index-layer { position: absolute; inset: 0; z-index: 0; display: flex; align-items: center; justify-content: center; pointer-events: none; user-select: none; }");
        await Assert.That(css).Contains(".wt-core-index-svg { color: var(--wt-fg2); opacity: 0.24; width: 64%; height: 64%; max-width: 132px; max-height: 104px; flex: none; }");
        await Assert.That(css).Contains(".wt-core-chart-svg { position: relative; z-index: 1; }");
        string markup = Charts.CoreIndexMarkup("12");
        await Assert.That(markup).Contains("translate(0 58) scale(1 -1)").Because("the first digit flips the y-axis into SVG coordinates without reversing x");
        await Assert.That(markup).Contains("translate(44 58) scale(1 -1)").Because("the second digit keeps its left-to-right advance and the same orientation");
        await Assert.That(markup).DoesNotContain("rotate(180)").Because("a 180-degree rotation mirrors glyphs horizontally");
        await Assert.That(markup.IndexOf("translate(0 58)", StringComparison.Ordinal)).IsLessThan(markup.IndexOf("translate(44 58)", StringComparison.Ordinal));
        await Assert.That(css).Contains(".wt-chart-yaxis { position: absolute; left: 0; top: 0; bottom: 0; z-index: 0; width: 40px; flex: none; display: flex; flex-direction: column; justify-content: space-between; align-items: flex-start; font-size: 10px; color: var(--wt-muted-2); padding: 2px 0; pointer-events: none; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-yaxis { position: absolute; left: 0; top: 0; bottom: 0; z-index: 0; width: 38px; flex: none; display: flex; flex-direction: column; justify-content: space-between; align-items: flex-start; font-size: 10.5px; color: var(--wt-muted-2); padding: 2px 0; pointer-events: none; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-yaxis text { background: var(--wt-bg); padding: 0 2px; border-radius: 2px; line-height: 1.2; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-host { position: relative; z-index: 1; flex: 1 1 0; width: 0; min-height: 0; min-width: 0; overflow: hidden; }").Because("percentage ticks sit beneath the chart layer");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-xaxis { display: flex; justify-content: space-between; padding-left: 0; font-size: 11px; color: var(--wt-muted-2); }");
    }

    [Test]
    public async Task ProcessTable_fits_width_without_horizontal_scroll_and_resizes_live()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 960, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d).Because("process table has no horizontal scrollbar");

        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element resizer = cpuHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect headerBefore = cpuHeader.GetBoundingClientRect();
        Rect handle = resizer.GetBoundingClientRect();
        double y = handle.Top + handle.Height / 2;
        double x = handle.Left + handle.Width / 2;
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x + 46, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(20);

        Rect headerDuring = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That((double)headerDuring.Width).IsCloseTo(headerBefore.Width + 46f, 4f).Because("the dragged column follows the pointer width while siblings shrink");
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Cpu)).IsFalse().Because("width is only committed on release");
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d);

        SendPointer(host, RawPointerEventType.Up, x + 46, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        Rect headerAfter = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That(headerAfter.Width).IsGreaterThan(headerBefore.Width + 20f);
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Cpu)).IsTrue();
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d);

        Element nameHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First();
        Element nameResizer = nameHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect nameBefore = nameHeader.GetBoundingClientRect();
        Rect nameHandle = nameResizer.GetBoundingClientRect();
        double ny = nameHandle.Top + nameHandle.Height / 2;
        double nx = nameHandle.Left + nameHandle.Width / 2;
        SendPointer(host, RawPointerEventType.Down, nx, ny, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, nx + 40, ny, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(10);
        SendPointer(host, RawPointerEventType.Up, nx + 40, ny, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        Rect nameAfter = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First().GetBoundingClientRect();
        await Assert.That(nameAfter.Width).IsGreaterThan(nameBefore.Width + 15f);
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d);
    }

    private static bool HasClass(Element element, string name) =>
        (element.GetAttribute("class") ?? string.Empty).Contains(name, StringComparison.Ordinal);

    private static bool HasClassToken(Element element, string name) =>
        (element.GetAttribute("class") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(name, StringComparer.Ordinal);

    private sealed class FakeUpdateCoordinator : IUpdateCoordinator
    {
        public UpdateCheckResult CheckResult { get; set; } = new(UpdateCheckState.UpToDate, "已是最新版本（当前 0.1.0）");

        public Result<PreparedUpdate> DownloadResult { get; set; } = Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "no download");

        public bool LaunchResult { get; set; } = true;

        public int CheckCalls { get; private set; }

        public int DownloadCalls { get; private set; }

        public int LaunchCalls { get; private set; }

        public UpdateRelease? LastRelease { get; private set; }

        public TaskCompletionSource? DownloadGate { get; set; }

        public TaskCompletionSource? LaunchGate { get; set; }

        public ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default)
        {
            CheckCalls++;
            return ValueTask.FromResult(CheckResult);
        }

        public async ValueTask<Result<PreparedUpdate>> DownloadUpdateAsync(UpdateRelease release, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            DownloadCalls++;
            LastRelease = release;
            progress?.Report(50);
            if (DownloadGate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return DownloadResult;
        }

        public async ValueTask<Result<bool>> LaunchUpdaterAsync(PreparedUpdate update, CancellationToken cancellationToken = default)
        {
            LaunchCalls++;
            if (LaunchGate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return LaunchResult
                ? Result<bool>.Success(true)
                : Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "launch failed");
        }
    }

    [Test]
    public async Task System_idle_process_is_hidden_from_process_views_counts_and_search()
    {
        var time = new HeadlessTimeProvider();
        AppRuntime runtime = CreateRuntime(snapshotSource: new IdleProcessSource(time), timeProvider: time);
        await runtime.Sampler.SampleOnceAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();

        using (SnapshotLease lease = runtime.Snapshots.AcquireLatest()!)
        {
            // PID 0 is excluded at the capture boundary so no snapshot consumer ever sees it.
            ProcessSnapshot raw = lease.Snapshot;
            await Assert.That(raw.Count).IsEqualTo(2);
            await Assert.That(raw.ProcessCountExcludingIdle).IsEqualTo(2);
            await Assert.That(raw.System.Cpu.ProcessCount).IsEqualTo(2);
            await Assert.That(raw.Rows.Any(r => r.Key.Pid == 0)).IsFalse();
        }

        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        await Assert.That(model.Snapshot.Value.Rows.Length).IsEqualTo(2);
        await Assert.That(model.Snapshot.Value.Rows.Any(r => r.Key.Pid == 0)).IsFalse();

        foreach (ProcessViewMode mode in new[] { ProcessViewMode.Apps, ProcessViewMode.Tree, ProcessViewMode.List })
        {
            model.SetViewMode(mode);
            ProcessViewRow[] rows = model.BuildViewRows();
            await Assert.That(rows.Any(r => r.IsProcess && (r.Row.Pid == 0 || r.Row.Name == "System Idle Process"))).IsFalse();
            ProcessViewRow[] processRows = rows.Where(r => r.IsProcess).ToArray();
            await Assert.That(processRows.Length).IsEqualTo(2);
            await Assert.That(processRows.Sum(r => r.Row.CpuPercent ?? 0d)).IsCloseTo(5d, 0.001).Because("hidden idle CPU must not leak into process totals");
        }

        model.SetViewMode(ProcessViewMode.Apps);
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("System Idle Process");
        await Assert.That(host.Root.RootElement.TextContent).Contains("2 个进程");

        model.OpenPalette();
        model.SetPaletteQuery("System Idle");
        host.RunFrames(6);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("System Idle Process");
        model.ClosePalette();
    }

    private static AppRuntime CreateRuntime(
        IProcessIconSource? icons = null,
        IUpdateCoordinator? updates = null,
        IServiceStore? services = null,
        IStartupStore? startup = null,
        IConnectionStore? connections = null,
        IFileOccupancyProbe? occupancy = null,
        IWindowService? windows = null,
        IProcessAdvancedService? advanced = null,
        IHistoryService? history = null,
        IDiagnosisService? diagnosis = null,
        IRuleService? rules = null,
        IWaitChainProbe? waitChain = null,
        ISignatureService? signatures = null,
        IProcessDiagnosticsService? processDiagnostics = null,
        SimpleActionService? actions = null,
        Func<string, ValueTask<Result<IHistoryService>>>? historyCopy = null,
        Func<CleanupSettings, LocalDataCleanupResult>? cleanup = null,
        IProcessSnapshotSource? snapshotSource = null,
        TimeProvider? timeProvider = null,
        IProcessMetadataResolver? metadataResolver = null,
        IWorkUnitOwnershipSource? workUnitSource = null,
        IBluetoothSource? bluetoothSource = null,
        ISettingsStore? settingsStore = null)
    {
        var store = new SnapshotStore();
        TimeProvider time = timeProvider ?? TimeProvider.System;
        IProcessSnapshotSource processSource = snapshotSource ?? new SimpleProcessSource();
        ProcessMetadataService metadata = new(metadataResolver ?? new SimpleMetadataResolver(), timeProvider: time);
        var sampler = new SamplingCoordinator(
            new SamplingSources(processSource, WorkUnit: workUnitSource, Bluetooth: bluetoothSource),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 },
            metadata: metadataResolver is null ? null : metadata);
        actions ??= new SimpleActionService();
        return new AppRuntime
        {
            TimeProvider = time,
            Snapshots = store,
            Sampler = sampler,
            Commands = new CommandDispatcher(actions),
            Icons = icons,
            Hardware = new HardwareService(new SimpleHardwareSource()),
            SettingsStore = settingsStore ?? new MemorySettingsStore(),
            Metadata = metadata,
            Actions = actions,
            Privilege = new SimplePrivilegeBroker(),
            Meters = new PerformanceMeters(),
            BluetoothSource = bluetoothSource,
            Updates = updates,
            LocalDataCleanup = cleanup,
            Services = services,
            Startup = startup,
            Connections = connections,
            FileOccupancy = occupancy,
            Windows = windows,
            ProcessAdvanced = advanced,
            History = history,
            OpenHistoryCopy = historyCopy,
            Diagnosis = diagnosis,
            Rules = rules,
            WaitChain = waitChain,
            Signatures = signatures,
            ProcessDiagnostics = processDiagnostics,
            SelfPid = 999_999,
            IsElevated = false,
        };
    }

    [Test]
    public async Task Page_toolbars_share_unified_height_control_sizes_and_search_geometry()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        static IEnumerable<Element> Descendants(Element root)
        {
            var stack = new Stack<Element>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Element current = stack.Pop();
                for (int i = 0; i < current.Children.Count; i++)
                {
                    Element child = current.Children[i];
                    yield return child;
                    stack.Push(child);
                }
            }
        }

        AppPage[] pages = [AppPage.Processes, AppPage.Services, AppPage.Startup, AppPage.Connections];
        foreach ((float width, float height) in new[] { (1240f, 800f), (960f, 600f) })
        {
            host.Resize(width, height);
            host.RunFrames(20);
            float horizontalInset = width <= 1040f ? 9f : 13f;
            foreach (AppPage appPage in pages)
            {
                model.SetPage(appPage);
                host.RunFrames(20);
                Element toolbar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toolbar"))).HasSingleItem();
                Rect barRect = toolbar.GetBoundingClientRect();
                await Assert.That((double)barRect.Height).IsCloseTo(48d, 0.75d).Because($"{appPage} toolbar keeps one unified 48 px row at {width}x{height}");
                foreach (Element child in toolbar.Children)
                {
                    string childClass = child.GetAttribute("class") ?? string.Empty;
                    if (childClass.Contains("wt-toolbar-spacer", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Rect childRect = child.GetBoundingClientRect();
                    await Assert.That((double)childRect.Left).IsGreaterThanOrEqualTo(barRect.Left + horizontalInset).Because($"{appPage} toolbar keeps the shared horizontal padding at {width}x{height}");
                    await Assert.That((double)childRect.Right).IsLessThanOrEqualTo(barRect.Right - horizontalInset).Because($"{appPage} toolbar controls do not overflow at {width}x{height}");
                    await Assert.That((double)Math.Abs((childRect.Top + (childRect.Height / 2d)) - (barRect.Top + (barRect.Height / 2d)))).IsLessThanOrEqualTo(1d).Because($"{appPage} toolbar controls share vertical centering at {width}x{height}");
                    if (childClass.Contains("wt-btn", StringComparison.Ordinal) || childClass.Contains("wt-icon-btn", StringComparison.Ordinal) || childClass.Contains("wt-seg", StringComparison.Ordinal) || childClass.Contains("wt-search", StringComparison.Ordinal))
                    {
                        await Assert.That((double)childRect.Height).IsCloseTo(30d, 0.6d).Because($"{appPage} toolbar control '{childClass}' shares the 30 px control height");
                    }
                }

                Element search = await Assert.That(toolbar.Children.Where(e => HasClassToken(e, "wt-search"))).HasSingleItem();
                Rect searchRect = search.GetBoundingClientRect();
                await Assert.That((double)searchRect.Width).IsCloseTo(250d, 0.75d).Because($"{appPage} search box uses the shared 250 px width at {width}x{height}");
                await Assert.That((double)searchRect.Height).IsCloseTo(30d, 0.6d).Because($"{appPage} search box uses the shared 30 px control height");
                await Assert.That(search.Children.Any(e => HasClassToken(e, "wt-kbd") && e.TextContent == "Ctrl F")).IsTrue().Because($"{appPage} toolbar search exposes the shared Ctrl F keycap");
                await Assert.That(search.Children.Any(e => HasClassToken(e, "wt-search-icon"))).IsTrue();

                foreach (Element icon in Descendants(toolbar).Where(e => HasClassToken(e, "wt-ico")))
                {
                    Rect iconRect = icon.GetBoundingClientRect();
                    await Assert.That((double)iconRect.Width).IsCloseTo(16d, 0.75d).Because($"{appPage} toolbar icons share the 16 px size at {width}x{height}");
                    await Assert.That((double)iconRect.Height).IsCloseTo(16d, 0.75d).Because($"{appPage} toolbar icons share the 16 px size at {width}x{height}");
                }
            }
        }

        host.Resize(960, 600);
        host.RunFrames(20);

        // State variants that change button widths still fit the same single-row toolbar at the minimum window.
        model.SetPage(AppPage.Connections);
        model.SetConnectionGrouped(true);
        host.RunFrames(20);
        Element groupedBar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toolbar"))).HasSingleItem();
        Rect groupedRect = groupedBar.GetBoundingClientRect();
        await Assert.That((double)groupedRect.Height).IsCloseTo(48d, 0.75d).Because("grouped Connections toolbar keeps the unified single-row height at 960");
        foreach (Element child in groupedBar.Children.Where(e => !HasClassToken(e, "wt-toolbar-spacer")))
        {
            await Assert.That((double)child.GetBoundingClientRect().Right).IsLessThanOrEqualTo(groupedRect.Right - 9f).Because("grouped Connections controls fit within the toolbar at 960");
        }

        model.SetConnectionGrouped(false);
        model.SetPage(AppPage.Processes);
        model.SetInterval(0.5);
        host.RunFrames(20);
        Element fastBar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toolbar"))).HasSingleItem();
        Rect fastRect = fastBar.GetBoundingClientRect();
        await Assert.That((double)fastRect.Height).IsCloseTo(48d, 0.75d).Because("0.5 s interval label keeps the unified single-row toolbar height at 960");
        foreach (Element child in fastBar.Children.Where(e => !HasClassToken(e, "wt-toolbar-spacer")))
        {
            await Assert.That((double)child.GetBoundingClientRect().Right).IsLessThanOrEqualTo(fastRect.Right - 9f).Because("wider interval label fits within the toolbar at 960");
        }

        model.SetInterval(1);

        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page > .wt-toolbar {");
        await Assert.That(css).Contains("min-height: 48px; padding: 4px 14px; flex-wrap: wrap; overflow: visible; background: transparent;");
        await Assert.That(css).Contains(".wt-page > .wt-toolbar .wt-search { flex: 0 0 250px; width: 250px; min-width: 0; height: 30px;");
        await Assert.That(css).Contains(".wt-page > .wt-toolbar .wt-seg { height: 30px; padding: 2px; border-radius: 6px;");
        await Assert.That(css).Contains(".wt-page > .wt-toolbar .wt-icon-btn { width: 30px; height: 30px; border-radius: 6px; color: var(--wt-fg2); flex: none; }");
        await Assert.That(css).DoesNotContain(".wt-mt-search");
    }

    [Test]
    public async Task Minimum_window_toolbars_stay_single_row_in_compact_mode_and_history_kpis_share_one_row()
    {
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 800, 520);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        AppPage[] pages = [AppPage.Processes, AppPage.Services, AppPage.Startup, AppPage.Connections];
        foreach (LanguagePreference language in new[] { LanguagePreference.SimplifiedChinese })
        {
            model.UpdateSettings(s => s.Language.Preference = language);
            host.RunFrames(20);
            foreach (AppPage appPage in pages)
            {
                model.SetPage(appPage);
                host.RunFrames(20);
                Element toolbar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toolbar"))).HasSingleItem();
                Rect bar = toolbar.GetBoundingClientRect();
                await Assert.That((double)bar.Height).IsCloseTo(48d, 0.75d).Because($"{appPage} ({language}) compact toolbar keeps one 48 px row at 800x520");
                string geometry = string.Join(" | ", toolbar.Children.Select(child => $"{(HasClassToken(child, "wt-toolbar-spacer") ? "spacer" : (child.GetAttribute("class") ?? string.Empty))}:{child.GetBoundingClientRect().Width:0.#}<{string.Join("/", child.Children.Select(grand => $"{grand.TextContent}:{grand.GetBoundingClientRect().Width:0.#}"))}>"));
                foreach (Element child in toolbar.Children)
                {
                    if (HasClassToken(child, "wt-toolbar-spacer"))
                    {
                        continue;
                    }

                    Rect rect = child.GetBoundingClientRect();
                    await Assert.That((double)rect.Left).IsGreaterThanOrEqualTo(bar.Left + 9f).Because($"{appPage} ({language}) toolbar keeps compact 10 px padding at 800x520 [{geometry}]");
                    await Assert.That((double)rect.Right).IsLessThanOrEqualTo(bar.Right - 9f).Because($"{appPage} ({language}) toolbar controls do not wrap or overflow at 800x520 [{geometry}]");
                    await Assert.That((double)Math.Abs((rect.Top + (rect.Height / 2d)) - (bar.Top + (bar.Height / 2d)))).IsLessThanOrEqualTo(1.2).Because($"{appPage} ({language}) toolbar controls stay vertically centered in one row");
                    if (HasClassToken(child, "wt-toolbar-btn"))
                    {
                        await Assert.That((double)rect.Width).IsCloseTo(30d, 0.75d).Because("compact toolbar actions collapse to consistent 30 px icon buttons");
                        await Assert.That((double)rect.Height).IsCloseTo(30d, 0.75d);
                        await Assert.That(string.IsNullOrWhiteSpace(child.GetAttribute("aria-label"))).IsFalse();
                        await Assert.That(string.IsNullOrWhiteSpace(child.GetAttribute("title"))).IsFalse().Because("icon-only toolbar actions keep their tooltip title");
                    }
                }

                Element search = await Assert.That(toolbar.Children.Where(e => HasClassToken(e, "wt-search"))).HasSingleItem();
                Rect searchRect = search.GetBoundingClientRect();
                await Assert.That((double)searchRect.Width).IsBetween(89d, 250.75d).Because($"{appPage} ({language}) search shrinks within bounds at 800x520");
                await Assert.That((double)searchRect.Height).IsCloseTo(30d, 0.6d);
                Element kbd = await Assert.That(search.Children.Where(e => HasClassToken(e, "wt-kbd"))).HasSingleItem();
                await Assert.That((double)kbd.GetBoundingClientRect().Width).IsLessThanOrEqualTo(0.1d).Because("compact toolbar hides the Ctrl F keycap");
            }
        }

        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.SimplifiedChinese);
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);
        List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-kpi-card"));
        await Assert.That(cards.Count).IsEqualTo(5);
        Rect firstCard = cards[0].GetBoundingClientRect();
        foreach (Element card in cards)
        {
            Rect rect = card.GetBoundingClientRect();
            await Assert.That((double)Math.Abs(rect.Top - firstCard.Top)).IsLessThanOrEqualTo(1.5).Because("history KPI cards stay in one row at 800 px");
            await Assert.That((double)rect.Width).IsGreaterThan(130d).Because("compact history KPI cards remain readable");
            await Assert.That((double)rect.Right).IsLessThanOrEqualTo(800f + 0.5f);
        }

        Element actions = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-actions"))).HasSingleItem();
        Rect actionsRect = actions.GetBoundingClientRect();
        foreach (Element child in actions.Children)
        {
            Rect rect = child.GetBoundingClientRect();
            await Assert.That((double)rect.Right).IsLessThanOrEqualTo(actionsRect.Right + 0.75f).Because("history action toolbar stays one row at 800 px");
            await Assert.That((double)Math.Abs((rect.Top + (rect.Height / 2d)) - (actionsRect.Top + (actionsRect.Height / 2d)))).IsLessThanOrEqualTo(1.2).Because("history action controls stay vertically centered in one row");
        }
    }

    [Test]
    public async Task Ctrl_F_routes_to_process_search_from_other_pages_and_keeps_current_search_page()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 960, 600);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        model.SetPage(AppPage.History);
        host.RunFrames(20);
        PressKey(host, PhysicalKey.KeyF, "f", "f", KeyModifiers.Control);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Processes).Because("Ctrl F routes to the Processes toolbar search from pages without a toolbar search");

        foreach (AppPage appPage in new[] { AppPage.Processes, AppPage.Services, AppPage.Startup, AppPage.Connections })
        {
            model.SetPage(appPage);
            host.RunFrames(20);
            PressKey(host, PhysicalKey.KeyF, "f", "f", KeyModifiers.Control);
            host.RunFrames(10);
            await Assert.That(model.Ui.Peek().Page).IsEqualTo(appPage).Because($"Ctrl F stays on {appPage} and focuses its toolbar search");
        }
    }

    [Test]
    public async Task ShellPage_renders_titlebar_tabs_statusbar_and_process_table()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage
        {
            Runtime = runtime,
            Settings = ChineseSettings(),
            AutoRefresh = false,
        };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("WinTask").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("性能").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("服务").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("启动").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("连接").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("标准权限").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("个进程").WithComparison(StringComparison.Ordinal);

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        await Assert.That(items.Count).IsBetween(1, 60);

        AppModel model = page.Model!;
        model.SetPage(AppPage.Performance);
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("CPU").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("内存").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("利用率").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("基准速度").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("硬件信息");
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("硬件详情");

        model.SetPage(AppPage.Services);
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => e.GetAttribute("placeholder") == "搜索服务名称、描述或组").Count).IsEqualTo(1);

        model.SetPage(AppPage.History);
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("页面不可用").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("标准权限").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task ShellPage_opens_palette_settings_detail_and_confirm_overlays()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.OpenPalette();
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("切换到进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("运行新任务").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("外观");
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("设置：外观").WithComparison(StringComparison.Ordinal);
        model.ClosePalette();
        host.RunFrames();

        model.OpenSettings("appearance");
        host.RunFrames();
        string settingsText = host.Root.RootElement.TextContent;
        await Assert.That(settingsText).Contains("外观").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("启动与窗口").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("任务栏与托盘").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("隐私和安全性").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("关于").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("更新").WithComparison(StringComparison.Ordinal);
        List<Element> navActive = host.FindAll(e => HasClassToken(e, "wt-settings-nav-item") && e.GetStyleOverride("background") is not null);
        await Assert.That(navActive.Count).IsEqualTo(1).Because("the scroll-spy navigation highlights the active section");
        await Assert.That(navActive[0].GetAttribute("aria-label")).IsEqualTo("外观");

        model.SetSettingsCategory("about");
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("复制脱敏诊断信息").WithComparison(StringComparison.Ordinal);
        model.CloseSettings();
        host.RunFrames();

        ProcessRowView first = model.Snapshot.Peek().Rows.First();
        model.OpenDetail(first);
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains(first.Name).WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("资源").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("身份").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("其他 I/O").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("总 I/O（读 + 写 + 其他）").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("读取 IOPS").WithComparison(StringComparison.Ordinal);
        model.CloseDetail();
        host.RunFrames();

        model.UpdateUi(s => s with { Search = string.Empty });
        model.OpenNewTask();
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("运行新任务").WithComparison(StringComparison.Ordinal);
        model.CloseNewTask();
        host.RunFrames();
    }

    [Test]
    public async Task Global_search_palette_redesign_has_scopes_rich_rows_and_empty_states()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.OpenPalette();
        host.RunFrames(20);
        Element input = host.FindAll(e => e.GetAttribute("placeholder") == "搜索页面、操作、设置、进程、服务、启动项、连接与历史…").First();
        await Assert.That(input.GetAttribute("aria-label")).IsEqualTo("命令面板搜索");
        List<Element> scopes = host.FindAll(e => HasClassToken(e, "wt-palette-scope"));
        await Assert.That(scopes.Count).IsEqualTo(11);
        Element allScope = scopes.First(e => e.GetAttribute("aria-label") == "全部");
        await Assert.That(allScope.GetAttribute("aria-pressed")).IsEqualTo("true");
        await Assert.That(allScope.GetAttribute("class") ?? string.Empty).Contains("active", StringComparison.Ordinal);

        List<Element> rows = host.FindAll(e => HasClass(e, "wt-palette-item"));
        await Assert.That(rows.Count).IsGreaterThan(20);
        await Assert.That(rows.All(r => r.Children.Any(c => HasClass(c, "wt-palette-icon-box")))).IsTrue();
        await Assert.That(rows.All(r => r.Children.Any(c => HasClass(c, "wt-palette-main")))).IsTrue();
        string paletteText = host.Root.RootElement.TextContent;
        await Assert.That(paletteText).Contains("切换到进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(paletteText).Contains("运行新任务…").WithComparison(StringComparison.Ordinal);
        await Assert.That(paletteText).Contains("设置：外观").WithComparison(StringComparison.Ordinal);
        await Assert.That(paletteText).Contains("notepad.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(paletteText).Contains("项结果").WithComparison(StringComparison.Ordinal);
        List<Element> groupHeaders = host.FindAll(e => HasClassToken(e, "wt-palette-group"));
        await Assert.That(groupHeaders.Count).IsGreaterThanOrEqualTo(5);
        await Assert.That(groupHeaders.All(g => g.Children.Any(c => HasClass(c, "wt-palette-group-count")))).IsTrue();

        Element processScope = scopes.First(e => e.GetAttribute("aria-label") == "进程");
        ClickElementCenter(host, processScope);
        await Assert.That(model.Ui.Peek().PaletteScope).IsEqualTo(PaletteScope.Processes);
        List<Element> processRows = host.FindAll(e => HasClass(e, "wt-palette-item"));
        await Assert.That(processRows.Count).IsBetween(1, 12);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("切换到进程");
        await Assert.That(processRows.All(r => r.Children.Any(c => HasClass(c, "wt-palette-meta")))).IsTrue();

        model.SetPaletteScope(PaletteScope.Services);
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("此分类暂无内容").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("zzzz-no-such-item");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("没有匹配结果").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("试试输入进程名").WithComparison(StringComparison.Ordinal);
        Element clear = host.FindAll(e => HasClass(e, "wt-palette-clear")).First();
        ClickElementCenter(host, clear);
        await Assert.That(model.Ui.Peek().PaletteQuery).IsEqualTo(string.Empty);
        await Assert.That(model.Ui.Peek().PaletteScope).IsEqualTo(PaletteScope.Services);
        model.ClosePalette();
    }

    [Test]
    public async Task Global_search_palette_searches_all_process_fields_and_navigates_with_keyboard()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new ManyProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        model.OpenPalette();
        model.SetPaletteQuery("ZetaUnicorn");
        host.RunFrames(20);
        List<Element> contacts = host.FindAll(e => HasClass(e, "wt-palette-item"));
        await Assert.That(contacts.Any(e => e.TextContent.Contains("ZetaUnicorn.exe", StringComparison.Ordinal))).IsTrue();
        await Assert.That(host.Root.RootElement.TextContent).Contains("PID 823").WithComparison(StringComparison.Ordinal);

        model.SetPaletteQuery("823");
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-palette-item")).Any(e => e.TextContent.Contains("ZetaUnicorn.exe", StringComparison.Ordinal))).IsTrue();
        model.SetPaletteQuery("zetalab");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("ZetaUnicorn.exe").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("unicorn 823");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("ZetaUnicorn.exe").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("unicorn 999");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("没有匹配结果").WithComparison(StringComparison.Ordinal);

        // Every process is searchable, not only the first 16 rows.
        model.SetPaletteQuery("bulk22");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("bulk22.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("PID 822").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("bulk");
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-palette-item")).Count).IsEqualTo(23);

        model.SetPaletteQuery("ZetaOwnerX");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("ZetaUnicorn.exe").WithComparison(StringComparison.Ordinal);

        // Scope filtering excludes other groups.
        model.SetPaletteScope(PaletteScope.Actions);
        model.SetPaletteQuery("ZetaUnicorn");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("没有匹配结果").WithComparison(StringComparison.Ordinal);
        model.SetPaletteScope(PaletteScope.All);
        model.SetPaletteQuery("ZetaUnicorn");
        host.RunFrames(20);
        Element zetaRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("ZetaUnicorn.exe", StringComparison.Ordinal)).First();
        ClickElementCenter(host, zetaRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Processes);
        await Assert.That(model.Ui.Peek().DetailOpen).IsTrue();
        await Assert.That(model.Ui.Peek().DetailKey?.Pid).IsEqualTo(823u);

        // Keyboard: Tab cycles scopes, ArrowDown moves, Enter opens the selected result.
        model.CloseDetail();
        model.OpenPalette();
        host.RunFrames(20);
        model.SetPaletteQuery(string.Empty);
        host.RunFrames(20);
        PressKey(host, PhysicalKey.Tab, "Tab", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().PaletteScope).IsEqualTo(PaletteScope.Pages);
        PressKey(host, PhysicalKey.ArrowDown, "ArrowDown", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().PaletteIndex).IsEqualTo(1);
        PressKey(host, PhysicalKey.Enter, "Enter", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Performance);
        await Assert.That(model.Ui.Peek().PaletteOpen).IsFalse();
    }

    [Test]
    public async Task Global_search_palette_refreshes_independently_and_rejects_stale_process_hits()
    {
        var source = new ExitingProcessSource();
        AppRuntime runtime = CreateRuntime(snapshotSource: source);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        model.OpenPalette();
        model.SetPaletteQuery("demo.exe");
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-palette-item")).Any(e => e.TextContent.Contains("demo.exe", StringComparison.Ordinal))).IsTrue();
        SnapshotView staleSnapshot = model.Snapshot.Value;
        UiState staleUi = model.Ui.Peek();
        PaletteItem staleProcess = Overlays.BuildPaletteItems(model, staleSnapshot, staleUi)
            .First(i => i.Group == PaletteGroup.Processes && i.Title.Contains("demo.exe", StringComparison.Ordinal));

        int shellBuilds = page.BuildCount;
        int paletteBuilds = page.PaletteBuildCount;
        source.IncludeDemo = false;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        await Assert.That(page.BuildCount).IsEqualTo(shellBuilds).Because("snapshot updates while the palette is open rebuild only the palette subtree");
        await Assert.That(page.PaletteBuildCount).IsGreaterThan(paletteBuilds);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("demo.exe", StringComparison.Ordinal)).Any()).IsFalse();

        model.CloseDetail();
        staleProcess.Invoke();
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().DetailOpen).IsFalse().Because("a stale palette process hit must be revalidated against the current snapshot before opening detail");
        await Assert.That(model.Ui.Peek().DetailKey).IsNull();
        await Assert.That(model.Ui.Peek().Toast).IsNotNull();
    }

    [Test]
    public async Task Global_search_palette_scans_1000_processes_with_bounded_results_and_low_latency()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new ManyProcessSource(1000));
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        model.OpenPalette();
        model.SetPaletteQuery("bulk");
        host.RunFrames(20);
        List<Element> rows = host.FindAll(e => HasClass(e, "wt-palette-item"));
        await Assert.That(rows.Count).IsEqualTo(32).Because("global results stay bounded while 999 processes match");
        await Assert.That(host.Root.RootElement.TextContent).Contains("999").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("显示前 32 / 共 999 项").WithComparison(StringComparison.Ordinal);

        UiState ui = model.Ui.Peek();
        SnapshotView snapshot = model.Snapshot.Value;
        for (int i = 0; i < 10; i++)
        {
            _ = Overlays.BuildPaletteItems(model, snapshot, ui);
        }

        var samples = new List<double>(20);
        var stopwatch = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
        {
            stopwatch.Restart();
            _ = Overlays.BuildPaletteItems(model, snapshot, ui);
            stopwatch.Stop();
            samples.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        samples.Sort();
        double p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
        await Assert.That(samples.Count).IsEqualTo(20);
        await Assert.That(p95).IsLessThan(100d).Because("1000-row palette search P95 should remain responsive with bounded 32 results");
        await Assert.That(rows.Count).IsEqualTo(32).Because("negative bound: 999 matching processes are capped to 32 rows, so the query cannot scale with process count");
    }

    [Test]
    public async Task Global_search_palette_searches_services_startup_connections_history_warnings_and_rules()
    {
        var serviceStore = new FakeServiceStore();
        serviceStore.Items.Add(new ServiceInfo(
            Name: "AlphaSvc",
            DisplayName: "Contoso Alpha Service",
            Description: "Indexes widgets and documents",
            Status: ServiceState.Running,
            StartType: ServiceStartType.Automatic,
            DelayedAutoStart: false,
            Pid: 4242,
            Account: "LocalSystem",
            ImagePath: @"C:\Program Files\Contoso\Alpha.exe",
            Group: "Widget Group",
            Dependencies: [],
            Dependents: [],
            CanPauseContinue: false,
            IsProtected: false));
        var startupStore = new FakeStartupStore();
        startupStore.Items.Add(new StartupItem(
            Id: "run-alpha",
            Name: "Contoso Updater",
            Publisher: "Contoso",
            Signature: "有效",
            IsEnabled: true,
            Location: StartupLocationKind.RegistryCurrentUser,
            Command: "\"C:\\Program Files\\Contoso\\Updater.exe\" --silent",
            TargetPath: null,
            RequiresAdmin: false,
            IsInvalid: false));
        var connectionStore = new FakeConnectionStore();
        connectionStore.Items.Add(new ConnectionInfo(
            Id: "conn-alpha",
            Protocol: ConnectionProtocol.Tcp,
            Family: ConnectionAddressFamily.IPv4,
            LocalAddress: "127.0.0.1",
            LocalPort: 51000,
            RemoteAddress: "203.0.113.9",
            RemotePort: 8443,
            State: ConnectionState.Established,
            Pid: 4242,
            ProcessName: "Alpha.exe",
            ProcessPath: @"C:\Program Files\Contoso\Alpha.exe",
            OwnerKey: new ProcessKey(4242, 1_700_000_000_000),
            ProcessApplicationName: "Contoso Alpha"));
        var rules = new FakeRuleService();
        await rules.UpsertAsync(new ProcessRule(
            "rule-alpha",
            "Contoso Priority Rule",
            RuleMatchKind.Path,
            @"C:\Program Files\Contoso\*",
            RuleActionKind.Priority,
            ProcessPriorityLevel.High,
            EfficiencyEnabled: true,
            Enabled: true,
            CreatedUnixMs: 1_700_000_000_000));
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(
            services: serviceStore,
            startup: startupStore,
            connections: connectionStore,
            history: history,
            rules: rules);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.WarningHistory.Value = [new WarningHistoryEntry(
            1_700_000_000_000,
            "diagnosis",
            "warning",
            "History Leak Warning",
            "Handle growth detected",
            TargetPage: "performance")];

        model.OpenPalette();
        host.RunFrames(20);
        for (int i = 0; i < 200 && (model.Services.Value.Count == 0
            || model.StartupItems.Value.Count == 0
            || model.Connections.Value.Count == 0
            || model.HistoryTopProcesses.Value.Count == 0
            || model.Ui.Peek().PaletteDataRevision == 0); i++)
        {
            await Task.Delay(10);
            host.RunFrames(4);
        }

        await Assert.That(model.Services.Value.Count).IsEqualTo(1);
        await Assert.That(model.StartupItems.Value.Count).IsEqualTo(1);
        await Assert.That(model.Connections.Value.Count).IsEqualTo(1);
        await Assert.That(model.HistoryTopProcesses.Value.Count).IsEqualTo(1);
        await Assert.That(model.Ui.Peek().PaletteDataRevision).IsGreaterThan(0);

        model.SetPaletteQuery("widget");
        host.RunFrames(20);
        Element serviceRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("Contoso Alpha Service", StringComparison.Ordinal)).First();
        ClickElementCenter(host, serviceRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Services);
        await Assert.That(model.Ui.Peek().ServiceDetailName).IsEqualTo("AlphaSvc");
        await Assert.That(model.Ui.Peek().PaletteOpen).IsFalse();

        model.OpenPalette();
        model.SetPaletteQuery("Updater");
        host.RunFrames(20);
        Element startupRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("Contoso Updater", StringComparison.Ordinal)).First();
        ClickElementCenter(host, startupRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Startup);
        await Assert.That(model.Ui.Peek().StartupDetailId).IsEqualTo("run-alpha");

        model.OpenPalette();
        model.SetPaletteQuery("8443");
        host.RunFrames(20);
        Element connectionRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("Contoso Alpha", StringComparison.Ordinal)).First();
        ClickElementCenter(host, connectionRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Connections);
        await Assert.That(model.Ui.Peek().ConnectionDetailId).IsEqualTo("conn-alpha");

        model.OpenPalette();
        model.SetPaletteQuery("demo.exe");
        host.RunFrames(20);
        Element historyProcessRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("demo.exe", StringComparison.Ordinal)).First();
        await Assert.That(historyProcessRow.TextContent).Contains("PID 321").WithComparison(StringComparison.Ordinal);
        ClickElementCenter(host, historyProcessRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.History);
        await Assert.That(model.Ui.Peek().HistorySearch).IsEqualTo("demo.exe");

        model.OpenPalette();
        model.SetPaletteQuery("CPU 持续偏高");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("CPU 持续偏高").WithComparison(StringComparison.Ordinal);
        model.SetPaletteQuery("History Leak Warning");
        host.RunFrames(20);
        Element warningRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("History Leak Warning", StringComparison.Ordinal)).First();
        ClickElementCenter(host, warningRow);
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Performance);
        await Assert.That(model.Ui.Peek().PaletteOpen).IsFalse();

        model.OpenPalette();
        model.SetPaletteQuery("Contoso Priority");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("Contoso Priority Rule").WithComparison(StringComparison.Ordinal);
        Element ruleRow = host.FindAll(e => HasClass(e, "wt-palette-item") && e.TextContent.Contains("Contoso Priority Rule", StringComparison.Ordinal)).First();
        ClickElementCenter(host, ruleRow);
        await Assert.That(model.Ui.Peek().SettingsOpen).IsTrue();
        await Assert.That(model.Ui.Peek().SettingsCategory).IsEqualTo("rules");

        model.CloseSettings();
        model.OpenPalette();
        model.SetPaletteScope(PaletteScope.Connections);
        model.SetPaletteQuery("Contoso");
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("Contoso Alpha").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("Contoso Alpha Service").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("Contoso Updater").WithComparison(StringComparison.Ordinal);
        Element activeScope = host.FindAll(e => HasClassToken(e, "wt-palette-scope") && e.GetAttribute("aria-label") == "连接").First();
        await Assert.That(activeScope.GetAttribute("aria-pressed")).IsEqualTo("true");
        model.ClosePalette();
    }

    [Test]
    public async Task About_page_exposes_actions_and_embedded_legal_documents()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        string? copied = null;
        string? openedUri = null;
        bool logsOpened = false;
        model.CopyTextAsync = text =>
        {
            copied = text;
            return Task.CompletedTask;
        };
        model.OpenUriAsync = uri =>
        {
            openedUri = uri;
            return Task.CompletedTask;
        };
        model.OpenLogsFolderAction = () =>
        {
            logsOpened = true;
            return Task.CompletedTask;
        };

        model.OpenSettings("about");
        host.RunFrames();
        Element settingsDialog = await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-settings")).HasSingleItem();
        await Assert.That(settingsDialog.GetAttribute("class")).IsEqualTo("wt-settings");
        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-settings-scroll").Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings-section")).Count).IsEqualTo(13).Because("all settings sections render inside one continuous scroll page");
        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-about-scroll").Count).IsEqualTo(0).Because("the unified settings page replaces the separate About scroll pane");
        string about = host.Root.RootElement.TextContent;
        foreach (string expected in new[]
        {
            "WinTask", "0.4.0", "正式版", "未检查", "检查更新", "查看发行版",
            "复制脱敏诊断信息", "退出 WinTask",
            "GitHub 仓库", "github.com/yuebo119/WinTask", "QQ 交流群", "861701503",
            "许可证与版权声明", "版权", "查看许可证", "第三方组件与许可", "查看许可声明",
            "隐私与安全声明", "日志", "打开日志文件夹",
        })
        {
            await Assert.That(about).Contains(expected).WithComparison(StringComparison.Ordinal);
        }

        Element repoAnchor = await Assert.That(host.FindAll(e => HasClass(e, "wt-about-anchor"))).HasSingleItem();
        foreach (Element row in host.FindAll(e => HasClassToken(e, "wt-about-row")))
        {
            Element rowMain = row.Children.First(child => HasClassToken(child, "wt-about-row-main"));
            Rect mainRect = rowMain.GetBoundingClientRect();
            foreach (Element text in rowMain.Children)
            {
                Rect textRect = text.GetBoundingClientRect();
                await Assert.That(textRect.Right).IsLessThanOrEqualTo(mainRect.Right + 1f).Because($"about text '{text.TextContent}' stays inside its text column");
            }

            Element? rowActions = row.Children.FirstOrDefault(child => HasClassToken(child, "wt-about-row-actions"));
            if (rowActions is not null)
            {
                Rect actionsRect = rowActions.GetBoundingClientRect();
                await Assert.That(mainRect.Right).IsLessThanOrEqualTo(actionsRect.Left + 1f).Because($"about text column {mainRect.Left:0.#}-{mainRect.Right:0.#} does not run under action buttons {actionsRect.Left:0.#}-{actionsRect.Right:0.#}");
            }
        }

        await Assert.That(ShellStyles.Css).Contains(".wt-app .wt-about-row-desc").Because("about legal descriptions wrap inside their text column");
        await Assert.That(ShellStyles.Css).Contains("overflow-wrap: anywhere;");

        await Assert.That(repoAnchor.GetAttribute("aria-label")).IsEqualTo("打开 GitHub 仓库");
        await Assert.That(repoAnchor.GetAttribute("role")).IsEqualTo("button");
        await Assert.That(repoAnchor.GetAttribute("title")).IsEqualTo("https://github.com/yuebo119/WinTask");
        await Assert.That(repoAnchor.TextContent).IsEqualTo("github.com/yuebo119/WinTask");

        string license = LegalDocuments.Get(LegalDocumentKind.License);
        await Assert.That(license).Contains("MIT License").WithComparison(StringComparison.Ordinal);
        await Assert.That(license).Contains("Permission is hereby granted").WithComparison(StringComparison.Ordinal);
        string thirdParty = LegalDocuments.Get(LegalDocumentKind.ThirdParty);
        await Assert.That(thirdParty).Contains("Third-Party Notices - WinTask 0.4.0").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdParty).Contains("AwAUI").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdParty).Contains("ISC License").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdParty).Contains("github.com/AwAUI/AwAUI").WithComparison(StringComparison.Ordinal);

        model.OpenLegalDocument(LegalDocumentKind.License);
        host.RunFrames();
        string licenseModal = host.Root.RootElement.TextContent;
        await Assert.That(licenseModal).Contains("许可证").WithComparison(StringComparison.Ordinal);
        await Assert.That(licenseModal).Contains("MIT License").WithComparison(StringComparison.Ordinal);
        await Assert.That(licenseModal).Contains("复制全文").WithComparison(StringComparison.Ordinal);
        model.CloseLegalDocument();
        model.OpenLegalDocument(LegalDocumentKind.ThirdParty);
        host.RunFrames();
        string thirdPartyModal = host.Root.RootElement.TextContent;
        await Assert.That(thirdPartyModal).Contains("第三方组件许可声明").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdPartyModal).Contains("ISC License").WithComparison(StringComparison.Ordinal);
        model.CloseLegalDocument();
        host.RunFrames();
        await Assert.That(model.Ui.Peek().LegalDocument).IsNull();

        await model.OpenExternalUrlAsync("https://github.com/yuebo119/WinTask/issues");
        await Assert.That(openedUri).IsEqualTo("https://github.com/yuebo119/WinTask/issues");
        openedUri = null;
        await model.OpenExternalUrlAsync("file:///C:/Windows/System32/cmd.exe");
        await Assert.That(openedUri).IsNull();
        await model.OpenLogsFolderAsync();
        await Assert.That(logsOpened).IsTrue();
        await model.CopyTextAndToastAsync("861701503", "已复制 QQ 群号");
        await Assert.That(copied).IsEqualTo("861701503");
        await Assert.That(model.Ui.Peek().Toast?.Message).IsEqualTo("已复制 QQ 群号");

        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.English);
        host.RunFrames();
        string englishAbout = host.Root.RootElement.TextContent;
        await Assert.That(englishAbout).Contains("0.4.0Release").WithComparison(StringComparison.Ordinal);
        await Assert.That(englishAbout).Contains("View license").WithComparison(StringComparison.Ordinal);
        await Assert.That(englishAbout).Contains("View third-party notices").WithComparison(StringComparison.Ordinal);
        await Assert.That(englishAbout).Contains("Update").WithComparison(StringComparison.Ordinal);
        await Assert.That(englishAbout).Contains("License and copyright").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task About_page_update_flow_checks_downloads_and_restarts()
    {
        const string releaseUrl = "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0";
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(UpdateCheckState.UpToDate, "已是最新版本（当前 0.1.0）"),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        bool exited = false;
        model.RequestExit = () => exited = true;
        model.OpenSettings("about");
        host.RunFrames();

        await model.CheckForUpdatesAsync();
        host.RunFrames();
        await Assert.That(fake.CheckCalls).IsEqualTo(1);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.UpToDate);
        await Assert.That(host.Root.RootElement.TextContent).Contains("已是最新版本（当前 0.1.0）").WithComparison(StringComparison.Ordinal);

        fake.CheckResult = new UpdateCheckResult(
            UpdateCheckState.UpdateAvailable,
            "发现新版本 v0.2.0",
            "0.2.0",
            new UpdateRelease(
                "0.2.0",
                "v0.2.0",
                releaseUrl,
                "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                new string('a', 64),
                17_800_000,
                "Bug fixes\n- faster startup"));
        await model.CheckForUpdatesAsync();
        host.RunFrames();
        await Assert.That(fake.CheckCalls).IsEqualTo(2);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Available);
        await Assert.That(model.Ui.Peek().UpdateVersion).IsEqualTo("0.2.0");
        await Assert.That(model.Ui.Peek().UpdateReleaseUrl).IsEqualTo(releaseUrl);
        string available = host.Root.RootElement.TextContent;
        await Assert.That(available).Contains("发现新版本 v0.2.0").WithComparison(StringComparison.Ordinal);
        await Assert.That(available).Contains("下载并更新").WithComparison(StringComparison.Ordinal);
        await Assert.That(available).Contains("faster startup").WithComparison(StringComparison.Ordinal);

        fake.DownloadResult = Result<PreparedUpdate>.Success(new PreparedUpdate("0.2.0", "C:\\Temp\\WinTask.exe", new string('a', 64), false, releaseUrl));
        fake.DownloadGate = new TaskCompletionSource();
        Task downloadTask = model.DownloadUpdateAsync();
        host.RunFrames();
        await Assert.That(fake.DownloadCalls).IsEqualTo(1);
        await Assert.That(fake.LastRelease).IsNotNull();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Downloading);
        await Assert.That(model.Ui.Peek().UpdateProgressPercent).IsEqualTo(50);
        string downloading = host.Root.RootElement.TextContent;
        await Assert.That(downloading).Contains("正在下载更新 50%").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-about-progress-pct")).First().TextContent).Contains("50%").WithComparison(StringComparison.Ordinal);
        fake.DownloadGate.SetResult();
        await downloadTask;
        fake.DownloadGate = null;
        host.RunFrames();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);
        await Assert.That(model.Ui.Peek().UpdateProgressPercent).IsEqualTo(100);
        string ready = host.Root.RootElement.TextContent;
        await Assert.That(ready).Contains("未签名构建").WithComparison(StringComparison.Ordinal);
        await Assert.That(ready).Contains("重启并更新").WithComparison(StringComparison.Ordinal);

        await model.InstallPreparedUpdateAsync();
        host.RunFrames();
        await Assert.That(fake.LaunchCalls).IsEqualTo(1);
        await Assert.That(exited).IsTrue();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Installing);
    }

    [Test]
    public async Task Version_pill_startup_update_flow_downloads_restarts_and_installs()
    {
        const string releaseUrl = "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0";
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    releaseUrl,
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "Bug fixes\n- faster startup")),
            DownloadResult = Result<PreparedUpdate>.Success(new PreparedUpdate("0.2.0", "C:\\Temp\\WinTask.exe", new string('a', 64), true, releaseUrl)),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        bool exited = false;
        model.RequestExit = () => exited = true;

        await model.CheckForUpdatesOnStartupAsync();
        host.RunFrames();
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsFalse().Because("startup checks light up the version pill without opening a modal");
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Available);
        Element pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-available")).IsTrue();
        await Assert.That(pill.TextContent).Contains("更新 v0.2.0").WithComparison(StringComparison.Ordinal);
        await Assert.That(pill.GetAttribute("data-update-state")).IsEqualTo("available");
        await Assert.That(pill.GetAttribute("title")).Contains("点击下载更新").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("下载并更新");

        fake.DownloadGate = new TaskCompletionSource();
        ClickElementCenter(host, pill);
        await Assert.That(fake.DownloadCalls).IsEqualTo(1);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Downloading);
        await Assert.That(model.Ui.Peek().UpdateProgressPercent).IsEqualTo(50);
        pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-downloading")).IsTrue();
        await Assert.That(pill.TextContent).Contains("下载 50%").WithComparison(StringComparison.Ordinal);
        Element fill = await Assert.That(pill.Children.Where(c => HasClassToken(c, "wt-version-pill-fill"))).HasSingleItem();
        await Assert.That(fill.GetAttribute("style")).Contains("width:50%;").WithComparison(StringComparison.Ordinal);

        ClickElementCenter(host, pill);
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsTrue().Because("clicking the downloading pill opens details where the download can be cancelled");
        await Assert.That(host.Root.RootElement.TextContent).Contains("取消下载").WithComparison(StringComparison.Ordinal);
        model.CloseUpdatePrompt();
        host.RunFrames();

        fake.DownloadGate.SetResult();
        for (int attempt = 0; attempt < 300 && model.Ui.Peek().UpdatePhase != UpdateUiPhase.Ready; attempt++)
        {
            await Task.Delay(5);
            host.RunFrames(2);
        }

        fake.DownloadGate = null;
        host.RunFrames();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsFalse();
        pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-ready")).IsTrue();
        await Assert.That(pill.TextContent).IsEqualTo("重启更新");
        await Assert.That(pill.GetAttribute("title")).Contains("自动完成更新").WithComparison(StringComparison.Ordinal);

        ClickElementCenter(host, pill);
        await Assert.That(fake.LaunchCalls).IsEqualTo(1);
        await Assert.That(exited).IsTrue();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Installing);
        Element installingPill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(installingPill, "is-installing")).IsTrue();
        await Assert.That(installingPill.TextContent).IsEqualTo("正在更新…");
    }

    [Test]
    public async Task Version_pill_requires_confirmation_for_unsigned_ready_update()
    {
        const string releaseUrl = "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0";
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    releaseUrl,
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "notes")),
            DownloadResult = Result<PreparedUpdate>.Success(new PreparedUpdate("0.2.0", "C:\\Temp\\WinTask.exe", new string('a', 64), false, releaseUrl)),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        bool exited = false;
        model.RequestExit = () => exited = true;

        await model.CheckForUpdatesOnStartupAsync();
        await model.DownloadUpdateAsync();
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);
        Element pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(pill.TextContent).IsEqualTo("重启更新");

        ClickElementCenter(host, pill);
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsTrue();
        await Assert.That(fake.LaunchCalls).IsEqualTo(0);
        await Assert.That(exited).IsFalse();
        string confirmation = host.Root.RootElement.TextContent;
        await Assert.That(confirmation).Contains("未签名构建").WithComparison(StringComparison.Ordinal);
        await Assert.That(confirmation).Contains("重启并更新").WithComparison(StringComparison.Ordinal);

        await model.InstallPreparedUpdateAsync();
        await Assert.That(fake.LaunchCalls).IsEqualTo(1);
        await Assert.That(exited).IsTrue();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Installing);
    }

    [Test]
    public async Task Update_cancel_failure_and_updater_launch_failure_are_observable()
    {
        const string releaseUrl = "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0";
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    releaseUrl,
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "notes")),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        bool exited = false;
        model.RequestExit = () => exited = true;

        await model.CheckForUpdatesOnStartupAsync();
        fake.DownloadResult = Result<PreparedUpdate>.Failure(WinTaskErrorCodes.SourceFailed, "下载校验失败");
        await model.DownloadUpdateAsync();
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Failed);
        await Assert.That(model.Ui.Peek().UpdateStatus).IsEqualTo("下载校验失败");
        await Assert.That(host.Root.RootElement.TextContent).Contains("下载校验失败").WithComparison(StringComparison.Ordinal);

        fake.DownloadResult = Result<PreparedUpdate>.Success(new PreparedUpdate("0.2.0", "C:\\Temp\\WinTask.exe", new string('a', 64), true, releaseUrl));
        fake.DownloadGate = new TaskCompletionSource();
        Task downloadTask = model.RetryUpdateDownloadAsync();
        for (int i = 0; i < 100 && model.Ui.Peek().UpdatePhase != UpdateUiPhase.Downloading; i++)
        {
            await Task.Delay(5);
            host.RunFrames(2);
        }

        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Downloading);
        model.CancelUpdateAsync();
        await downloadTask;
        fake.DownloadGate = null;
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Available);
        await Assert.That(model.Ui.Peek().UpdateProgressPercent).IsEqualTo(0);
        await Assert.That(model.Ui.Peek().UpdateStatus).IsEqualTo("已取消下载");

        await model.DownloadUpdateAsync();
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);
        fake.LaunchResult = false;
        await model.InstallPreparedUpdateAsync();
        host.RunFrames(10);
        await Assert.That(fake.LaunchCalls).IsEqualTo(1);
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);
        await Assert.That(exited).IsFalse();
        await Assert.That(host.Root.RootElement.TextContent).Contains("launch failed").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Startup_update_check_highlights_version_pill_and_manual_check_toasts()
    {
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0",
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "notes")),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        model.AutoSave = false;

        await model.CheckForUpdatesOnStartupAsync();
        host.RunFrames();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Available);
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsFalse();
        Element pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-available")).IsTrue();
        await Assert.That(pill.TextContent).Contains("v0.2.0").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("下载并更新");

        await model.CheckForUpdatesAsync();
        host.RunFrames();
        await Assert.That(model.Ui.Peek().UpdatePromptOpen).IsFalse();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Available);
        await Assert.That(model.Ui.Peek().Toast?.Message).IsEqualTo("发现新版本 v0.2.0");
        pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-available")).IsTrue();
    }

    [Test]
    public async Task Modal_surfaces_are_mutually_exclusive_and_escape_unwinds_one_layer()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.OpenPalette();
        model.OpenSettings("about");
        UiState ui = model.Ui.Peek();
        await Assert.That(ui.SettingsOpen).IsTrue();
        await Assert.That(ui.PaletteOpen).IsFalse();
        await Assert.That(ui.ContextMenu).IsNull();

        model.OpenLegalDocument(LegalDocumentKind.License);
        ui = model.Ui.Peek();
        await Assert.That(ui.LegalDocument).IsEqualTo(LegalDocumentKind.License);
        await Assert.That(ui.SettingsOpen).IsTrue().Because("legal documents are a subordinate dialog that returns to Settings when closed");
        model.CloseLegalDocument();
        await Assert.That(model.Ui.Peek().SettingsOpen).IsTrue();

        model.OpenColumnDialog();
        ui = model.Ui.Peek();
        await Assert.That(ui.ColumnDialogOpen).IsTrue();
        await Assert.That(ui.LegalDocument).IsNull();

        model.OpenFileOccupancy(@"C:\temp\a.txt");
        ui = model.Ui.Peek();
        await Assert.That(ui.FileOccupancyOpen).IsTrue();
        await Assert.That(ui.ColumnDialogOpen).IsFalse();

        model.OpenShortcuts();
        ui = model.Ui.Peek();
        await Assert.That(ui.ShortcutsOpen).IsTrue();
        await Assert.That(ui.FileOccupancyOpen).IsFalse();

        model.OpenNewTask();
        ui = model.Ui.Peek();
        await Assert.That(ui.NewTaskOpen).IsTrue();
        await Assert.That(ui.ShortcutsOpen).IsFalse();

        model.OpenPalette();
        ui = model.Ui.Peek();
        await Assert.That(ui.PaletteOpen).IsTrue();
        await Assert.That(ui.NewTaskOpen).IsFalse();

        model.ClosePalette();
        model.OpenSettings("about");
        host.RunFrames();
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().SettingsOpen).IsFalse();

        model.OpenPalette();
        host.RunFrames();
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().PaletteOpen).IsFalse();

        model.ConfirmAction("测试", "确认", "确定", destructive: false, () => Task.CompletedTask);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        await Assert.That(model.Ui.Peek().SettingsOpen).IsFalse();
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNull();
    }

    [Test]
    public async Task Settings_flush_captures_snapshot_synchronously_reports_timeout_and_flushes_latest()
    {
        var delayed = new DelayedSettingsStore();
        AppRuntime runtime = CreateRuntime(settingsStore: delayed);
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Appearance.Theme = WinTask.Domain.AppTheme.Dark;
        var model = new AppModel(runtime, settings);
        delayed.Gate = new TaskCompletionSource();

        Task<bool> firstFlush = model.FlushSettingsAsync(TimeSpan.FromSeconds(3));
        settings.Appearance.Theme = WinTask.Domain.AppTheme.Light;
        await Task.Delay(25);
        await Assert.That(delayed.SavedThemes.Count).IsEqualTo(1).Because("only the first synchronously captured snapshot reached the slow store so far");
        await Assert.That(delayed.SavedThemes[0]).IsEqualTo(WinTask.Domain.AppTheme.Dark);

        bool timedOut = await model.FlushSettingsAsync(TimeSpan.FromMilliseconds(20));
        await Assert.That(timedOut).IsFalse();
        await Assert.That(model.LastSettingsSaveError).IsEqualTo("设置保存超时");

        delayed.Gate.SetResult();
        delayed.Gate = null;
        await Assert.That(await firstFlush).IsTrue();
        await Assert.That(await model.FlushSettingsAsync(TimeSpan.FromSeconds(2))).IsTrue();
        await Assert.That(delayed.SavedThemes[0]).IsEqualTo(WinTask.Domain.AppTheme.Dark).Because("the snapshot was captured before the post-call UI mutation");
        await Assert.That(delayed.SavedThemes[^1]).IsEqualTo(WinTask.Domain.AppTheme.Light);
        await Assert.That(model.LastSettingsSaveError).IsNull();
        model.Dispose();
    }

    [Test]
    public async Task Update_install_in_flight_is_cancelled_and_not_committed_on_dispose()
    {
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0",
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "notes")),
            DownloadResult = Result<PreparedUpdate>.Success(new PreparedUpdate("0.2.0", "C:\\Temp\\WinTask.exe", new string('a', 64), true, "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0")),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        bool exited = false;
        model.RequestExit = () => exited = true;
        await model.CheckForUpdatesOnStartupAsync();
        await model.DownloadUpdateAsync();
        await Assert.That(model.Ui.Peek().UpdatePhase).IsEqualTo(UpdateUiPhase.Ready);

        fake.LaunchGate = new TaskCompletionSource();
        Task install = model.InstallPreparedUpdateAsync();
        for (int i = 0; i < 100 && fake.LaunchCalls == 0; i++)
        {
            await Task.Delay(5);
        }

        await Assert.That(fake.LaunchCalls).IsEqualTo(1);
        await Assert.That(model.IsUpdateInstalling).IsTrue();
        model.Dispose();
        await install.WaitAsync(TimeSpan.FromSeconds(2));
        fake.LaunchGate.TrySetResult();
        await Assert.That(exited).IsFalse().Because("a disposed model must not request exit or publish the stale updater result");
    }

    [Test]
    public async Task Settings_cleanup_and_update_pages_configure_and_manual_cleanup_works()
    {
        int cleanupCalls = 0;
        CleanupSettings? received = null;
        AppRuntime runtime = CreateRuntime(cleanup: settings =>
        {
            cleanupCalls++;
            received = settings;
            return new LocalDataCleanupResult(2, 1);
        });
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.OpenSettings("cleanup");
        host.RunFrames();
        string cleanupText = host.Root.RootElement.TextContent;
        await Assert.That(cleanupText).Contains("自动清理").WithComparison(StringComparison.Ordinal);
        await Assert.That(cleanupText).Contains("临时文件保留时间").WithComparison(StringComparison.Ordinal);
        await Assert.That(cleanupText).Contains("立即清理").WithComparison(StringComparison.Ordinal);
        await Assert.That(cleanupText).Contains("不影响其他文件").WithComparison(StringComparison.Ordinal);

        model.UpdateSettings(s =>
        {
            s.Cleanup.Trigger = CleanupTrigger.Periodic;
            s.Cleanup.StaleTempMinutes = 1440;
            s.Cleanup.PeriodicIntervalHours = 6;
            s.Cleanup.RemoveOldNativeVersions = false;
        });
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("清理间隔").WithComparison(StringComparison.Ordinal);
        await model.RunCleanupNowAsync();
        host.RunFrames();
        await Assert.That(cleanupCalls).IsEqualTo(1);
        await Assert.That(received).IsNotNull();
        await Assert.That(received!.StaleTempMinutes).IsEqualTo(1440);
        await Assert.That(received.RemoveOldNativeVersions).IsFalse();
        await Assert.That(model.Ui.Peek().Toast?.Message).IsEqualTo("已清理过期临时文件 2 个、旧原生库目录 1 个");

        model.OpenSettings("update");
        host.RunFrames();
        string updateText = host.Root.RootElement.TextContent;
        await Assert.That(updateText).Contains("启动时检查更新").WithComparison(StringComparison.Ordinal);
        await Assert.That(updateText).Contains("检查延迟").WithComparison(StringComparison.Ordinal);
        model.UpdateSettings(s => s.Update.CheckOnStartup = false);
        await Assert.That(model.Settings.Update.CheckOnStartup).IsFalse();
    }

    [Test]
    public async Task AppModel_selection_sorting_and_column_state_roundtrip()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var store = runtime.Snapshots;
        using SnapshotLease lease = store.AcquireLatest()!;
        _ = lease;
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        await Assert.That(model.VisibleColumns().Count).IsEqualTo(8);
        await Assert.That(model.VisibleColumns()).DoesNotContain(ProcessColumnKey.CpuUtility);
        model.RefreshFromSnapshot(force: true);
        ProcessViewRow[] viewRows = ProcessViewLogic.BuildView(model.Snapshot.Peek().Rows, null, ProcessSort.Default, ProcessViewMode.List);

        model.SelectAllVisible(viewRows);
        await Assert.That(model.Ui.Peek().Selected.Count).IsEqualTo(model.Snapshot.Peek().Rows.Length);
        model.ClearSelection();
        await Assert.That(model.Ui.Peek().Selected).IsEmpty();

        model.ToggleSort(ProcessColumnKey.Memory);
        await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(ProcessColumnKey.Memory);
        await Assert.That(model.Ui.Peek().Sort.Descending).IsTrue();
        model.ToggleSort(ProcessColumnKey.Memory);
        await Assert.That(model.Ui.Peek().Sort.Descending).IsFalse();

        model.ToggleColumn(ProcessColumnKey.Power);
        await Assert.That(model.Ui.Peek().HiddenColumns).Contains(ProcessColumnKey.Power);
        await Assert.That(model.VisibleColumns()).DoesNotContain(ProcessColumnKey.Power);
        model.ToggleColumn(ProcessColumnKey.Power);
        await Assert.That(model.VisibleColumns()).Contains(ProcessColumnKey.Power);
        model.ToggleColumn(ProcessColumnKey.Name);
        await Assert.That(model.VisibleColumns()).Contains(ProcessColumnKey.Name);

        model.MoveColumn(ProcessColumnKey.Gpu, -1);
        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Gpu)).IsLessThan(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Network));
        model.SetColumnWidth(ProcessColumnKey.Cpu, 999);
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsEqualTo(180);
        model.ResetColumns();
        await Assert.That(model.Ui.Peek().ColumnWidths).IsEmpty();

        model.SetInterval(0.5);
        await Assert.That(model.Ui.Peek().IntervalSeconds).IsEqualTo(0.5d);
        await Assert.That(model.Settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(0.5d);
        await Assert.That(runtime.Sampler.ForegroundIntervalSeconds).IsEqualTo(0.5d);
        model.SetInterval(5);
        await Assert.That(model.Ui.Peek().IntervalSeconds).IsEqualTo(5d);
        await Assert.That(model.Settings.Refresh.ForegroundIntervalSeconds).IsEqualTo(5d);
        model.TogglePause();
        await Assert.That(model.Ui.Peek().Paused).IsTrue();
        model.TogglePause();
        await Assert.That(model.Ui.Peek().Paused).IsFalse();
    }

    [Test]
    public async Task ProcessPage_keeps_search_visible_with_selection_and_type_ahead_selects_row()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        ProcessViewRow[] rows = model.BuildViewRows();
        model.SelectAllVisible(rows);
        host.RunFrames(20);

        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-search").Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-selbar")).Count).IsEqualTo(0);
        await Assert.That(host.Root.RootElement.TextContent).Contains("已选").WithComparison(StringComparison.Ordinal);

        int pingIndex = -1;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].IsProcess && rows[i].Row.Name == "ping.exe")
            {
                pingIndex = i;
                break;
            }
        }

        await Assert.That(pingIndex).IsGreaterThanOrEqualTo(0);
        model.SelectTypeAheadRow(rows, pingIndex);
        await Assert.That(model.Ui.Peek().Selected).Contains(rows[pingIndex].Key);
        await Assert.That(model.Ui.Peek().ScrollRevision).IsEqualTo(1);
    }

    [Test]
    public async Task PerformancePage_switches_cpu_modes_and_renders_memory_composition()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Refresh.ChartWindowSeconds = 120;
        settings.Appearance.HighContrast = true;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Performance);
        Element app = host.FindAll(e => HasClass(e, "wt-app")).First();
        await Assert.That(app.GetAttribute("data-wt-contrast")).IsEqualTo("high");
        await Assert.That(host.Root.RootElement.TextContent).Contains("120 秒").WithComparison(StringComparison.Ordinal);

        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);
        string logical = host.Root.RootElement.TextContent;
        await Assert.That(logical).Contains("当前 CPU 总利用率").WithComparison(StringComparison.Ordinal);
        await Assert.That(logical).Contains("12.5%").WithComparison(StringComparison.Ordinal);
        await Assert.That(logical).Contains("4.10 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(logical).DoesNotContain("个 · 120 秒窗口");
        List<Element> logicalCards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(logicalCards.Count).IsEqualTo(4);
        await Assert.That(logicalCards[0].GetAttribute("aria-label")).IsEqualTo("CPU 0, 4.10 GHz, 25.0%");
        await Assert.That(logicalCards[3].GetAttribute("aria-label")).IsEqualTo("CPU 3, 3.85 GHz, 0.0%");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-core-chart-svg")).Count).IsEqualTo(4).Because("each logical processor renders its own grid + gradient chart");
        await Assert.That(host.FindAll(e => HasClass(e, "wt-cores-block") && HasClass(e, "expanded")).Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-stats-card")).Count).IsEqualTo(1).Because("logical processor view keeps live stats beside the grid like Task Manager");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card")).First().TextContent).Contains("4.10 GHz").WithComparison(StringComparison.Ordinal);
        Element activeLogical = host.FindAll(e => HasClassToken(e, "wt-seg-btn") && HasClassToken(e, "active") && e.TextContent == "逻辑处理器").First();
        await Assert.That(activeLogical.TextContent).IsEqualTo("逻辑处理器");
        string segCss = ShellStyles.Css;
        await Assert.That(segCss).Contains("background: var(--wt-muted); flex: none; height: 28px;");
        await Assert.That(segCss).Contains(".wt-seg-btn.active { background: var(--wt-seg-active); color: var(--wt-fg); font-weight: 600; }");
        await Assert.That(segCss).Contains(".wt-app[data-wt-contrast=\"high\"] .wt-seg-btn.active { color: var(--wt-fg); outline: 2px solid var(--wt-primary); outline-offset: -2px; }");

        model.SetCpuChartMode(CpuChartMode.Numa);
        host.RunFrames();
        string numa = host.Root.RootElement.TextContent;
        await Assert.That(numa).Contains("NUMA 节点 0").WithComparison(StringComparison.Ordinal);
        await Assert.That(numa).Contains("处理器利用率聚合").WithComparison(StringComparison.Ordinal);

        model.SetCpuChartMode(CpuChartMode.Overall);
        model.SelectResource(1);
        host.RunFrames();
        string memory = host.Root.RootElement.TextContent;
        Element legend = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-comp-legend"))).HasSingleItem();
        List<Element> legendItems = legend.Children.Where(e => HasClassToken(e, "wt-comp-legend-item")).ToList();
        await Assert.That(legendItems.Count).IsEqualTo(4);
        await Assert.That(string.Join(",", legendItems.Select(item => item.Children.First(child => child.TextContent is "使用中" or "已修改" or "备用" or "空闲").TextContent)))
            .IsEqualTo("使用中,已修改,备用,空闲");
        await Assert.That(string.Join(",", legendItems.Select(item => item.Children.First(child => HasClass(child, "wt-comp-legend-value")).TextContent)))
            .IsEqualTo("2.8 GB,256.0 MB,4.0 GB,1.0 GB");

        List<Element> segments = host.FindAll(e => HasClass(e, "wt-mem-seg"));
        await Assert.That(segments.Count).IsEqualTo(4);
        await Assert.That(segments.Count(e => HasClass(e, "wt-mem-used"))).IsEqualTo(1);
        await Assert.That(segments.Count(e => HasClass(e, "wt-mem-modified"))).IsEqualTo(1);
        await Assert.That(segments.Count(e => HasClass(e, "wt-mem-standby"))).IsEqualTo(1);
        await Assert.That(segments.Count(e => HasClass(e, "wt-mem-free"))).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-mem-compressed") || HasClass(e, "wt-mem-reserved")).Count).IsEqualTo(0);
        Rect barRect = host.FindAll(e => HasClass(e, "wt-comp-bar")).First().GetBoundingClientRect();
        Rect usedRect = segments.First(e => HasClass(e, "wt-mem-used")).GetBoundingClientRect();
        await Assert.That(usedRect.Width).IsGreaterThan(0f);
        await Assert.That((double)usedRect.Width / barRect.Width).IsCloseTo(2.75d / 8d, 0.02);
        double segmentWidth = segments.Sum(e => (double)e.GetBoundingClientRect().Width);
        await Assert.That(segmentWidth).IsCloseTo(barRect.Width, Math.Max(2d, barRect.Width * 0.02));
    }

    [Test]
    public async Task PerformancePage_cpu_frequency_uses_snapshot_for_sidebar_stats_detail_and_cores()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.Hardware.Value = new HardwareOverview
        {
            CollectedAtUnixMs = 1,
            Cpu = new CpuHardwareInfo
            {
                Name = "Test CPU",
                Manufacturer = "Test",
                PhysicalCores = 4,
                LogicalProcessors = 4,
                BaseFrequencyMhz = 2900,
            },
        };
        host.RunFrames(20);

        // SimpleProcessSource: current 4.10 GHz, base 3.60 GHz, cores 4.10/4.05/3.90/3.85 GHz.
        Element cpuItem = host.FindAll(e => HasClassToken(e, "wt-res-item")).First();
        string cpuTitle = cpuItem.GetAttribute("title") ?? string.Empty;
        string cpuAria = cpuItem.GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(cpuItem.TextContent).Contains("4.10 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(cpuTitle).Contains("与 Windows 任务管理器“速度”同源").WithComparison(StringComparison.Ordinal);
        await Assert.That(cpuTitle).Contains("约 700 ms").WithComparison(StringComparison.Ordinal);
        await Assert.That(cpuTitle).Contains("非有效时钟").WithComparison(StringComparison.Ordinal);
        await Assert.That(cpuAria).Contains("与 Windows 任务管理器“速度”同源").WithComparison(StringComparison.Ordinal);

        List<Element> statRows = host.FindAll(e => HasClassToken(e, "wt-stat-row")).ToList();
        Element speedRow = statRows.First(row => row.Children.Any(child => HasClassToken(child, "wt-sr-label") && child.TextContent == "速度"));
        await Assert.That(speedRow.Children.First(child => HasClassToken(child, "wt-sr-val")).TextContent).IsEqualTo("4.10 GHz");
        string speedTitle = speedRow.GetAttribute("title") ?? string.Empty;
        string speedAria = speedRow.GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(speedTitle).Contains("与 Windows 任务管理器“速度”同源").WithComparison(StringComparison.Ordinal);
        await Assert.That(speedTitle).Contains("约 700 ms").WithComparison(StringComparison.Ordinal);
        await Assert.That(speedTitle).Contains("非有效时钟").WithComparison(StringComparison.Ordinal);
        await Assert.That(speedAria).Contains("非有效时钟").WithComparison(StringComparison.Ordinal);

        Element baseRow = host.FindAll(e => HasClassToken(e, "wt-hw-row")).First(row => row.Children.Any(child => HasClassToken(child, "wt-hw-label") && child.TextContent == "基准速度"));
        await Assert.That(baseRow.Children.First(child => HasClassToken(child, "wt-hw-val")).TextContent).IsEqualTo("3.60 GHz").Because("base speed reads the live snapshot source, not the stale hardware overview cache (2.90 GHz)");

        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);
        Element firstCore = host.FindAll(e => HasClassToken(e, "wt-core")).First();
        await Assert.That(firstCore.TextContent).Contains("4.10 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(firstCore.GetAttribute("title") ?? string.Empty).Contains("单逻辑处理器当前时钟").WithComparison(StringComparison.Ordinal);

        model.SetPerformanceDetail(true);
        host.RunFrames(20);
        Element frequencyRow = host.FindAll(e => HasClassToken(e, "wt-kv-row")).First(row => row.TextContent.Contains("当前频率 / 基准频率", StringComparison.Ordinal));
        await Assert.That(frequencyRow.TextContent).Contains("4.10 GHz / 3.60 GHz").WithComparison(StringComparison.Ordinal);
        string detailTitle = frequencyRow.GetAttribute("title") ?? string.Empty;
        string detailAria = frequencyRow.GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(detailTitle).Contains("与 Windows 任务管理器“速度”同源").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailTitle).Contains("约 700 ms").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailTitle).Contains("非有效时钟").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailAria).Contains("非有效时钟").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task PerformancePage_logical_processor_charts_draw_three_horizontal_reference_lines()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        page.Model!.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element chart = host.FindAll(e => HasClassToken(e, "wt-core-chart-svg")).First();
        Rect rect = chart.GetBoundingClientRect();
        byte[] pixels = RenderFrame(host);
        int x0 = (int)Math.Ceiling(rect.Left + rect.Width * 0.80);
        int x1 = (int)Math.Floor(rect.Right - 2);
        int y0 = (int)Math.Ceiling(rect.Top + 1);
        int y1 = (int)Math.Floor(rect.Bottom - 1);
        await Assert.That(x1).IsGreaterThan(x0 + 8);
        await Assert.That(y1).IsGreaterThan(y0 + 12);

        var lineRows = new List<int>();
        for (int y = y0; y <= y1; y++)
        {
            int sum = 0;
            for (int x = x0; x <= x1; x++)
            {
                sum += pixels[((y * 1240) + x) * 4];
            }

            double average = sum / (double)(x1 - x0 + 1);
            if (average < 240.5)
            {
                lineRows.Add(y);
            }
        }

        int clusters = 0;
        int previous = -10;
        foreach (int row in lineRows)
        {
            if (row > previous + 1)
            {
                clusters++;
            }

            previous = row;
        }

        await Assert.That(clusters).IsEqualTo(3).Because("core mini charts draw horizontal reference lines at 25/50/75%: rows " + string.Join(',', lineRows) + " rect " + rect.Left + "," + rect.Top + "," + rect.Width + "x" + rect.Height);
    }

    [Test]
    public async Task PerformancePage_stats_refresh_live_for_each_snapshot_and_include_seconds()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new RealtimeStatsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        Element StatsCard() => host.FindAll(e => HasClassToken(e, "wt-stats-card")).First();
        string firstCpu = StatsCard().TextContent;
        await Assert.That(firstCpu).Contains("10.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(firstCpu).Contains("3.20 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(firstCpu).Contains("线程111").WithComparison(StringComparison.Ordinal);
        await Assert.That(firstCpu).Contains("句柄1111").WithComparison(StringComparison.Ordinal);
        await Assert.That(firstCpu).Contains("0:01:00:00").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        page.RefreshNow();
        host.RunFrames(20);
        string secondCpu = StatsCard().TextContent;
        await Assert.That(secondCpu).Contains("55.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondCpu).Contains("4.25 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondCpu).Contains("线程555").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondCpu).Contains("句柄5555").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondCpu).Contains("0:01:00:01").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondCpu).IsNotEqualTo(firstCpu);

        model.SelectResource(1);
        host.RunFrames(20);
        string secondMemory = StatsCard().TextContent;
        await Assert.That(secondMemory).Contains("2.0 GB (200.0 MB)").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondMemory).Contains("3.0/16.0 GB").WithComparison(StringComparison.Ordinal);
        await Assert.That(secondMemory).Contains("256.0 MB").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        page.RefreshNow();
        host.RunFrames(20);
        string thirdMemory = StatsCard().TextContent;
        await Assert.That(thirdMemory).Contains("3.0 GB (300.0 MB)").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdMemory).Contains("384.0 MB").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdMemory).Contains("4.0/16.0 GB").WithComparison(StringComparison.Ordinal);
        await Assert.That(thirdMemory).IsNotEqualTo(secondMemory);
    }

    [Test]
    public async Task PerformancePage_snapshot_refresh_updates_bound_values_without_rebuilding_page_skeleton()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new RealtimeStatsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        var model = new AppModel(runtime, settings) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        var page = new PerformancePage { Model = model };
        var host = new UiHost(page, 1240, 800);
        host.RunFrames(20);

        string rootClassBefore = host.FindAll(e => HasClassToken(e, "wt-perf")).First().GetAttribute("class") ?? string.Empty;
        string sidebarBefore = host.FindAll(e => HasClassToken(e, "wt-res-item")).First().TextContent;
        await Assert.That(sidebarBefore).Contains("10.0%").WithComparison(StringComparison.Ordinal);
        int structureBuildsBefore = page.StructureBuildCount;

        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);

        string rootClassAfter = host.FindAll(e => HasClassToken(e, "wt-perf")).First().GetAttribute("class") ?? string.Empty;
        string sidebarAfter = host.FindAll(e => HasClassToken(e, "wt-res-item")).First().TextContent;
        string statsAfter = host.FindAll(e => HasClassToken(e, "wt-stats-card")).First().TextContent;
        await Assert.That(page.StructureBuildCount).IsEqualTo(structureBuildsBefore)
            .Because("snapshot metrics update bound text, live charts and incremental regions without rebuilding the page skeleton");
        await Assert.That(rootClassAfter).IsEqualTo(rootClassBefore);
        await Assert.That(sidebarAfter).Contains("55.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(statsAfter).Contains("55.0%").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task PerformancePage_live_regions_skip_unchanged_stats_cores_and_numa_content()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new ChangingCoresProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        var model = new AppModel(runtime, settings) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        var page = new PerformancePage { Model = model };
        var host = new UiHost(page, 1240, 800);
        host.RunFrames(20);

        Element StatsCard() => host.FindAll(e => HasClassToken(e, "wt-stats-card")).First();
        await Assert.That(StatsCard().TextContent).Contains("25.0%").WithComparison(StringComparison.Ordinal);
        int structureBuilds = page.StructureBuildCount;
        int statsBuilds = page.StatsCardBuildCount;

        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        await Assert.That(StatsCard().TextContent).Contains("75.0%").WithComparison(StringComparison.Ordinal);
        Element speedRow = StatsCard().Children.First(c => HasClassToken(c, "wt-stat-rows")).Children.First(row => row.Children.Any(child => HasClassToken(child, "wt-sr-label") && child.TextContent == "速度"));
        await Assert.That(speedRow.GetAttribute("aria-label") ?? string.Empty).Contains("4.25 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(page.StructureBuildCount).IsEqualTo(structureBuilds);
        await Assert.That(page.StatsCardBuildCount).IsEqualTo(statsBuilds).Because("unchanged stats structure reuses the cached region node while bound values refresh");

        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);
        int coreBuilds = page.CoreGridBuildCount;
        await Assert.That(coreBuilds).IsGreaterThan(0);
        Element coreCardBefore = host.FindAll(e => HasClassToken(e, "wt-core")).First();
        await Assert.That(coreCardBefore.TextContent).Contains("75.0%").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        Element coreCardAfter = host.FindAll(e => HasClassToken(e, "wt-core")).First();
        await Assert.That(ReferenceEquals(coreCardBefore, coreCardAfter)).IsTrue().Because("logical processor cards are not rebuilt on snapshot refresh");
        await Assert.That(coreCardAfter.TextContent).Contains("40.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(coreCardAfter.TextContent).Contains("4.20 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(page.CoreGridBuildCount).IsEqualTo(coreBuilds);

        model.SetCpuChartMode(CpuChartMode.Numa);
        host.RunFrames(20);
        int numaBuilds = page.NumaGridBuildCount;
        await Assert.That(numaBuilds).IsGreaterThan(0);
        Element numaCardBefore = host.FindAll(e => HasClassToken(e, "wt-numa-card")).First();
        await Assert.That(numaCardBefore.TextContent).Contains("15.0%").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        Element numaCardAfter = host.FindAll(e => HasClassToken(e, "wt-numa-card")).First();
        await Assert.That(ReferenceEquals(numaCardBefore, numaCardAfter)).IsTrue().Because("NUMA cards are not rebuilt on snapshot refresh");
        await Assert.That(numaCardAfter.TextContent).Contains("50.0%").WithComparison(StringComparison.Ordinal);
        await Assert.That(page.NumaGridBuildCount).IsEqualTo(numaBuilds);
    }

    [Test]
    public async Task PerformancePage_does_not_rebuild_resources_when_build_follows_snapshot_refresh()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        int beforeUi = page.PerformanceResourceBuildCount;
        model.UpdateUi(s => s with { PerfStatsWidth = s.PerfStatsWidth });
        host.RunFrames(20);
        await Assert.That(page.PerformanceResourceBuildCount).IsEqualTo(beforeUi).Because("a UI-state-only rebuild reuses the existing live resource list");

        int beforeSnapshot = page.PerformanceResourceBuildCount;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot();
        host.RunFrames(20);
        await Assert.That(page.PerformanceResourceBuildCount).IsEqualTo(beforeSnapshot + 1).Because("one snapshot refresh computes resources once even if a component rebuild follows");
    }

    [Test]
    public async Task PerformancePage_detail_region_refreshes_bound_fields_without_rebuilding_dom()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new RealtimeStatsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        var model = new AppModel(runtime, settings) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        var page = new PerformancePage { Model = model };
        var host = new UiHost(page, 1240, 800);
        host.RunFrames(20);
        model.SetPerformanceDetail(true);
        host.RunFrames(20);

        Element detailGridBefore = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-grid"))).HasSingleItem();
        int structureBuilds = page.StructureBuildCount;
        await Assert.That(detailGridBefore.TextContent).Contains("3.20 GHz / 3.00 GHz").WithComparison(StringComparison.Ordinal);
        Element frequencyRow = detailGridBefore.Children.First(c => HasClassToken(c, "wt-info-card")).Children.First(c => HasClassToken(c, "wt-kv")).Children.First(row => row.TextContent.Contains("当前频率 / 基准频率", StringComparison.Ordinal));
        await Assert.That(frequencyRow.GetAttribute("aria-label") ?? string.Empty).Contains("3.20 GHz").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        Element detailGridAfter = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-grid"))).HasSingleItem();
        await Assert.That(ReferenceEquals(detailGridBefore, detailGridAfter)).IsTrue().Because("detail structure is cached and fields refresh through bound children");
        await Assert.That(detailGridAfter.TextContent).Contains("4.25 GHz / 3.00 GHz").WithComparison(StringComparison.Ordinal);
        Element frequencyRowAfter = detailGridAfter.Children.First(c => HasClassToken(c, "wt-info-card")).Children.First(c => HasClassToken(c, "wt-kv")).Children.First(row => row.TextContent.Contains("当前频率 / 基准频率", StringComparison.Ordinal));
        await Assert.That(frequencyRowAfter.GetAttribute("aria-label") ?? string.Empty).Contains("4.25 GHz").WithComparison(StringComparison.Ordinal);
        await Assert.That(page.StructureBuildCount).IsEqualTo(structureBuilds);
    }

    [Test]
    public async Task AppModel_batch_priority_and_efficiency_require_confirmation_for_multiple_targets()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        ProcessRowCollection rows = model.Snapshot.Peek().Rows;
        ProcessRowView notepad = rows.First(r => r.Name == "notepad.exe");
        ProcessRowView ping = rows.First(r => r.Name == "ping.exe");

        await model.RequestSetEfficiencyAsync([notepad], true);
        await Assert.That(model.Ui.Peek().Confirm).IsNull();

        await model.RequestSetEfficiencyAsync([notepad, ping], true);
        await Assert.That(model.Ui.Peek().Confirm).IsNotNull();
        model.CancelConfirm();
        await Assert.That(model.Ui.Peek().Confirm).IsNull();

        await model.RequestBatchCommandAsync(ProcessCommandKind.SetPriority, [notepad, ping], ProcessPriorityLevel.BelowNormal);
        await Assert.That(model.Ui.Peek().Confirm).IsNotNull();
        model.CancelConfirm();

        ProcessCommand command = AppModel.CreateCommand(ProcessCommandKind.SetEfficiencyMode, notepad, enableEfficiency: false);
        await Assert.That(command.EnableEfficiencyMode).IsFalse();
        await Assert.That(command.Kind).IsEqualTo(ProcessCommandKind.SetEfficiencyMode);
    }

    [Test]
    public async Task Stale_process_targets_and_confirmations_fail_closed_after_process_exit()
    {
        var source = new ExitingProcessSource();
        var actions = new SimpleActionService();
        AppRuntime runtime = CreateRuntime(snapshotSource: source, actions: actions);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        ProcessRowCollection rows = model.Snapshot.Peek().Rows;
        ProcessRowView demo = rows.First(r => r.Name == "demo.exe");
        ProcessRowView ping = rows.First(r => r.Name == "ping.exe");
        // A context menu captures materialized standalone rows only.
        ProcessRowView materializedDemo = new(demo.ToRow());

        // Later snapshots (and pool reuse) occur before clicking the stale menu item.
        source.IncludeDemo = false;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(10);
        await model.RequestBatchCommandAsync(ProcessCommandKind.EndProcess, [materializedDemo]);
        host.RunFrames(10);
        await Assert.That(actions.Commands).IsEmpty();
        await Assert.That(model.Ui.Peek().Toast).IsNotNull();
        await Assert.That(model.Ui.Peek().Toast!.Message).Contains("目标进程已退出").WithComparison(StringComparison.Ordinal);

        // Confirmation opened before exit must not execute after the target disappears.
        await model.RequestCommandAsync(
            new ProcessCommand { Kind = ProcessCommandKind.EndProcessTree, Target = ping.Key, TargetName = ping.Name },
            ping.ToRow());
        await Assert.That(model.Ui.Peek().Confirm).IsNotNull();
        source.IncludePing = false;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        model.ConfirmPending();
        host.RunFrames(10);
        await Assert.That(actions.Commands).IsEmpty();
        await Assert.That(model.Ui.Peek().Confirm).IsNull();
        await Assert.That(host.Root.RootElement.TextContent).Contains("目标进程已退出").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task AppModel_hover_freeze_does_not_block_explicit_sort_and_clears_on_leave()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        ProcessViewRow[] initial = model.BuildViewRows();
        ProcessKey hovered = initial[0].IsGroup ? new ProcessKey(0, StringComparer.Ordinal.GetHashCode(initial[0].GroupKey)) : initial[0].Key;

        // A stale hover key must never swallow an explicit column-header sort.
        model.RowHoverEnter(hovered);
        model.ToggleSort(ProcessColumnKey.Name);
        ProcessViewRow[] sorted = model.BuildViewRows();
        UiState ui = model.Ui.Peek();
        ProcessViewRow[] expected = ProcessViewLogic.BuildView(
            model.Snapshot.Peek().Rows, null, ui.Sort, ui.ViewMode, ui.CollapsedGroups, ui.CollapsedProcesses,
            model.Settings.ProcessTable.GroupingMode,
            model.Settings.ProcessTable.PartitionMode,
            expandedGroups: ui.ExpandedGroups,
            expandedProcesses: ui.ExpandedProcesses);
        await Assert.That(string.Join("|", sorted.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            .IsEqualTo(string.Join("|", expected.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        // The new sorted order stays frozen across refreshes while the pointer still rests on a row.
        ProcessViewRow[] frozenAgain = model.BuildViewRows();
        await Assert.That(string.Join("|", frozenAgain.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            .IsEqualTo(string.Join("|", expected.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        // Rebuilding the table while the pointer is resting can drop the leave event; ClearRowHover
        // (sent on pointer leave) must release the freeze so later sorts work again.
        model.ClearRowHover();
        model.ToggleSort(ProcessColumnKey.Memory);
        ProcessViewRow[] resorted = model.BuildViewRows();
        ui = model.Ui.Peek();
        ProcessViewRow[] expectedMemory = ProcessViewLogic.BuildView(
            model.Snapshot.Peek().Rows, null, ui.Sort, ui.ViewMode, ui.CollapsedGroups, ui.CollapsedProcesses,
            model.Settings.ProcessTable.GroupingMode,
            model.Settings.ProcessTable.PartitionMode,
            expandedGroups: ui.ExpandedGroups,
            expandedProcesses: ui.ExpandedProcesses);
        await Assert.That(string.Join("|", resorted.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            .IsEqualTo(string.Join("|", expectedMemory.Select(r => r.IsGroup ? r.GroupKey : r.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(ProcessColumnKey.Memory);
    }

    [Test]
    public async Task ShellPage_layout_stays_within_viewport_across_contract_sizes()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        (float Width, float Height)[] sizes = [(1600, 900), (1280, 800), (1024, 768), (960, 600), (860, 720), (720, 600)];
        foreach ((float width, float height) in sizes)
        {
            var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
            var host = new UiHost(page, width, height);
            page.RefreshNow();
            host.RunFrames();
            await Assert.That(host.FindAll(e => HasClass(e, "wt-titlebar")).Count).IsEqualTo(1);
            await Assert.That(host.FindAll(e => HasClass(e, "wt-tabs")).Count).IsEqualTo(1);
            await Assert.That(host.FindAll(e => HasClass(e, "wt-statusbar")).Count).IsEqualTo(1);
            await Assert.That(host.FindAll(e => e.GetAttribute("part") == "item").Count).IsBetween(1, 60);
            Element app = host.FindAll(e => HasClass(e, "wt-app")).First();
            float appWidth = app.GetBoundingClientRect().Width;
            await Assert.That(appWidth).IsLessThanOrEqualTo(width + 1f).Because($"app width {appWidth} at viewport {width}x{height}");

            page.Model!.OpenSettings();
            host.RunFrames();
            Element settings = host.FindAll(e => HasClass(e, "wt-settings")).First();
            Rect rect = settings.GetBoundingClientRect();
            await Assert.That(rect.Width).IsLessThanOrEqualTo(width + 1f).Because($"settings width {rect.Width} at viewport {width}x{height}");
            await Assert.That(rect.Height).IsLessThanOrEqualTo(height + 1f).Because($"settings height {rect.Height} at viewport {width}x{height}");
        }
    }

    [Test]
    public async Task PerformancePage_stats_panel_width_is_resizable_and_persisted()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-perf-splitter").Count).IsEqualTo(0).Because("statistics now dock below charts like the GPU page");
        Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
        Element overview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-overview"))).HasSingleItem();
        Rect statsRect = statsCard.GetBoundingClientRect();
        Rect overviewRect = overview.GetBoundingClientRect();
        await Assert.That(statsRect.Width).IsGreaterThan(overviewRect.Width - 8f).Because("statistics span the full chart width like GPU statistics");
        await Assert.That(Math.Abs(statsRect.Left - overviewRect.Left)).IsLessThan(3f);

        model.SetPerformanceStatsWidth(360);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().PerfStatsWidth).IsEqualTo(360);
        await Assert.That(model.Settings.Performance.StatsWidth).IsEqualTo(360);

        model.SetPerformanceStatsWidth(9999);
        await Assert.That(model.Ui.Peek().PerfStatsWidth).IsEqualTo(PerformanceSettings.MaxStatsWidth);
        model.SetPerformanceStatsWidth(1);
        await Assert.That(model.Ui.Peek().PerfStatsWidth).IsEqualTo(PerformanceSettings.MinStatsWidth);
        await Assert.That(settings.Normalize().Performance.StatsWidth).IsEqualTo(PerformanceSettings.MinStatsWidth);

        Element sideSplitter = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-side-splitter"))).HasSingleItem();
        await Assert.That(HasClassToken(sideSplitter, "wt-splitter")).IsTrue();
        await Assert.That(HasClassToken(sideSplitter, "wt-splitter-v")).IsTrue();
        await Assert.That(sideSplitter.GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(sideSplitter.GetAttribute("aria-orientation")).IsEqualTo("vertical");
        await Assert.That(sideSplitter.GetAttribute("aria-valuemin")).IsEqualTo("220");
        await Assert.That(sideSplitter.GetAttribute("aria-valuemax")).IsEqualTo("460");
        await Assert.That(sideSplitter.GetAttribute("aria-valuenow")).IsEqualTo("300");
        await Assert.That(sideSplitter.GetAttribute("title")).IsEqualTo("拖动调整资源列表宽度 · 双击复位");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-splitter-line")).Count).IsEqualTo(1);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsNull();

        model.SetPerformanceSidebarWidth(320);
        host.RunFrames();
        sideSplitter = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-side-splitter"))).HasSingleItem();
        await Assert.That(sideSplitter.GetAttribute("aria-valuenow")).IsEqualTo("320");
        await Assert.That(model.Ui.Peek().PerfSidebarWidth).IsEqualTo(320);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsEqualTo(320);

        model.SetPerformanceSidebarWidth(9999);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsEqualTo(PerformanceSettings.MaxSidebarWidth);
        model.SetPerformanceSidebarWidth(1);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsEqualTo(PerformanceSettings.MinSidebarWidth);

        model.SetPerformanceSidebarWidth(null);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().PerfSidebarWidth).IsNull();
        await Assert.That(model.Settings.Performance.SidebarWidth).IsNull();
        settings.Performance.SidebarWidth = 999;
        await Assert.That(settings.Normalize().Performance.SidebarWidth).IsEqualTo(PerformanceSettings.MaxSidebarWidth);
        settings.Performance.SidebarWidth = 1;
        await Assert.That(settings.Normalize().Performance.SidebarWidth).IsEqualTo(PerformanceSettings.MinSidebarWidth);
        settings.Performance.SidebarWidth = double.NaN;
        await Assert.That(settings.Normalize().Performance.SidebarWidth).IsNull();

        List<Element> resourceItems = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(resourceItems.Count).IsGreaterThanOrEqualTo(2);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-res-chart")).Count).IsEqualTo(resourceItems.Count);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-res-icon")).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Performance_sidebar_splitter_shares_accessible_drag_keyboard_and_reset_behavior()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Element Sidebar() => host.FindAll(e => HasClassToken(e, "wt-perf-side")).Single();
        Element Main() => host.FindAll(e => HasClassToken(e, "wt-perf-main")).Single();
        Element Splitter() => host.FindAll(e => HasClassToken(e, "wt-perf-side-splitter")).Single();

        Element splitter = Splitter();
        await Assert.That(HasClassToken(splitter, "wt-splitter")).IsTrue();
        await Assert.That(HasClassToken(splitter, "wt-splitter-v")).IsTrue();
        await Assert.That(splitter.GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(splitter.GetAttribute("aria-orientation")).IsEqualTo("vertical");
        await Assert.That(splitter.GetAttribute("aria-valuemin")).IsEqualTo("220");
        await Assert.That(splitter.GetAttribute("aria-valuemax")).IsEqualTo("460");
        await Assert.That(splitter.GetAttribute("aria-valuenow")).IsEqualTo("300");
        await Assert.That(splitter.Children.Count).IsEqualTo(1);
        await Assert.That(HasClassToken(splitter.Children[0], "wt-splitter-line")).IsTrue();

        double initialWidth = Sidebar().GetBoundingClientRect().Width;
        await Assert.That(initialWidth).IsCloseTo(300f, 1.5f);
        Rect handle = splitter.GetBoundingClientRect();
        double x = handle.Left + (handle.Width / 2d);
        double y = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        await Assert.That(splitter.GetStyleOverride("--wt-splitter-active")).IsNotNull();
        SendPointer(host, RawPointerEventType.Move, x + 60, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Sidebar().GetBoundingClientRect().Width).IsCloseTo(initialWidth + 60d, 2.5d).Because("sidebar width previews continuously during drag");
        SendPointer(host, RawPointerEventType.Up, x + 60, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsNotNull();
        await Assert.That(model.Settings.Performance.SidebarWidth!.Value).IsCloseTo(360d, 3d);
        await Assert.That((double)Sidebar().GetBoundingClientRect().Width).IsCloseTo(initialWidth + 60d, 3d);

        Splitter().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowLeft, "ArrowLeft", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Settings.Performance.SidebarWidth!.Value).IsCloseTo(344d, 2d);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty, KeyModifiers.Shift);
        host.RunFrames(10);
        await Assert.That(model.Settings.Performance.SidebarWidth!.Value).IsCloseTo(392d, 2d);

        Rect resetRect = Splitter().GetBoundingClientRect();
        double rx = resetRect.Left + (resetRect.Width / 2d);
        double ry = resetRect.Top + (resetRect.Height / 2d);
        for (int click = 0; click < 2; click++)
        {
            SendPointer(host, RawPointerEventType.Down, rx, ry, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(1);
            SendPointer(host, RawPointerEventType.Up, rx, ry, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(1);
        }

        host.RunFrames(20);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsNull();
        await Assert.That(Sidebar().GetBoundingClientRect().Width).IsCloseTo(300f, 1.5f);

        host.Resize(960, 600);
        host.RunFrames(20);
        model.SetPerformanceSidebarWidth(PerformanceSettings.MaxSidebarWidth);
        host.RunFrames(20);
        double minWindowSidebar = Sidebar().GetBoundingClientRect().Width;
        double minWindowMain = Main().GetBoundingClientRect().Width;
        await Assert.That(minWindowSidebar).IsLessThanOrEqualTo(400.5f).Because("the resource rail cannot squeeze the main charts below 520 px at 960 px width");
        await Assert.That(minWindowMain).IsGreaterThanOrEqualTo(519f);
        Element narrowSplitter = Splitter();
        await Assert.That(narrowSplitter.GetAttribute("aria-valuemax")).IsEqualTo("400");
        Rect narrowHandle = narrowSplitter.GetBoundingClientRect();
        double nx = narrowHandle.Left + 4;
        double ny = narrowHandle.Top + (narrowHandle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, nx, ny, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, nx + 80, ny, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        SendPointer(host, RawPointerEventType.Up, nx + 80, ny, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(Sidebar().GetBoundingClientRect().Width).IsLessThanOrEqualTo(400.5f);
        await Assert.That(Main().GetBoundingClientRect().Width).IsGreaterThanOrEqualTo(519f);
    }

    [Test]
    public async Task Detail_sheet_splitters_share_accessible_drag_keyboard_and_reset_behavior()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        ProcessRowView first = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(first);
        host.RunFrames(20);

        Element Panel() => host.FindAll(e => HasClassToken(e, "wt-sheet-panel")).Single();
        Element WidthResizer() => host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-v")).Single();
        Element HeightResizer() => host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-h")).Single();
        void DoubleClick(Element element)
        {
            Rect rect = element.GetBoundingClientRect();
            double cx = rect.Left + (rect.Width / 2d);
            double cy = rect.Top + (rect.Height / 2d);
            for (int click = 0; click < 2; click++)
            {
                SendPointer(host, RawPointerEventType.Down, cx, cy, PointerButtons.Left, PointerButtons.Left);
                host.RunFrames(1);
                SendPointer(host, RawPointerEventType.Up, cx, cy, PointerButtons.Left, PointerButtons.None);
                host.RunFrames(1);
            }

            host.RunFrames(20);
        }

        Element widthHandle = WidthResizer();
        await Assert.That(HasClassToken(widthHandle, "wt-splitter")).IsTrue();
        await Assert.That(HasClassToken(widthHandle, "wt-splitter-v")).IsTrue();
        await Assert.That(widthHandle.GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(widthHandle.GetAttribute("aria-orientation")).IsEqualTo("vertical");
        await Assert.That(widthHandle.GetAttribute("aria-valuemin")).IsEqualTo("320");
        await Assert.That(widthHandle.GetAttribute("aria-valuemax")).IsEqualTo("640");
        await Assert.That(widthHandle.GetAttribute("aria-valuenow")).IsEqualTo("448");
        await Assert.That(widthHandle.GetAttribute("title")).IsEqualTo("拖动调整详情面板宽度 · 双击复位");
        await Assert.That(widthHandle.GetAttribute("aria-label")).Contains("448").WithComparison(StringComparison.Ordinal);
        double initialPanelWidth = Panel().GetBoundingClientRect().Width;
        await Assert.That(initialPanelWidth).IsCloseTo(448f, 2f);

        Rect wr = widthHandle.GetBoundingClientRect();
        double wx = wr.Left + (wr.Width / 2d);
        double wy = wr.Top + (wr.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, wx, wy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, wx - 56, wy, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(initialPanelWidth + 56d, 3d).Because("dragging the left edge left widens the sheet live");
        SendPointer(host, RawPointerEventType.Up, wx - 56, wy, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().DetailSheetWidth).IsCloseTo(504d, 3d);
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(504d, 3d);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(initialPanelWidth + 56d, 3d);

        WidthResizer().Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowLeft, "ArrowLeft", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(520d, 2d);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty, KeyModifiers.Shift);
        host.RunFrames(10);
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(472d, 2d);

        DoubleClick(WidthResizer());
        await Assert.That(model.Ui.Peek().DetailSheetWidth).IsCloseTo(448d, 1d);
        await Assert.That(model.Ui.Peek().DetailSheetHeightPercent).IsCloseTo(72d, 1d);

        host.Resize(760, 700);
        host.RunFrames(20);
        Element heightHandle = HeightResizer();
        await Assert.That(HasClassToken(heightHandle, "wt-splitter")).IsTrue();
        await Assert.That(HasClassToken(heightHandle, "wt-splitter-h")).IsTrue();
        await Assert.That(heightHandle.GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(heightHandle.GetAttribute("aria-orientation")).IsEqualTo("horizontal");
        await Assert.That(heightHandle.GetAttribute("aria-valuemin")).IsEqualTo("30");
        await Assert.That(heightHandle.GetAttribute("aria-valuemax")).IsEqualTo("90");
        await Assert.That(heightHandle.GetAttribute("aria-valuenow")).IsEqualTo("72");
        await Assert.That(heightHandle.GetAttribute("title")).IsEqualTo("拖动调整详情面板高度 · 双击复位");
        await Assert.That(heightHandle.GetAttribute("aria-label")).Contains("72%").WithComparison(StringComparison.Ordinal);
        Rect hr = heightHandle.GetBoundingClientRect();
        await Assert.That(hr.Height).IsGreaterThan(2f);
        double hx = hr.Left + (hr.Width / 2d);
        double hy = hr.Top + (hr.Height / 2d);
        double beforePanelHeight = Panel().GetBoundingClientRect().Height;
        SendPointer(host, RawPointerEventType.Down, hx, hy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, hx, hy - 42, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Panel().GetBoundingClientRect().Height).IsGreaterThan(beforePanelHeight + 10d).Because("dragging the drawer's top edge up enlarges it live");
        SendPointer(host, RawPointerEventType.Up, hx, hy - 42, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.ProcessTable.DetailSheetHeightPercent).IsGreaterThan(72.5d);

        HeightResizer().Focus();
        host.RunFrames(2);
        double beforeKey = model.Settings.ProcessTable.DetailSheetHeightPercent;
        PressKey(host, PhysicalKey.ArrowDown, "ArrowDown", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Settings.ProcessTable.DetailSheetHeightPercent).IsCloseTo(beforeKey - 6d, 1.5d);
        PressKey(host, PhysicalKey.ArrowUp, "ArrowUp", string.Empty);
        host.RunFrames(10);
        await Assert.That(model.Settings.ProcessTable.DetailSheetHeightPercent).IsCloseTo(beforeKey, 1.5d);

        DoubleClick(HeightResizer());
        await Assert.That(model.Ui.Peek().DetailSheetWidth).IsCloseTo(448d, 1d);
        await Assert.That(model.Ui.Peek().DetailSheetHeightPercent).IsCloseTo(72d, 1d);
    }

    [Test]
    public async Task Detail_sheet_keeps_300px_main_area_and_escape_cancels_resize()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 900, 700);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.OpenDetail(model.Snapshot.Peek().Rows[0]);
        host.RunFrames(20);

        Element Panel() => host.FindAll(e => HasClassToken(e, "wt-sheet-panel")).Single();
        Element Resizer() => host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-v")).Single();
        await Assert.That(Resizer().GetAttribute("aria-valuemin")).IsEqualTo("320");
        await Assert.That(Resizer().GetAttribute("aria-valuemax")).IsEqualTo("600").Because("900 px content minus the 300 px main reserve caps the sheet at 600 px");
        model.SetDetailSheetWidth(560);
        host.RunFrames(20);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(560d, 2.5d);

        Rect handle = Resizer().GetBoundingClientRect();
        double wx = handle.Left + (handle.Width / 2d);
        double wy = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, wx, wy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, wx - 120, wy, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(600d, 3d).Because("sheet width stops at the effective max instead of squeezing the main area below 300 px");
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(560d, 1d).Because("preview does not persist before release");
        SendPointer(host, RawPointerEventType.Up, wx - 120, wy, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(600d, 2d);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(600d, 3d);

        Rect secondHandle = Resizer().GetBoundingClientRect();
        double x2 = secondHandle.Left + (secondHandle.Width / 2d);
        double y2 = secondHandle.Top + (secondHandle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x2, y2, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, x2 + 40, y2, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(560d, 3d);
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames(6);
        await Assert.That(model.Ui.Peek().DetailOpen).IsTrue().Because("Escape cancels the active resize before closing the sheet");
        await Assert.That((double)Panel().GetBoundingClientRect().Width).IsCloseTo(600d, 3d).Because("Escape restores the pre-drag width");
        SendPointer(host, RawPointerEventType.Up, x2 + 40, y2, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(10);
        await Assert.That(model.Settings.ProcessTable.DetailSheetWidth).IsCloseTo(600d, 2d).Because("cancelled drag never persists");
    }

    [Test]
    public async Task Window_minimum_constraints_keep_pages_usable_at_800x520()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        float minimumWidth = (float)ResizeConstraints.WindowMinWidth;
        float minimumHeight = (float)ResizeConstraints.WindowMinHeight;
        var host = new UiHost(page, minimumWidth, minimumHeight);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Element StatusBar() => host.FindAll(e => HasClass(e, "wt-statusbar")).Single();
        Element Content() => host.FindAll(e => HasClass(e, "wt-content")).Single();
        await Assert.That(Content().GetBoundingClientRect().Width).IsLessThanOrEqualTo(minimumWidth + 1f);
        await Assert.That(StatusBar().GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(minimumHeight + 1f);
        Element tabs = host.FindAll(e => HasClass(e, "wt-tabs")).Single();
        await Assert.That(tabs.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(StatusBar().GetBoundingClientRect().Top + 1f);

        Element processScroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        await Assert.That(processScroll.ScrollController.MaxOffset.X).IsEqualTo(0d).Because("process table fits the minimum window without horizontal scrolling");
        await Assert.That(processScroll.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(StatusBar().GetBoundingClientRect().Top + 1f);

        model.OpenDetail(model.Snapshot.Peek().Rows[0]);
        host.RunFrames(20);
        Element sheet = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
        Rect sheetRect = sheet.GetBoundingClientRect();
        Rect contentRect = Content().GetBoundingClientRect();
        await Assert.That((double)sheetRect.Width).IsCloseTo(ResizeConstraints.SheetDefaultWidth, 3d).Because("at 800 px the detail sheet stays a right-side panel with its default width");
        await Assert.That(sheetRect.Right).IsLessThanOrEqualTo(contentRect.Right + 1f);
        await Assert.That(sheetRect.Left).IsGreaterThanOrEqualTo(contentRect.Left + (float)ResizeConstraints.SheetMainMinWidth);
        await Assert.That(sheetRect.Top).IsGreaterThanOrEqualTo(contentRect.Top - 1f);
        await Assert.That(sheetRect.Bottom).IsLessThanOrEqualTo(StatusBar().GetBoundingClientRect().Top + 1f);
        Element widthHandle = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-v"))).HasSingleItem();
        await Assert.That(widthHandle.GetAttribute("aria-valuemax")).IsEqualTo("500");
        Element heightHandle = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-h"))).HasSingleItem();
        await Assert.That(heightHandle.GetBoundingClientRect().Width).IsLessThanOrEqualTo(0.1f).Because("the minimum window uses the right-side sheet, not the bottom drawer");
        List<Element> detailStats = host.FindAll(e => HasClassToken(e, "wt-detail-stat"));
        await Assert.That(detailStats.Count).IsGreaterThanOrEqualTo(2);
        Rect firstStat = detailStats[0].GetBoundingClientRect();
        Rect secondStat = detailStats[1].GetBoundingClientRect();
        await Assert.That(Math.Abs(firstStat.Top - secondStat.Top)).IsLessThan(1.5f).Because("detail summary cards keep two columns");
        await Assert.That(secondStat.Left).IsGreaterThan(firstStat.Right);
        model.CloseDetail();
        host.RunFrames(20);

        InjectPeripheralMetrics(model);
        SnapshotView beforeDisks = model.Snapshot.Peek();
        DiskDeviceMetrics baseDisk = beforeDisks.System.Disks[0];
        DiskDeviceMetrics[] extraDisks =
        [
            baseDisk,
            baseDisk with { Name = "磁盘 1", IsSystemDisk = false },
            baseDisk with { Name = "磁盘 2", IsSystemDisk = false },
            baseDisk with { Name = "磁盘 3", IsSystemDisk = false },
        ];
        SystemMetrics manyResources = beforeDisks.System with { Disks = extraDisks };
        model.Snapshot.Value = beforeDisks with { System = manyResources };
        model.History.Append(manyResources);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        model.SetPage(AppPage.Performance);
        host.RunFrames(20);
        Element perfSide = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-side"))).HasSingleItem();
        Element perfMain = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main"))).HasSingleItem();
        Rect sideRect = perfSide.GetBoundingClientRect();
        Rect mainRect = perfMain.GetBoundingClientRect();
        await Assert.That(sideRect.Right).IsLessThanOrEqualTo(mainRect.Left + 1f).Because("the resource sidebar stays to the left of the main panel at 800 px");
        await Assert.That(sideRect.Width).IsBetween(220f, 252f).Because("the sidebar shrinks within its 220-460 contract while leaving 520 px for the main panel");
        await Assert.That(sideRect.Height).IsGreaterThan(250f).Because("the sidebar spans the full content height instead of becoming a top rail");
        await Assert.That(mainRect.Width).IsGreaterThanOrEqualTo(519.5f).Because("the main panel keeps at least 520 px");
        await Assert.That(mainRect.Right).IsLessThanOrEqualTo(minimumWidth + 1f);
        await Assert.That(mainRect.Bottom).IsLessThanOrEqualTo(StatusBar().GetBoundingClientRect().Top + 1f);
        Element resList = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-res-list"))).HasSingleItem();
        await Assert.That(resList.ScrollController.MaxOffset.X).IsEqualTo(0d).Because("the resource sidebar scrolls vertically, never horizontally");
        await Assert.That((double)resList.ScrollController.MaxOffset.Y).IsGreaterThan(0d).Because("overflowing resource cards scroll up and down");
        List<Element> minimumCards = host.FindAll(e => HasClassToken(e, "wt-res-item"));
        Rect resListRect = resList.GetBoundingClientRect();
        foreach (Element card in minimumCards)
        {
            Rect cardRect = card.GetBoundingClientRect();
            await Assert.That(cardRect.Height).IsCloseTo(64f, 0.6f).Because("minimum-window resource cards keep a fixed height instead of drifting");
            await Assert.That(cardRect.Left).IsGreaterThanOrEqualTo(sideRect.Left - 1f);
            await Assert.That(cardRect.Right).IsLessThanOrEqualTo(sideRect.Right + 1f);
        }
        await Assert.That(minimumCards[0].GetBoundingClientRect().Top).IsCloseTo(resListRect.Top, 1.5f).Because("the first card stays anchored to the top of the left rail");
        resList.ScrollController.JumpTo(0, resList.ScrollController.MaxOffset.Y);
        host.RunFrames(20);
        Rect minimumListRect = resList.GetBoundingClientRect();
        await Assert.That(minimumCards[^1].GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(minimumListRect.Bottom + 1f).Because("the last resource card is reachable by scrolling the left rail at 800x520");
        Element overview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-overview"))).HasSingleItem();
        await Assert.That(overview.ScrollController.MaxOffset.X).IsEqualTo(0d);
        await Assert.That((double)overview.ScrollController.MaxOffset.Y).IsGreaterThan(0d).Because("the overview scrolls vertically instead of shrinking the chart");
        Element plot = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-plot"))).HasSingleItem();
        await Assert.That((double)plot.GetBoundingClientRect().Height).IsGreaterThanOrEqualTo(141.5d).Because("the plot keeps its minimum readable height");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card")).Count).IsGreaterThanOrEqualTo(1);

        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);
        List<Element> coreCards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(coreCards.Count).IsEqualTo(4);
        foreach (Element core in coreCards)
        {
            Rect rect = core.GetBoundingClientRect();
            await Assert.That(rect.Height).IsGreaterThanOrEqualTo(69.5f).Because("logical processor cards keep their compact minimum height");
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(mainRect.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(mainRect.Right + 1f);
        }

        model.SetCpuChartMode(CpuChartMode.Overall);
        InjectGpuWithEngines(model, "Test GPU", ["3D", "Copy", "VideoEncode", "VideoDecode"]);
        host.RunFrames(20);
        List<PerformanceResource> gpuResources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int gpuIndex = gpuResources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Gpu);
        await Assert.That(gpuIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(gpuIndex);
        host.RunFrames(20);
        Element gpuOverview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-overview"))).HasSingleItem();
        await Assert.That(gpuOverview.ScrollController.MaxOffset.X).IsEqualTo(0d);
        await Assert.That((double)gpuOverview.ScrollController.MaxOffset.Y).IsGreaterThan(0d);
        List<Element> gpuCards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(gpuCards.Count).IsEqualTo(4);
        foreach (Element card in gpuCards)
        {
            Element enginePlot = card.Children.First(child => HasClassToken(child, "wt-gpu-engine-plot"));
            await Assert.That((double)enginePlot.GetBoundingClientRect().Height).IsGreaterThanOrEqualTo(51.5d);
            await Assert.That(card.GetBoundingClientRect().Right).IsLessThanOrEqualTo(mainRect.Right + 1f);
        }

        foreach (Element memPlot in host.FindAll(e => HasClassToken(e, "wt-gpu-mem-plot")))
        {
            await Assert.That((double)memPlot.GetBoundingClientRect().Height).IsGreaterThanOrEqualTo(89.5d);
        }

        AppPage[] pages = [AppPage.Services, AppPage.Startup, AppPage.Connections, AppPage.History];
        foreach (AppPage target in pages)
        {
            model.SetPage(target);
            host.RunFrames(20);
            await Assert.That(Content().GetBoundingClientRect().Right).IsLessThanOrEqualTo(minimumWidth + 1f).Because($"{target} page fits the minimum window");
            await Assert.That(StatusBar().GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(minimumHeight + 1f);
        }

        model.OpenSettings();
        host.RunFrames(20);
        Element settings = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings"))).HasSingleItem();
        Rect settingsRect = settings.GetBoundingClientRect();
        await Assert.That(settingsRect.Width).IsLessThanOrEqualTo(minimumWidth + 1f);
        await Assert.That(settingsRect.Height).IsLessThanOrEqualTo(minimumHeight + 1f);
        await Assert.That(settingsRect.Right).IsLessThanOrEqualTo(minimumWidth + 1f);
        await Assert.That(settingsRect.Bottom).IsLessThanOrEqualTo(minimumHeight + 1f);
    }

    [Test]
    public async Task Management_column_resizer_matches_shared_keyboard_aria_and_escape_behavior()
    {
        var store = new FakeStartupStore();
        store.Items.Add(new StartupItem("browser", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\browser.exe\"", @"C:\browser.exe", false, false, "HKCU\\Run"));
        AppRuntime runtime = CreateRuntime(startup: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);

        Element Header() => host.FindAll(e => HasClass(e, "wt-mt-hcell")).First(e => e.TextContent.StartsWith("发布者", StringComparison.Ordinal));
        Element Resizer() => Header().Children.First(e => HasClass(e, "wt-mt-resizer"));
        Element resizer = Resizer();
        await Assert.That(resizer.GetAttribute("role")).IsEqualTo("separator");
        await Assert.That(resizer.GetAttribute("aria-valuemin")).IsEqualTo("72");
        await Assert.That(resizer.GetAttribute("aria-valuemax")).IsEqualTo("260");
        await Assert.That(resizer.GetAttribute("aria-valuenow")).IsEqualTo("150");

        resizer.Focus();
        host.RunFrames(2);
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Settings.Tables.Startup["publisher"]).IsCloseTo(166d, 2d);
        await Assert.That(Resizer().GetAttribute("aria-valuenow")).IsEqualTo("166");
        PressKey(host, PhysicalKey.ArrowRight, "ArrowRight", string.Empty, KeyModifiers.Shift);
        host.RunFrames(20);
        await Assert.That(model.Settings.Tables.Startup["publisher"]).IsCloseTo(214d, 2d);
        PressKey(host, PhysicalKey.Home, "Home", string.Empty);
        host.RunFrames(20);
        await Assert.That(model.Settings.Tables.Startup.ContainsKey("publisher")).IsFalse();
        await Assert.That(Resizer().GetAttribute("aria-valuenow")).IsEqualTo("150");

        Rect before = Header().GetBoundingClientRect();
        Rect handle = Resizer().GetBoundingClientRect();
        double x = handle.Left + (handle.Width / 2d);
        double y = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x + 40, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(10);
        await Assert.That((double)Header().GetBoundingClientRect().Width).IsGreaterThan((double)before.Width + 15d);
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames(10);
        await Assert.That((double)Header().GetBoundingClientRect().Width).IsCloseTo((double)before.Width, 2d).Because("Escape restores the pre-drag width");
        SendPointer(host, RawPointerEventType.Up, x + 40, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(10);
        await Assert.That(model.Settings.Tables.Startup.ContainsKey("publisher")).IsFalse();
    }

    [Test]
    public async Task Performance_sidebar_escape_cancels_drag_without_persisting()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        Element Sidebar() => host.FindAll(e => HasClassToken(e, "wt-perf-side")).Single();
        Element Splitter() => host.FindAll(e => HasClassToken(e, "wt-perf-side-splitter")).Single();
        double initialWidth = Sidebar().GetBoundingClientRect().Width;
        Rect handle = Splitter().GetBoundingClientRect();
        double x = handle.Left + (handle.Width / 2d);
        double y = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, x + 60, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        await Assert.That((double)Sidebar().GetBoundingClientRect().Width).IsCloseTo(initialWidth + 60d, 2.5d);
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames(6);
        await Assert.That((double)Sidebar().GetBoundingClientRect().Width).IsCloseTo(initialWidth, 2d).Because("Escape restores the pre-drag sidebar width");
        SendPointer(host, RawPointerEventType.Up, x + 60, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(10);
        await Assert.That(model.Settings.Performance.SidebarWidth).IsNull().Because("cancelled drag never persists the preview width");
    }

    [Test]
    public async Task PerformancePage_shows_gpu_model_and_persists_resource_order()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        SnapshotView snapshot = model.Snapshot.Peek();
        var gpu = new GpuAdapterMetrics
        {
            Index = 0,
            Name = "Test GeForce RTX 5070",
            BusiestEngine = "3D",
            UtilizationPercent = MetricValue<double>.Valid(35.7, MetricSource.Pdh),
            DedicatedMemoryBytes = 12L * 1024 * 1024 * 1024,
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
        };
        model.Snapshot.Value = snapshot with { System = snapshot.System with { Gpus = [gpu] } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        PerformanceResource? gpuResource = resources.Find(resource => resource.Kind == PerformanceResourceKind.Gpu);
        await Assert.That(gpuResource).IsNotNull();
        await Assert.That(gpuResource!.ModelName).IsEqualTo("Test GeForce RTX 5070");
        await Assert.That(host.Root.RootElement.TextContent).Contains("Test GeForce RTX 5070").WithComparison(StringComparison.Ordinal);

        model.SetPerformanceResourceOrder(["gpu-0", "cpu"], 0);
        host.RunFrames(20);
        resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources[0].Id).IsEqualTo("gpu-0");
        await Assert.That(resources[1].Id).IsEqualTo("cpu");
        await Assert.That(model.Settings.Performance.ResourceOrder[0]).IsEqualTo("gpu-0");
        await Assert.That(model.Ui.Peek().ResourceIndex).IsEqualTo(0);
        List<Element> items = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(items[0].GetAttribute("aria-label")).Contains("Test GeForce RTX 5070").WithComparison(StringComparison.Ordinal);

        settings.Performance.ResourceOrder = [" gpu-0 ", "gpu-0", "", "cpu"];
        string normalized = string.Join(',', settings.Normalize().Performance.ResourceOrder);
        await Assert.That(normalized).IsEqualTo("gpu-0,cpu");
    }

    [Test]
    public async Task PerformancePage_gpu_overview_shows_task_manager_data_and_multi_engine_grid()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        const long dedicatedTotal = 509_353_984L;
        const long reserved = 27_516_928L;
        const long sharedTotal = 16024L * 1024 * 1024;
        var gpu0 = new GpuAdapterMetrics
        {
            Index = 0,
            Name = "NVIDIA GeForce RTX 5060 Laptop GPU",
            DedicatedMemoryBytes = 7899L * 1024 * 1024,
            SharedMemoryBytes = sharedTotal,
            UtilizationPercent = MetricValue<double>.Valid(1.0, MetricSource.Pdh),
            BusiestEngine = "3D",
            Engines = [new GpuEngineSample("3D", 1.0), new GpuEngineSample("Copy", 0.0), new GpuEngineSample("Compute 0", 4.5)],
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(1.1 * 1024 * 1024 * 1024, MetricSource.Pdh),
            SharedMemoryUsedBytes = MetricValue<double>.Valid(0.0, MetricSource.Pdh),
            TemperatureCelsius = MetricValue<double>.Valid(68.5, MetricSource.D3dkmt),
        };
        var gpu1 = new GpuAdapterMetrics
        {
            Index = 1,
            Name = "AMD Radeon(TM) 610M",
            DedicatedMemoryBytes = dedicatedTotal,
            SharedMemoryBytes = sharedTotal,
            UtilizationPercent = MetricValue<double>.Valid(0.0, MetricSource.Pdh),
            BusiestEngine = "3D",
            Engines =
            [
                new GpuEngineSample("3D", 0.0),
                new GpuEngineSample("Copy", 0.0),
                new GpuEngineSample("Compute 0", 12.5),
                new GpuEngineSample("High Priority Compute", 2.5),
            ],
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(7L * 1024 * 1024, MetricSource.Pdh),
            SharedMemoryUsedBytes = MetricValue<double>.Valid(0.0, MetricSource.Pdh),
            TemperatureCelsius = MetricValue<double>.Valid(85.0, MetricSource.D3dkmt),
        };
        SnapshotView snapshot = model.Snapshot.Peek();
        SystemMetrics system = snapshot.System with { Gpus = [gpu0, gpu1] };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.History.Append(system);
        model.Hardware.Value = new HardwareOverview
        {
            CollectedAtUnixMs = 1,
            Gpus =
            [
                new GpuHardwareInfo { Index = 0, Name = gpu0.Name, DriverVersion = "32.0.16.2147", DriverDate = "2026-11-28", DirectXVersion = "12 (FL 12.1)", PciBus = 1, PciDevice = 0, PciFunction = 0, HardwareReservedBytes = 256L * 1024 * 1024 },
                new GpuHardwareInfo { Index = 1, Name = gpu1.Name, DriverVersion = "32.0.21045.35002", DriverDate = "2026-12-10", DirectXVersion = "12 (FL 12.1)", PciBus = 5, PciDevice = 0, PciFunction = 0, HardwareReservedBytes = reserved },
            ],
        };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int gpuIndex = resources.FindIndex(resource => resource.Id == "gpu-1");
        await Assert.That(gpuIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(gpuIndex);
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).DoesNotContain("硬件详情");
        await Assert.That(text).Contains("AMD Radeon(TM) 610M").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("专用 GPU 内存利用率").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("共享 GPU 内存利用率").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("7/512 MB").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("0.0/16.1 GB").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("0.0/15.6 GB").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("85 °C").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("32.0.21045.35002").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("2026-12-10").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("12 (FL 12.1)").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("PCI 总线 5、设备 0、功能 0").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("26.2 MB").WithComparison(StringComparison.Ordinal);

        Element head = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head"))).HasSingleItem();
        Element headModel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head-model"))).HasSingleItem();
        await Assert.That(headModel.TextContent).IsEqualTo("AMD Radeon(TM) 610M");
        await Assert.That(head.TextContent).DoesNotContain("°C").Because("GPU temperature is no longer shown beside the model");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head-gpu") || HasClassToken(e, "wt-perf-head-meta")).Count).IsEqualTo(0);

        // Up to four engines render in a Task Manager style 2x2 grid, each with its own dropdown selector.
        Element engineGrid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engines-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(engineGrid, "cols-2")).IsTrue().Because("four engine cards use Task Manager's two-column grid");
        List<Element> engineCards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(engineCards.Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-plot")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-mem-plot")).Count).IsEqualTo(2);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-select")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-engine-select") || HasClassToken(e, "wt-engine-menu") || HasClassToken(e, "wt-gpu-chart-value")).Count).IsEqualTo(0);
        string engineText = engineGrid.TextContent;
        await Assert.That(engineText).Contains("3D").WithComparison(StringComparison.Ordinal);
        await Assert.That(engineText).Contains("Copy").WithComparison(StringComparison.Ordinal);
        await Assert.That(engineText).Contains("Compute 0").WithComparison(StringComparison.Ordinal);
        await Assert.That(engineText).Contains("12.5%").WithComparison(StringComparison.Ordinal);
        await Assert.That(engineText).Contains("High Priority Compute").WithComparison(StringComparison.Ordinal);
        List<Element> selectors = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-select"));
        for (int slot = 0; slot < selectors.Count; slot++)
        {
            await Assert.That(selectors[slot].GetAttribute("aria-label")).IsEqualTo($"选择 GPU 引擎 {slot + 1}");
        }

        Rect firstEngine = engineCards[0].GetBoundingClientRect();
        Rect secondEngine = engineCards[1].GetBoundingClientRect();
        await Assert.That(Math.Abs(firstEngine.Top - secondEngine.Top)).IsLessThan(1.5f);
        await Assert.That(secondEngine.Left).IsGreaterThan(firstEngine.Right);
        await Assert.That(engineCards[2].GetBoundingClientRect().Top).IsGreaterThan(firstEngine.Bottom - 1f);
        await Assert.That(Math.Abs(engineCards[2].GetBoundingClientRect().Left - firstEngine.Left)).IsLessThan(1.5f);
        await Assert.That(Math.Abs(engineCards[3].GetBoundingClientRect().Top - engineCards[2].GetBoundingClientRect().Top)).IsLessThan(1.5f);

        // GPU temperature aligns with the left edge of the second statistics column (Task Manager layout).
        Element gpuStats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-gpu"))).HasSingleItem();
        List<Element> gpuRows = gpuStats.Children.First(c => HasClassToken(c, "wt-stat-rows")).Children.Where(c => HasClassToken(c, "wt-stat-row")).ToList();
        await Assert.That(gpuRows.Count).IsEqualTo(5);
        string fifthLabel = gpuRows[4].Children.First(c => HasClassToken(c, "wt-sr-label")).TextContent;
        await Assert.That(fifthLabel).IsEqualTo("GPU 温度");
        await Assert.That(Math.Abs(gpuRows[4].GetBoundingClientRect().Left - gpuRows[1].GetBoundingClientRect().Left)).IsLessThan(1.5f).Because("GPU 温度 starts at the second metrics column like Windows Task Manager");
        await Assert.That(gpuRows[4].GetBoundingClientRect().Top).IsGreaterThan(gpuRows[1].GetBoundingClientRect().Bottom - 1f);
        await Assert.That(ShellStyles.Css).Contains(".wt-page-performance .wt-stats-card.is-gpu .wt-stat-row:nth-child(5) { grid-column: 2; }");
    }

    [Test]
    public async Task PerformancePage_headers_show_disk_model_network_model_and_network_swatches()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int diskIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Disk);
        await Assert.That(diskIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(diskIndex);
        host.RunFrames(20);
        Element diskHeader = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head"))).HasSingleItem();
        Element diskModel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head-model"))).HasSingleItem();
        await Assert.That(diskModel.TextContent).IsEqualTo("Samsung SSD 990 PRO 2TB").Because("disk header shows the drive model in the top-right");
        await Assert.That(diskHeader.TextContent).DoesNotContain("响应");

        int networkIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Network);
        await Assert.That(networkIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(networkIndex);
        host.RunFrames(20);
        Element networkHeader = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head"))).HasSingleItem();
        Element networkModel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head-model"))).HasSingleItem();
        await Assert.That(networkModel.TextContent).IsEqualTo("Realtek USB 2.5GbE Family Controller").Because("network header shows the adapter model in the top-right");
        await Assert.That(networkHeader.TextContent).DoesNotContain("↓");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-legend")).Count).IsEqualTo(0).Because("the network chart head no longer repeats color legend markers; the bottom statistics own the swatches");
        await Assert.That(ShellStyles.Css).Contains(".wt-page-performance .wt-stats-card.is-network .wt-sr-val { font-size: 28px; }");

        Element stats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-network"))).HasSingleItem();
        Element statRows = stats.Children.First(child => HasClassToken(child, "wt-stat-rows"));
        List<Element> rows = statRows.Children.Where(child => HasClassToken(child, "wt-stat-row")).ToList();
        await Assert.That(rows.Count).IsEqualTo(2);
        Element sendRow = rows[0];
        Element receiveRow = rows[1];
        Element sendLabel = sendRow.Children.First(child => HasClassToken(child, "wt-sr-label"));
        Element receiveLabel = receiveRow.Children.First(child => HasClassToken(child, "wt-sr-label"));
        await Assert.That(sendLabel.TextContent).IsEqualTo("发送");
        await Assert.That(receiveLabel.TextContent).IsEqualTo("接收");
        await Assert.That(HasClassToken(sendLabel, "has-swatch")).IsTrue();
        await Assert.That(HasClassToken(receiveLabel, "has-swatch")).IsTrue();
        Element sendSwatch = sendLabel.Children.First(child => HasClassToken(child, "wt-stat-swatch"));
        Element receiveSwatch = receiveLabel.Children.First(child => HasClassToken(child, "wt-stat-swatch"));
        await Assert.That(HasClassToken(sendSwatch, "swatch-send")).IsTrue().Because("发送 matches the orange send curve");
        await Assert.That(HasClassToken(receiveSwatch, "swatch-receive")).IsTrue().Because("接收 matches the blue receive curve");
        Rect sendSwatchRect = sendSwatch.GetBoundingClientRect();
        Rect sendTextRect = sendLabel.Children.Last().GetBoundingClientRect();
        await Assert.That(sendSwatchRect.Width).IsBetween(1.5f, 4f).Because("the colored marker is a vertical line");
        await Assert.That(sendSwatchRect.Height).IsGreaterThan(8f);
        await Assert.That(sendSwatchRect.Right).IsLessThanOrEqualTo(sendTextRect.Left + 0.5f).Because("the colored line sits to the left of the 发送 label");
        await Assert.That(Math.Abs((sendSwatchRect.Top + (sendSwatchRect.Height / 2)) - (sendTextRect.Top + (sendTextRect.Height / 2)))).IsLessThan(4f).Because("the vertical marker is centered beside the label");

        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-stat-swatch { width: 2.5px; height: 12px; border-radius: 999px; flex: none; display: inline-block; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-stat-swatch.swatch-send { background: #f59e0b; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-stat-swatch.swatch-receive { background: #3b82f6; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-label.has-swatch { display: flex; align-items: center; gap: 6px; }");
    }

    [Test]
    public async Task PerformancePage_gpu_multi_engine_grid_scales_and_fits_minimum_size()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        void Click(Element element)
        {
            Rect rect = element.GetBoundingClientRect();
            double x = rect.Left + (rect.Width / 2);
            double y = rect.Top + (rect.Height / 2);
            SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(12);
        }

        void ClickPoint(double x, double y)
        {
            SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(12);
        }

        Element SelectorIn(Element card) =>
            card.Children.First(child => HasClassToken(child, "wt-gpu-engine-head"))
                .Children.First(child => HasClassToken(child, "wt-gpu-engine-select"));
        Element ValueIn(Element card) =>
            card.Children.First(child => HasClassToken(child, "wt-gpu-engine-head"))
                .Children.First(child => HasClassToken(child, "wt-gpu-engine-val"));
        List<Element> MenuItems() =>
            host.FindAll(e => HasClassToken(e, "wt-gpu-engine-item"));

        string[] eightEngines = ["3D", "Copy", "Compute 0", "Timer 0", "Security 1", "High Priority Compute", "Video Decode 1", "Video Encode"];
        InjectGpuWithEngines(model, "Test GPU", eightEngines);
        host.RunFrames(20);
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int gpuIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Gpu);
        await Assert.That(gpuIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(gpuIndex);
        host.RunFrames(20);

        // Only four engine cards are shown (2x2), with Task Manager's default engine picks.
        Element grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engines-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(grid, "cols-2")).IsTrue().Because("four engine cards always arrange in a two-column grid");
        List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(cards.Count).IsEqualTo(4);
        string[] defaultNames = cards.Select(SelectorIn).Select(selector => selector.TextContent).ToArray();
        await Assert.That(defaultNames).IsEquivalentTo(["3D", "Copy", "Video Encode", "Video Decode 1"], CollectionOrdering.Matching);
        Rect overviewRect = host.FindAll(e => HasClassToken(e, "wt-gpu-overview")).Single().GetBoundingClientRect();
        Rect firstCard = cards[0].GetBoundingClientRect();
        foreach (Element card in cards)
        {
            Rect rect = card.GetBoundingClientRect();
            Rect plot = card.Children.First(child => HasClassToken(child, "wt-gpu-engine-plot")).GetBoundingClientRect();
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(overviewRect.Top - 1f);
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(overviewRect.Bottom + 1f);
            await Assert.That(Math.Abs(rect.Width - firstCard.Width)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(Math.Abs(rect.Height - firstCard.Height)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(plot.Height).IsGreaterThan(10f);
        }

        await Assert.That(Math.Abs(cards[1].GetBoundingClientRect().Top - firstCard.Top)).IsLessThan(1.5f).Because("two engine charts share the first row");
        await Assert.That(cards[2].GetBoundingClientRect().Top).IsGreaterThan(firstCard.Bottom - 1f).Because("the remaining two engines wrap to the second row");
        await Assert.That(Math.Abs(cards[2].GetBoundingClientRect().Left - firstCard.Left)).IsLessThan(1.5f);

        // Each card owns a dropdown with every adapter engine; picking one changes only that slot.
        Element firstSelector = SelectorIn(cards[0]);
        Click(firstSelector);
        await Assert.That(model.Ui.Peek().GpuEngineMenuAdapter).IsEqualTo(0);
        await Assert.That(model.Ui.Peek().GpuEngineMenuSlot).IsEqualTo(0);
        Element firstMenu = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu"))).HasSingleItem();
        await Assert.That(HasClassToken(firstMenu, "wt-gpu-engine-menu")).IsTrue();
        await Assert.That(MenuItems().Count).IsEqualTo(8);
        await Assert.That(MenuItems().Any(item => HasClassToken(item, "active") && item.TextContent.Contains("3D", StringComparison.Ordinal))).IsTrue();
        await Assert.That(HasClassToken(firstMenu, "cols-1")).IsTrue().Because("eight engines fit in one dropdown column");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-backdrop")).Count).IsEqualTo(0);

        Element timerItem = await Assert.That(MenuItems().Where(item => item.TextContent.Contains("Timer 0", StringComparison.Ordinal))).HasSingleItem();
        Click(timerItem);
        await Assert.That(model.Ui.Peek().GpuEngineMenuSlot).IsEqualTo(-1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(0);
        cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(SelectorIn(cards[0]).TextContent).IsEqualTo("Timer 0");
        await Assert.That(ValueIn(cards[0]).TextContent).IsEqualTo("22.5%");
        await Assert.That(SelectorIn(cards[1]).TextContent).IsEqualTo("Copy").Because("changing slot 0 leaves the other cards untouched");

        Click(SelectorIn(cards[1]));
        Element secondMenu = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu"))).HasSingleItem();
        await Assert.That(secondMenu.GetAttribute("aria-label")).IsEqualTo("GPU 引擎列表");
        Element highPriorityItem = await Assert.That(MenuItems().Where(item => item.TextContent.Contains("High Priority Compute", StringComparison.Ordinal))).HasSingleItem();
        Click(highPriorityItem);
        cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(SelectorIn(cards[1]).TextContent).IsEqualTo("High Priority Compute");
        await Assert.That(SelectorIn(cards[0]).TextContent).IsEqualTo("Timer 0");

        // Per-adapter choices survive switching resources and returning to the GPU page.
        int cpuIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Cpu);
        model.SelectResource(cpuIndex);
        host.RunFrames(12);
        model.SelectResource(gpuIndex);
        host.RunFrames(12);
        cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(SelectorIn(cards[0]).TextContent).IsEqualTo("Timer 0");
        await Assert.That(SelectorIn(cards[1]).TextContent).IsEqualTo("High Priority Compute");

        // Clicking anywhere outside the dropdown closes it, including blank areas of the page.
        Click(SelectorIn(cards[2]));
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(1);
        Rect overviewBlank = host.FindAll(e => HasClassToken(e, "wt-gpu-overview")).Single().GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Down, overviewBlank.Left + (overviewBlank.Width / 2), overviewBlank.Bottom - 4, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(12);
        SendPointer(host, RawPointerEventType.Up, overviewBlank.Left + (overviewBlank.Width / 2), overviewBlank.Bottom - 4, PointerButtons.Left, PointerButtons.None);
        await Assert.That(model.Ui.Peek().GpuEngineMenuSlot).IsEqualTo(-1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(0);

        // Clicking empty space in the page header also dismisses the dropdown.
        Click(SelectorIn(cards[2]));
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(1);
        Element mainArea = host.FindAll(e => HasClassToken(e, "wt-perf-main")).Single();
        Rect mainRect = mainArea.GetBoundingClientRect();
        ClickPoint(mainRect.Right - 18, mainRect.Top + 10);
        await Assert.That(model.Ui.Peek().GpuEngineMenuSlot).IsEqualTo(-1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(0);

        host.Resize(960, 600);
        host.RunFrames(20);
        List<Element> smallCards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(smallCards.Count).IsEqualTo(4);
        await Assert.That(ReferenceEquals(cards[0], smallCards[0])).IsTrue().Because("window resizing relayouts existing engine cards");
        Rect smallFirst = smallCards[0].GetBoundingClientRect();
        Rect smallOverview = host.FindAll(e => HasClassToken(e, "wt-gpu-overview")).Single().GetBoundingClientRect();
        Element smallGrid = host.FindAll(e => HasClassToken(e, "wt-gpu-engines-grid")).Single();
        await Assert.That(smallFirst.Height).IsLessThan(firstCard.Height - 1f);
        await Assert.That(smallGrid.GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(smallOverview.Top - 1f);
        foreach (Element card in smallCards)
        {
            Rect rect = card.GetBoundingClientRect();
            Rect plot = card.Children.First(child => HasClassToken(child, "wt-gpu-engine-plot")).GetBoundingClientRect();
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(smallOverview.Top - 1f);
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(smallOverview.Bottom + 1f);
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(smallOverview.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(smallOverview.Right + 1f);
            await Assert.That(plot.Height).IsGreaterThan(6f);
        }

        Element main = host.FindAll(e => HasClassToken(e, "wt-perf-main")).Single();
        Element statsCard = host.FindAll(e => HasClassToken(e, "wt-stats-card")).Single();
        await Assert.That(statsCard.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(main.GetBoundingClientRect().Bottom + 1f);

        // Adapters with more than four engines still show four cards, while every engine stays selectable.
        string[] elevenEngines = [.. eightEngines, "OFA 0", "JPEG Decode 0", "VR"];
        InjectGpuWithEngines(model, "Test GPU", elevenEngines);
        host.RunFrames(20);
        grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engines-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(grid, "cols-2")).IsTrue();
        List<Element> denseCards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(denseCards.Count).IsEqualTo(4);
        Rect denseOverview = host.FindAll(e => HasClassToken(e, "wt-gpu-overview")).Single().GetBoundingClientRect();
        foreach (Element card in denseCards)
        {
            Rect rect = card.GetBoundingClientRect();
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(denseOverview.Top - 1f);
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(denseOverview.Bottom + 1f);
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(denseOverview.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(denseOverview.Right + 1f);
        }

        Click(SelectorIn(denseCards[3]));
        Element denseMenu = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu"))).HasSingleItem();
        await Assert.That(MenuItems().Count).IsEqualTo(11).Because("all engines remain available from each dropdown");
        await Assert.That(HasClassToken(denseMenu, "cols-2")).IsTrue().Because("more than eight engines use a two-column dropdown without scrolling");
        await Assert.That(HasClassToken(denseMenu, "align-right")).IsTrue().Because("the right-hand engine card opens its dropdown aligned to the right edge");
        await Assert.That(denseMenu.GetAttribute("style")).Contains("grid-template-rows:repeat(6,minmax(27px,auto));").WithComparison(StringComparison.Ordinal);
        Rect denseMenuRect = denseMenu.GetBoundingClientRect();
        await Assert.That(denseMenuRect.Bottom).IsLessThanOrEqualTo(denseOverview.Bottom + 1f).Because("the full engine dropdown remains visible without scrolling");
        Click(SelectorIn(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"))[3]));
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu")).Count).IsEqualTo(0);

        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engines-grid {");
        await Assert.That(css).Contains("grid-template-columns: repeat(2, minmax(0, 1fr));");
        await Assert.That(css).Contains("grid-auto-rows: minmax(0, 1fr); gap: 8px; align-content: stretch;");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-select {");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-menu {");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-menu.cols-2 { width: 396px; grid-template-columns: repeat(2, minmax(0, 1fr)); }");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-menu.align-right { left: auto; right: 4px; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-card.menu-open { overflow: visible; z-index: 22; }");
        await Assert.That(css).DoesNotContain(".wt-gpu-engines-grid.cols-6");
        await Assert.That(css).DoesNotContain(".wt-gpu-engine-backdrop");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-menu {");
        await Assert.That(css).DoesNotContain(".wt-page-performance .wt-gpu-engine-menu {\n            position: absolute; left: 4px; top: 28px; min-width: 210px;");
    }

    [Test]
    public async Task PerformancePage_gpu_single_engine_view_switches_any_engine_and_restores_grid()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectGpuWithEngines(model, "Test GPU", ["3D", "Copy", "Compute 0", "High Priority Compute"]);
        host.RunFrames(20);
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int gpuIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Gpu);
        await Assert.That(gpuIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(gpuIndex);
        host.RunFrames(20);

        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card")).Count).IsEqualTo(4);
        Element singleButton = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg-btn") && e.TextContent == "单引擎")).HasSingleItem();
        ClickElementCenter(host, singleButton);
        await Assert.That(model.Ui.Peek().GpuSingleEngineView).IsTrue();
        Element singleGrid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engines-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(singleGrid, "cols-1")).IsTrue();
        await Assert.That(HasClassToken(singleGrid, "is-single")).IsTrue();
        List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        await Assert.That(cards.Count).IsEqualTo(1);
        await Assert.That(HasClassToken(cards[0], "is-single")).IsTrue();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-plot")).Count).IsEqualTo(1);
        Element selector = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-select"))).HasSingleItem();
        await Assert.That(selector.GetAttribute("aria-label")).IsEqualTo("选择 GPU 引擎");
        await Assert.That(selector.TextContent).IsEqualTo("3D");
        Element singleValue = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-val"))).HasSingleItem();
        Element singlePlot = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-plot"))).HasSingleItem();
        Rect cardRect = cards[0].GetBoundingClientRect();
        Rect plotRect = singlePlot.GetBoundingClientRect();
        await Assert.That(plotRect.Width).IsGreaterThan(200f);
        await Assert.That(plotRect.Height).IsGreaterThan(60f).Because("the single-engine mode keeps a large dynamic chart");
        await Assert.That(cardRect.Width).IsGreaterThan(500f);

        ClickElementCenter(host, selector);
        await Assert.That(model.Ui.Peek().GpuEngineMenuSlot).IsEqualTo(4);
        Element menu = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-menu"))).HasSingleItem();
        await Assert.That(menu.Children.Count).IsEqualTo(4);
        Element computeItem = await Assert.That(menu.Children.Where(item => item.TextContent.Contains("Compute 0", StringComparison.Ordinal))).HasSingleItem();
        ClickElementCenter(host, computeItem);
        cards = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"));
        selector = cards[0].Children.First(child => HasClassToken(child, "wt-gpu-engine-head")).Children.First(child => HasClassToken(child, "wt-gpu-engine-select"));
        singleValue = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-val")).Single();
        await Assert.That(selector.TextContent).IsEqualTo("Compute 0");
        await Assert.That(singleValue.TextContent).IsEqualTo("15.0%");
        await Assert.That(model.Ui.Peek().GpuSingleEngineView).IsTrue();

        host.Resize(960, 600);
        host.RunFrames(20);
        Rect smallOverview = host.FindAll(e => HasClassToken(e, "wt-gpu-overview")).Single().GetBoundingClientRect();
        Rect smallCard = host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card")).Single().GetBoundingClientRect();
        await Assert.That(smallCard.Left).IsGreaterThanOrEqualTo(smallOverview.Left - 1f);
        await Assert.That(smallCard.Right).IsLessThanOrEqualTo(smallOverview.Right + 1f);
        await Assert.That(smallCard.Bottom).IsLessThanOrEqualTo(smallOverview.Bottom + 1f);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-plot")).Single().GetBoundingClientRect().Height).IsGreaterThan(30f);

        Element multiButton = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg-btn") && e.TextContent == "多引擎")).HasSingleItem();
        ClickElementCenter(host, multiButton);
        await Assert.That(model.Ui.Peek().GpuSingleEngineView).IsFalse();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card") && HasClassToken(e, "is-single")).Count).IsEqualTo(0);

        // Returning to single-engine mode keeps its own engine choice separate from the four-card slots.
        ClickElementCenter(host, await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg-btn") && e.TextContent == "单引擎")).HasSingleItem());
        Element restoredCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-engine-card"))).HasSingleItem();
        await Assert.That(restoredCard.Children.First(child => HasClassToken(child, "wt-gpu-engine-head")).TextContent).Contains("Compute 0").WithComparison(StringComparison.Ordinal);
        await Assert.That(restoredCard.Children.First(child => HasClassToken(child, "wt-gpu-engine-head")).TextContent).Contains("15.0%").WithComparison(StringComparison.Ordinal);
    }

    private static void InjectGpuWithEngines(AppModel model, string name, IReadOnlyList<string> engineNames)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        GpuEngineSample[] engines = engineNames
            .Select((engine, index) => new GpuEngineSample(engine, index % 4 * 7.5))
            .ToArray();
        var gpu = new GpuAdapterMetrics
        {
            Index = 0,
            Name = name,
            BusiestEngine = engineNames.Count > 0 ? engineNames[0] : "3D",
            UtilizationPercent = MetricValue<double>.Valid(35.7, MetricSource.Pdh),
            DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
            SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
            SharedMemoryUsedBytes = MetricValue<double>.Valid(512L * 1024 * 1024, MetricSource.Pdh),
            TemperatureCelsius = MetricValue<double>.Valid(69, MetricSource.D3dkmt),
            Engines = engines,
        };
        SystemMetrics system = snapshot.System with { Gpus = [gpu] };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
    }

    [Test]
    public async Task PerformancePage_cpu_overview_uses_v18_layout_alignment_and_statistics_hierarchy()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element overview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-overview"))).HasSingleItem();
        Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
        await Assert.That(HasClassToken(statsCard, "is-cpu")).IsTrue();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-title")).Count).IsEqualTo(0).Because("statistics sit below charts without a separate section title, matching GPU");
        await Assert.That(overview.Children[0].TextContent).Contains("当前 CPU 总利用率").WithComparison(StringComparison.Ordinal);

        Element chartBody = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
        Element firstCore = host.FindAll(e => HasClassToken(e, "wt-core")).First();
        Rect coreRect = firstCore.GetBoundingClientRect();
        Rect statsRect = statsCard.GetBoundingClientRect();
        await Assert.That(statsRect.Top).IsGreaterThanOrEqualTo(chartBody.GetBoundingClientRect().Bottom - 1f).Because("CPU statistics dock below the chart/grid area like GPU statistics");
        await Assert.That(statsRect.Top).IsGreaterThanOrEqualTo(coreRect.Bottom - 1f);
        await Assert.That(chartBody.GetBoundingClientRect().Bottom).IsGreaterThanOrEqualTo(coreRect.Bottom - 1f).Because("core cards stay inside the chart body");
        Element numaButton = host.FindAll(e => HasClassToken(e, "wt-seg-btn") && e.TextContent == "NUMA").First();
        Element numaSeg = numaButton.Parent!;
        Element modelText = host.FindAll(e => HasClassToken(e, "wt-perf-head-model")).First();
        Element headerHwRows = host.FindAll(e => HasClassToken(e, "wt-hw-rows")).First();
        await Assert.That(Math.Abs(modelText.GetBoundingClientRect().Right - numaSeg.GetBoundingClientRect().Right)).IsLessThan(1.5f).Because("CPU model right edge aligns with the CPU mode control edge");
        await Assert.That(Math.Abs(modelText.GetBoundingClientRect().Right - headerHwRows.GetBoundingClientRect().Right)).IsLessThan(1.5f).Because("CPU model aligns with the statistics content right edge");

        Element tip = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-tip"))).HasSingleItem();
        await Assert.That(tip.TextContent).IsEqualTo("当前 CPU 总利用率");
        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-metric-tip");
        await Assert.That(css).Contains("left: calc(100% + 10px); top: 50%; transform: translateY(-50%);");
        await Assert.That(css).Contains(".wt-page-performance .wt-metric-line:hover .wt-metric-tip { display: inline-flex; }");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-caption")).Count).IsEqualTo(0).Because("hardware caption is removed; spacing separates the hardware group");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows")).Count).IsEqualTo(1);
        await Assert.That(css).Contains("grid-template-columns: minmax(0, 1.3fr) minmax(220px, 320px); gap: 16px 34px; align-items: start;");

        // Overall mode: the plot tile starts below the header/seg row, with the unified statistics block below it.
        model.SetCpuChartMode(CpuChartMode.Overall);
        host.RunFrames(20);
        Element overallChartHead = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-head"))).HasSingleItem();
        Element tile = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-tile"))).HasSingleItem();
        Element overallStats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
        Rect statsMetricsRect = overallStats.Children.First(child => HasClassToken(child, "wt-stat-rows")).GetBoundingClientRect();
        Rect statsFactsRect = overallStats.Children.First(child => HasClassToken(child, "wt-hw-rows")).GetBoundingClientRect();
        await Assert.That(tile.TextContent).DoesNotContain("总体");
        await Assert.That(tile.TextContent).DoesNotContain("逻辑处理器");
        await Assert.That(tile.TextContent).DoesNotContain("NUMA");
        await Assert.That(tile.TextContent).DoesNotContain("当前 CPU 总利用率");
        Element overallTip = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-tip"))).HasSingleItem();
        await Assert.That(overallTip.TextContent).IsEqualTo("当前 CPU 总利用率");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-label")).Count).IsEqualTo(0).Because("CPU utilization label lives in the hover tooltip in every mode");
        await Assert.That(overallStats.GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(tile.GetBoundingClientRect().Bottom - 1f).Because("stats sit below the chart tile");
        await Assert.That(tile.GetBoundingClientRect().Top + 1f).IsGreaterThanOrEqualTo(overallChartHead.GetBoundingClientRect().Bottom - 1f).Because("chart tile starts below the header row");
        await Assert.That(Math.Abs(tile.GetBoundingClientRect().Left - statsMetricsRect.Left)).IsLessThan(1.5f).Because("chart tile aligns with the left edge of the statistics content");
        await Assert.That(Math.Abs(tile.GetBoundingClientRect().Right - statsFactsRect.Right)).IsLessThan(1.5f).Because("chart tile aligns with the right edge of the statistics content");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-tile {");
        await Assert.That(css).Contains("padding: 0; background: transparent; border-radius: 0; overflow: hidden;");
        await Assert.That(css).Contains(".wt-page-performance .wt-cores-block.expanded .wt-core { height: 100%; max-height: none; min-height: 0; padding: 7px 8px 6px; border-radius: 6px; background: var(--wt-surface); gap: 4px; }").Because("logical processor cards keep their surface background");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-val { color: var(--wt-fg2); font-size: 24px; font-weight: 400;");
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-val { font-size: 13px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-label::after { content: \":\"; }").Because("hardware facts use Task Manager style label colons");
    }

    [Test]
    public async Task PerformancePage_cpu_and_gpu_statistics_share_layout_and_regular_dynamic_numbers()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Refresh.ForegroundIntervalSeconds = 1;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1024, 768);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
        await Assert.That(HasClassToken(statsCard, "is-cpu")).IsTrue();
        Element firstCore = host.FindAll(e => HasClassToken(e, "wt-core")).First();
        await Assert.That(statsCard.GetBoundingClientRect().Top).IsGreaterThan(firstCore.GetBoundingClientRect().Bottom - 1f).Because("CPU statistics dock below the logical processor grid");
        Element statRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stat-rows"))).HasSingleItem();
        Element hwRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
        Rect leftRect = statRows.GetBoundingClientRect();
        Rect rightRect = hwRows.GetBoundingClientRect();
        await Assert.That(rightRect.Left).IsGreaterThan(leftRect.Right).Because("dynamic metrics and hardware facts share the GPU-style two-area statistics block");
        await Assert.That(Math.Abs(leftRect.Top - rightRect.Top)).IsLessThan(1.5f).Because("dynamic metrics and hardware facts start on the same top edge");
        await Assert.That(statRows.Children.Count(e => HasClassToken(e, "wt-stat-row"))).IsEqualTo(6);
        await Assert.That(hwRows.Children.Count(e => HasClassToken(e, "wt-hw-row"))).IsEqualTo(8);
        List<Element> metricRows = statRows.Children.Where(e => HasClassToken(e, "wt-stat-row")).ToList();
        Rect firstMetric = metricRows[0].GetBoundingClientRect();
        Rect secondMetric = metricRows[1].GetBoundingClientRect();
        Rect thirdMetric = metricRows[2].GetBoundingClientRect();
        await Assert.That(Math.Abs(firstMetric.Top - secondMetric.Top)).IsLessThan(1.5f).Because("metrics use a two-column grid like GPU statistics");
        await Assert.That(secondMetric.Left).IsGreaterThan(firstMetric.Right);
        await Assert.That(thirdMetric.Top).IsGreaterThan(firstMetric.Bottom);

        Element utilizationRow = metricRows[0];
        Element utilizationValue = utilizationRow.Children.First(e => HasClassToken(e, "wt-sr-val"));
        await Assert.That(utilizationRow.TextContent).Contains("利用率").WithComparison(StringComparison.Ordinal);
        await Assert.That(utilizationValue.TextContent).Contains("12.5%").WithComparison(StringComparison.Ordinal);
        foreach (Element row in metricRows)
        {
            Element value = row.Children.First(e => HasClassToken(e, "wt-sr-val"));
            Rect rowRect = row.GetBoundingClientRect();
            Rect valueRect = value.GetBoundingClientRect();
            await Assert.That(valueRect.Width).IsGreaterThan(10f);
            await Assert.That(valueRect.Right).IsLessThanOrEqualTo(rowRect.Right + 1f).Because($"metric '{value.TextContent}' stays inside its grid cell");
        }

        string css = ShellStyles.Css;
        await Assert.That(css).DoesNotContain("硬件信息");
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-label::after { content: \":\"; }");
        await Assert.That(css).Contains("grid-template-columns: minmax(0, 1.3fr) minmax(220px, 320px); gap: 16px 34px; align-items: start;");
        await Assert.That(css).Contains(".wt-page-performance .wt-stat-rows { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px 28px; align-content: start; padding: 0; overflow: visible; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-label { color: var(--wt-muted-fg); font-size: 12px; font-weight: 400; line-height: 1.25;");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-val { color: var(--wt-fg2); font-size: 24px; font-weight: 400; line-height: 1.15; letter-spacing: -0.01em; text-align: left; font-variant-numeric: tabular-nums; white-space: nowrap; justify-self: start; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-val { font-size: 13px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: normal; overflow-wrap: anywhere; text-align: right; min-width: 0; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-metric-big { font-size: 30px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-engine-val { flex: none; font-size: 15px; font-weight: 400; letter-spacing: -0.01em; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: nowrap; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-res-value { flex: 0 0 auto; font-size: 13px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-page-performance .wt-core-util { color: var(--wt-fg2); font-weight: 400; }");
        await Assert.That(css).Contains(".wt-kpi-val { font-size: 17px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-detail-stat-value { font-size: 15px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-head-summary { color: var(--wt-table-head-fg); font-size: 15px; font-weight: 400;");
        await Assert.That(css).Contains(".wt-quick-tile-value { font-size: 15px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-numa-val { font-size: 18px; font-weight: 400; color: var(--wt-fg2);");
        await Assert.That(css).Contains(".wt-core-freq { display: none; }");
        await Assert.That(css).Contains("background: var(--wt-bg); border-radius: 8px;");

        // GPU statistics use the same DOM and grid.
        var gpu = new GpuAdapterMetrics
        {
            Index = 0,
            Name = "Test GPU",
            BusiestEngine = "3D",
            UtilizationPercent = MetricValue<double>.Valid(25, MetricSource.Pdh),
            DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
            SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
            SharedMemoryUsedBytes = MetricValue<double>.Valid(512L * 1024 * 1024, MetricSource.Pdh),
            TemperatureCelsius = MetricValue<double>.Valid(69, MetricSource.D3dkmt),
            Engines = [new GpuEngineSample("3D", 25)],
        };
        SnapshotView snapshot = model.Snapshot.Peek();
        SystemMetrics system = snapshot.System with { Gpus = [gpu] };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int gpuIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Gpu);
        await Assert.That(gpuIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(gpuIndex);
        host.RunFrames(20);

        Element gpuStats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
        await Assert.That(HasClassToken(gpuStats, "is-gpu")).IsTrue();
        Element gpuRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stat-rows"))).HasSingleItem();
        Element gpuFacts = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
        await Assert.That(gpuRows.Children.Count(e => HasClassToken(e, "wt-stat-row") && e.TextContent.Contains("利用率", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(gpuRows.Children.Count(e => HasClassToken(e, "wt-stat-row"))).IsEqualTo(5);
        await Assert.That(gpuFacts.Children.Count(e => HasClassToken(e, "wt-hw-row"))).IsEqualTo(5);
        await Assert.That(Math.Abs(gpuRows.GetBoundingClientRect().Top - gpuFacts.GetBoundingClientRect().Top)).IsLessThan(1.5f);
        await Assert.That(gpuFacts.GetBoundingClientRect().Left).IsGreaterThan(gpuRows.GetBoundingClientRect().Right);
        Element gpuOverview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-overview"))).HasSingleItem();
        List<Element> gpuChildren = gpuOverview.Children.ToList();
        await Assert.That(gpuChildren.IndexOf(gpuStats)).IsEqualTo(gpuChildren.Count - 1).Because("GPU stats remain the bottom block and use the shared stats structure");
    }

    [Test]
    public async Task PerformancePage_overview_hover_tips_and_statistics_sections_are_unified()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        var expectations = new (PerformanceResourceKind Kind, string Tip, int DynamicRows, int HardwareRows)[]
        {
            (PerformanceResourceKind.Memory, "已用内存 / 物理内存总量", 6, 4),
            (PerformanceResourceKind.Disk, "磁盘活动时间占比", 4, 6),
            (PerformanceResourceKind.Network, "接收与发送总吞吐量", 2, 7),
            (PerformanceResourceKind.Battery, "剩余电量 · 使用中（放电）", 5, 5),
        };

        foreach ((PerformanceResourceKind kind, string tipText, int dynamicCount, int hardwareCount) in expectations)
        {
            int index = resources.FindIndex(resource => resource.Kind == kind);
            await Assert.That(index).IsGreaterThanOrEqualTo(0);
            model.SelectResource(index);
            host.RunFrames(20);

            Element yaxis = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-yaxis"))).HasSingleItem();
            List<Element> yticks = yaxis.Children.ToList();
            await Assert.That(yticks.Count).IsEqualTo(5).Because($"{kind} main chart keeps five percentage ticks");
            Rect yaxisRect = yaxis.GetBoundingClientRect();
            Element chartHead = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-head"))).HasSingleItem();
            Element chartHost = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-host"))).HasSingleItem();
            Rect hostRect = chartHost.GetBoundingClientRect();
            await Assert.That(Math.Abs(yaxisRect.Left - chartHead.GetBoundingClientRect().Left)).IsLessThan(3f).Because($"{kind} percentage axis hugs the left content edge within the 2 px panel inset");
            await Assert.That(Math.Abs(hostRect.Left - chartHead.GetBoundingClientRect().Left)).IsLessThan(3f).Because($"{kind} main plot hugs the left content edge instead of leaving a y-axis gutter");
            await Assert.That(yaxisRect.Left).IsGreaterThanOrEqualTo(hostRect.Left - 1f).Because($"{kind} percentage ticks overlay the chart");
            await Assert.That(yaxisRect.Left).IsLessThanOrEqualTo(hostRect.Left + 2f).Because($"{kind} percentage ticks sit on the chart's left edge");
            await Assert.That(yaxisRect.Right).IsGreaterThan(hostRect.Left + 12f).Because($"{kind} percentage ticks are drawn above the plot area");
            float firstTickLeft = yticks[0].GetBoundingClientRect().Left;
            foreach (Element ytick in yticks)
            {
                await Assert.That(Math.Abs(ytick.GetBoundingClientRect().Left - firstTickLeft)).IsLessThan(1f).Because($"{kind} percentage ticks are left-aligned instead of right-aligned");
            }

            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-label")).Count).IsEqualTo(0).Because("metric labels live only in hover tips across all resources");
            Element tip = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-tip"))).HasSingleItem();
            await Assert.That(tip.TextContent).IsEqualTo(tipText);
            Element bigValue = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-metric-big"))).HasSingleItem();
            await Assert.That(tip.Parent).IsEqualTo(bigValue.Parent).Because("the hover tip anchors to the big metric value width");
            await Assert.That(HasClassToken(tip.Parent!, "wt-metric-value")).IsTrue();

            Rect bigRect = bigValue.GetBoundingClientRect();
            SendPointer(host, RawPointerEventType.Move, bigRect.Left + bigRect.Width / 2, bigRect.Top + bigRect.Height / 2, PointerButtons.None, PointerButtons.None);
            host.RunFrames(3);
            await Assert.That(tip.ComputedStyle?.Display.ToString()).IsNotEqualTo("None").Because($"{kind} metric tip appears on hovering the big value");
            Rect tipRect = tip.GetBoundingClientRect();
            await Assert.That(tipRect.Left).IsGreaterThanOrEqualTo(bigRect.Right + 8f).Because($"{kind} hover tip sits to the right of the big value without covering it");
            await Assert.That(Math.Abs((tipRect.Top + (tipRect.Height / 2)) - (bigRect.Top + (bigRect.Height / 2)))).IsLessThan(3f).Because($"{kind} hover tip is vertically centered beside the big value");
            await Assert.That(tip.Children.Count).IsEqualTo(1).Because($"{kind} hover tip uses a surface wrapper around its text");
            Rect tipTextRect = tip.Children[0].GetBoundingClientRect();
            await Assert.That(tipTextRect.Width).IsGreaterThan(40f).Because($"{kind} hover tip text has real intrinsic width");
            await Assert.That(tipRect.Width).IsGreaterThanOrEqualTo(tipTextRect.Width + 18f).Because($"{kind} tooltip surface wraps the whole label instead of collapsing to its padding");
            await Assert.That(tipTextRect.Left).IsGreaterThanOrEqualTo(tipRect.Left + 8f);
            await Assert.That(tipTextRect.Right).IsLessThanOrEqualTo(tipRect.Right - 8f + 0.5f);
            SendPointer(host, RawPointerEventType.Move, 10, 10, PointerButtons.None, PointerButtons.None);
            host.RunFrames(3);

            Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
            await Assert.That(HasClassToken(statsCard, "is-" + kind.ToString().ToLowerInvariant())).IsTrue();
            Element statRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stat-rows"))).HasSingleItem();
            Element hwRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-caption")).Count).IsEqualTo(0).Because("the hardware caption was removed");
            await Assert.That(statRows.Children.Count(e => HasClassToken(e, "wt-stat-row"))).IsEqualTo(dynamicCount);
            await Assert.That(hwRows.Children.Count(e => HasClassToken(e, "wt-hw-row"))).IsEqualTo(hardwareCount);
            Rect metricsRect = statRows.GetBoundingClientRect();
            Rect factsRect = hwRows.GetBoundingClientRect();
            await Assert.That(factsRect.Left).IsGreaterThan(metricsRect.Right).Because("dynamic metrics and hardware facts use the GPU-style side-by-side areas");
            await Assert.That(Math.Abs(metricsRect.Top - factsRect.Top)).IsLessThan(1.5f).Because("metrics and facts start on the same top edge");
        }

        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-metric-value { position: relative; display: inline-flex; align-items: baseline; }");
        await Assert.That(css).Contains("left: calc(100% + 10px); top: 50%; transform: translateY(-50%);");
        await Assert.That(css).Contains(".wt-page-performance .wt-stat-rows { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px 28px; align-content: start; padding: 0; overflow: visible; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-val { color: var(--wt-fg2); font-size: 24px; font-weight: 400;");
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-val { font-size: 13px; font-weight: 400; color: var(--wt-fg2);");
    }

    [Test]
    public async Task PerformancePage_resource_list_subtitles_keep_only_key_values()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        SnapshotView snapshot = model.Snapshot.Peek();
        var gpu = new GpuAdapterMetrics
        {
            Index = 0,
            Name = "Test GPU",
            BusiestEngine = "3D",
            TemperatureCelsius = MetricValue<double>.Valid(69, MetricSource.D3dkmt),
            UtilizationPercent = MetricValue<double>.Valid(25, MetricSource.Pdh),
            DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
        };
        SystemMetrics system = snapshot.System with { Gpus = [gpu] };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(10);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Cpu)!.Subtitle).IsEqualTo("4.10 GHz");
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Memory)!.Subtitle).IsEqualTo("3.0 GB / 8.0 GB");
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Disk)!.Subtitle).IsEqualTo("NVMe · 响应 0.6 ms");
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Network)!.Subtitle).IsEqualTo("↓ 2.35 Mbps · ↑ 1.25 Mbps");
        PerformanceResource gpuResource = resources.Find(r => r.Kind == PerformanceResourceKind.Gpu)!;
        await Assert.That(gpuResource.Subtitle).IsEqualTo("GPU 0 · 69 °C");
        await Assert.That(gpuResource.Subtitle).DoesNotContain("3D");
        await Assert.That(gpuResource.Subtitle).DoesNotContain("专用");
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Battery)!.Subtitle).IsEqualTo("使用中（放电）");
        await Assert.That(resources.Find(r => r.Kind == PerformanceResourceKind.Cpu)!.Subtitle).DoesNotContain("逻辑处理器");
    }

    [Test]
    public async Task PerformancePage_memory_statistics_match_task_manager_layout_and_fit_minimum_size()
    {
        foreach ((float width, float height) in new[] { (1240f, 800f), (960f, 600f) })
        {
            AppRuntime runtime = CreateRuntime();
            await runtime.Sampler.SampleOnceAsync();
            var settings = ChineseSettings();
            settings.Startup.DefaultPage = AppPage.Performance;
            var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
            var host = new UiHost(page, width, height);
            page.RefreshNow();
            host.RunFrames(20);
            AppModel model = page.Model!;
            model.SelectResource(1);
            host.RunFrames(20);

            Element card = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
            await Assert.That(HasClassToken(card, "is-memory")).IsTrue();
            List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-stat-row"));
            await Assert.That(rows.Count).IsEqualTo(6).Because("Task Manager style memory metrics pair used/compressed and commit into six blocks");
            string labels = string.Join(",", rows.Select(row => row.Children.First(child => HasClassToken(child, "wt-sr-label")).TextContent));
            await Assert.That(labels).IsEqualTo("使用中(已压缩),可用,已提交,已缓存,分页缓冲池,非分页缓冲池");
            string memoryUsed = rows[0].Children.First(child => HasClassToken(child, "wt-sr-val")).TextContent;
            await Assert.That(memoryUsed).IsEqualTo("3.0 GB (512.0 MB)").Because("used and compressed share one Task Manager value");
            List<Element> factRows = host.FindAll(e => HasClassToken(e, "wt-hw-row"));
            string factLabels = string.Join(",", factRows.Select(row => row.Children.First(child => HasClassToken(child, "wt-hw-label")).TextContent));
            await Assert.That(factLabels).IsEqualTo("速度,已使用的插槽,外形规格,为硬件保留的内存");

            Rect firstRect = rows[0].GetBoundingClientRect();
            Rect secondRect = rows[1].GetBoundingClientRect();
            Rect thirdRect = rows[2].GetBoundingClientRect();
            Rect fourthRect = rows[3].GetBoundingClientRect();
            Rect fifthRect = rows[4].GetBoundingClientRect();
            Rect sixthRect = rows[5].GetBoundingClientRect();
            await Assert.That(Math.Abs(firstRect.Top - secondRect.Top)).IsLessThan(1.5f).Because($"memory metrics pair two columns at {width}x{height}");
            await Assert.That(secondRect.Left).IsGreaterThan(firstRect.Right);
            await Assert.That(thirdRect.Top).IsGreaterThan(firstRect.Bottom - 1f);
            await Assert.That(Math.Abs(thirdRect.Top - fourthRect.Top)).IsLessThan(1.5f);
            await Assert.That(fifthRect.Top).IsGreaterThan(thirdRect.Bottom - 1f);
            await Assert.That(Math.Abs(fifthRect.Top - sixthRect.Top)).IsLessThan(1.5f);
            await Assert.That(Math.Abs(thirdRect.Left - firstRect.Left)).IsLessThan(1.5f);
            await Assert.That(Math.Abs(fifthRect.Left - firstRect.Left)).IsLessThan(1.5f);

            foreach (Element row in rows)
            {
                Element value = row.Children.First(child => HasClassToken(child, "wt-sr-val"));
                Rect valueRect = value.GetBoundingClientRect();
                await Assert.That(valueRect.Width).IsGreaterThan(10f);
                await Assert.That(valueRect.Right).IsLessThanOrEqualTo(row.GetBoundingClientRect().Right + 1f).Because($"memory value '{value.TextContent}' stays inside its cell at {width}x{height}");
            }

            Element statRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stat-rows"))).HasSingleItem();
            Element hwRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
            Rect metricsRect = statRows.GetBoundingClientRect();
            Rect factsRect = hwRows.GetBoundingClientRect();
            Rect cardRect = card.GetBoundingClientRect();
            await Assert.That(factsRect.Left).IsGreaterThan(metricsRect.Right);
            await Assert.That(Math.Abs(metricsRect.Top - factsRect.Top)).IsLessThan(1.5f);
            foreach (Element row in factRows)
            {
                Element value = row.Children.First(child => HasClassToken(child, "wt-hw-val"));
                Rect valueRect = value.GetBoundingClientRect();
                await Assert.That(valueRect.Right).IsLessThanOrEqualTo(cardRect.Right + 1f).Because($"memory fact '{value.TextContent}' stays inside the stats block at {width}x{height}");
            }
        }

        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-label::after { content: \":\"; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-stats-card.is-memory .wt-stat-rows { grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr); }");
    }

    [Test]
    public async Task PerformancePage_logical_processor_grid_scales_uniformly_with_window_resize()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectCores(model, 8);
        host.RunFrames(10);
        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(grid, "cols-4")).IsTrue().Because("eight logical processors use a balanced four-column two-row grid");
        List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(cards.Count).IsEqualTo(8);
        Element body = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
        Element firstCard = cards[0];
        Element firstIndex = host.FindAll(e => HasClassToken(e, "wt-core-index-svg")).First();
        Element firstChart = firstCard.Children.First(c => HasClassToken(c, "wt-core-chart")).Children.First(c => HasClassToken(c, "wt-core-chart-svg"));
        Rect bodyRect = body.GetBoundingClientRect();
        Rect gridRect = grid.GetBoundingClientRect();
        Rect cardBefore = firstCard.GetBoundingClientRect();
        Rect chartBefore = firstChart.GetBoundingClientRect();
        Rect indexBefore = firstIndex.GetBoundingClientRect();
        await Assert.That(gridRect.Top).IsLessThanOrEqualTo(bodyRect.Top + 1.5f).Because("the logical CPU grid starts at the top of the chart body");
        await Assert.That(gridRect.Bottom).IsGreaterThanOrEqualTo(bodyRect.Bottom - 1.5f).Because("the logical CPU grid fills the available chart body height instead of leaving a blank band");
        await Assert.That(gridRect.Left).IsGreaterThanOrEqualTo(bodyRect.Left - 1f);
        await Assert.That(gridRect.Right).IsLessThanOrEqualTo(bodyRect.Right + 1f);
        foreach (Element card in cards)
        {
            Rect rect = card.GetBoundingClientRect();
            await Assert.That(Math.Abs(rect.Width - cardBefore.Width)).IsLessThanOrEqualTo(1.5f).Because($"all logical CPU cards share one size at 1240x800: {rect.Width}x{rect.Height}");
            await Assert.That(Math.Abs(rect.Height - cardBefore.Height)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(bodyRect.Top - 1f);
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(bodyRect.Bottom + 1f);
        }

        await Assert.That(Math.Abs(cards[3].GetBoundingClientRect().Top - cardBefore.Top)).IsLessThan(1.5f).Because("four cards share the first row");
        await Assert.That(cards[4].GetBoundingClientRect().Top).IsGreaterThan(cardBefore.Bottom - 1f).Because("cores 4-7 wrap to the second row");

        // Changing the viewport relayouts the same cards uniformly: charts and hollow digits stretch/shrink together.
        host.Resize(960, 600);
        host.RunFrames(20);
        List<Element> resizedCards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(ReferenceEquals(firstCard, resizedCards[0])).IsTrue().Because("window dragging relayouts existing core cards without rebuilding them");
        Rect cardSmall = resizedCards[0].GetBoundingClientRect();
        Rect chartSmall = firstChart.GetBoundingClientRect();
        Rect indexSmall = firstIndex.GetBoundingClientRect();
        await Assert.That(cardSmall.Width).IsLessThan(cardBefore.Width - 1f);
        await Assert.That(cardSmall.Height).IsLessThan(cardBefore.Height - 1f);
        await Assert.That(chartSmall.Width).IsLessThan(chartBefore.Width - 1f);
        await Assert.That(chartSmall.Height).IsLessThan(chartBefore.Height - 1f).Because($"chart height scales with card height: card {cardBefore.Height}->{cardSmall.Height}, chart {chartBefore.Height}->{chartSmall.Height}");
        await Assert.That(indexSmall.Width).IsLessThan(indexBefore.Width - 1f);
        await Assert.That(indexSmall.Height).IsLessThan(indexBefore.Height - 1f);
        foreach (Element card in resizedCards)
        {
            Rect rect = card.GetBoundingClientRect();
            Rect chartRect = card.Children.First(c => HasClassToken(c, "wt-core-chart")).Children.First(c => HasClassToken(c, "wt-core-chart-svg")).GetBoundingClientRect();
            await Assert.That(Math.Abs(rect.Width - cardSmall.Width)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(Math.Abs(rect.Height - cardSmall.Height)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(chartRect.Width).IsGreaterThan(10f);
            await Assert.That(chartRect.Height).IsGreaterThan(10f);
            await Assert.That(chartRect.Right).IsLessThanOrEqualTo(rect.Right + 1f);
            await Assert.That(chartRect.Bottom).IsLessThanOrEqualTo(rect.Bottom + 1f);
        }

        // A 32-thread CPU switches to eight columns x four rows and still fills the body at the minimum window.
        InjectCores(model, 32);
        host.RunFrames(20);
        grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-grid"))).HasSingleItem();
        await Assert.That(HasClassToken(grid, "cols-8")).IsTrue();
        List<Element> denseCards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(denseCards.Count).IsEqualTo(32);
        host.Resize(960, 600);
        host.RunFrames(20);
        body = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
        bodyRect = body.GetBoundingClientRect();
        grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-grid"))).HasSingleItem();
        gridRect = grid.GetBoundingClientRect();
        await Assert.That(gridRect.Bottom).IsGreaterThanOrEqualTo(bodyRect.Bottom - 1.5f).Because("32 logical CPU cards still fill the chart body height at 960x600");
        Rect denseFirst = denseCards[0].GetBoundingClientRect();
        await Assert.That(denseFirst.Height).IsGreaterThan(12f);
        foreach (Element card in denseCards)
        {
            Rect rect = card.GetBoundingClientRect();
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(bodyRect.Top - 1f);
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(bodyRect.Bottom + 1f);
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(bodyRect.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(bodyRect.Right + 1f);
            await Assert.That(Math.Abs(rect.Width - denseFirst.Width)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(Math.Abs(rect.Height - denseFirst.Height)).IsLessThanOrEqualTo(1.5f);
        }

        await Assert.That(Math.Abs(denseCards[7].GetBoundingClientRect().Top - denseFirst.Top)).IsLessThan(1.5f);
        await Assert.That(denseCards[8].GetBoundingClientRect().Top).IsGreaterThan(denseFirst.Bottom - 1f);

        string css = ShellStyles.Css;
        await Assert.That(css).Contains("grid-auto-rows: minmax(0, 1fr); gap: 8px; align-content: stretch;");
        await Assert.That(css).Contains(".wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-4 { grid-template-columns: repeat(4, minmax(0, 1fr)); }");
        await Assert.That(css).Contains(".wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-8 { grid-template-columns: repeat(8, minmax(0, 1fr)); }");
    }

    private static void InjectCores(AppModel model, int count)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        CpuCoreSample[] cores = Enumerable.Range(0, count)
            .Select(i => new CpuCoreSample(i, i % 5 == 0 ? 95 : 8 + (i % 4) * 5, 4000 - (i % 8) * 25))
            .ToArray();
        CpuSystemMetrics cpu = snapshot.System.Cpu with
        {
            LogicalProcessorCount = count,
            PhysicalCoreCount = Math.Max(1, count / 2),
            Cores = cores,
            NumaNodes = [new CpuNumaNodeSample(0, 25)],
        };
        SystemMetrics system = snapshot.System with { Cpu = cpu };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
    }

    [Test]
    public async Task PerformancePage_32_logical_processors_fit_without_scrollbars_at_min_and_default_sizes()
    {
        foreach ((float width, float height) in new[] { (1240f, 800f), (1100f, 600f), (1024f, 768f), (960f, 600f) })
        {
            AppRuntime runtime = CreateRuntime();
            await runtime.Sampler.SampleOnceAsync();
            var settings = ChineseSettings();
            settings.Startup.DefaultPage = AppPage.Performance;
            var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
            var host = new UiHost(page, width, height);
            page.RefreshNow();
            host.RunFrames();
            AppModel model = page.Model!;
            SnapshotView snapshot = model.Snapshot.Peek();
            CpuCoreSample[] cores = Enumerable.Range(0, 32)
                .Select(i => new CpuCoreSample(i, i % 5 == 0 ? 95 : 8, 4000 - (i % 8) * 25))
                .ToArray();
            CpuSystemMetrics cpu = snapshot.System.Cpu with
            {
                LogicalProcessorCount = 32,
                PhysicalCoreCount = 16,
                Cores = cores,
                NumaNodes = [new CpuNumaNodeSample(0, 25)],
            };
            SystemMetrics system = snapshot.System with { Cpu = cpu };
            model.Snapshot.Value = snapshot with { System = system };
            model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
            host.RunFrames(10);
            model.SetCpuChartMode(CpuChartMode.Logical);
            host.RunFrames(20);

            List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-core"));
            await Assert.That(cards.Count).IsEqualTo(32);
            Element body = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
            Rect bodyRect = body.GetBoundingClientRect();
            foreach (Element card in cards)
            {
                Rect rect = card.GetBoundingClientRect();
                await Assert.That(rect.Top).IsGreaterThanOrEqualTo(bodyRect.Top - 1f).Because($"core cards stay inside chart body at {width}x{height}");
                await Assert.That(rect.Bottom).IsLessThanOrEqualTo(bodyRect.Bottom + 1f).Because($"core cards do not overflow the chart body at {width}x{height}");
                await Assert.That(rect.Left).IsGreaterThanOrEqualTo(bodyRect.Left - 1f);
                await Assert.That(rect.Right).IsLessThanOrEqualTo(bodyRect.Right + 1f);
                await Assert.That(rect.Height).IsGreaterThan(12f).Because($"core cards remain usable at {width}x{height}");
            }

            Element main = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main"))).HasSingleItem();
            Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
            Rect mainRect = main.GetBoundingClientRect();
            await Assert.That(statsCard.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(mainRect.Bottom + 1f).Because($"docked stats fit inside the main panel at {width}x{height}");
        }

        string css = ShellStyles.Css;
        await Assert.That(css).Contains("padding: 12px 16px 14px; overflow: hidden; background: var(--wt-bg); border-radius: 8px;");
        await Assert.That(css).Contains(".wt-page-performance .wt-chart-body { flex: 1 1 0; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 8px; padding: 0 2px; overflow: hidden; }");
        await Assert.That(css).Contains("background: transparent; border-radius: 0; border: none; overflow: hidden;");
        await Assert.That(css).Contains(".wt-page-performance .wt-cores-block.expanded { flex: 1 1 0; min-height: 0; display: flex; flex-direction: column; overflow: hidden; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-res-list {");
        await Assert.That(css).Contains(".wt-page-performance .wt-gpu-overview { position: relative; flex: 1; min-height: 0; min-width: 0; display: flex; flex-direction: column; gap: 8px; padding: 0 2px; overflow: hidden; }");
    }

    [Test]
    public async Task PerformancePage_many_logical_processors_use_virtualized_scroll_grid()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectCores(model, 1000);
        host.RunFrames(20);
        model.SetCpuChartMode(CpuChartMode.Logical);
        host.RunFrames(20);

        Element scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-scroll"))).HasSingleItem();
        Element virtualHead = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-virtual-head"))).HasSingleItem();
        await Assert.That(virtualHead.TextContent).Contains("1000 个").WithComparison(StringComparison.Ordinal);
        await Assert.That(virtualHead.TextContent).Contains("滚动查看全部").WithComparison(StringComparison.Ordinal);
        Element grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-grid") && HasClassToken(e, "is-virtual"))).HasSingleItem();
        await Assert.That(HasClassToken(grid, "cols-8")).IsTrue();
        Element canvas = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-virtual-canvas"))).HasSingleItem();
        const int columns = 8;
        const double rowPitch = 96d + 8d;
        int totalRows = (1000 + columns - 1) / columns;
        await Assert.That((double)canvas.GetBoundingClientRect().Height).IsCloseTo((totalRows * rowPitch) - 8d, 2d).Because("the virtual canvas preserves the full scroll extent for all logical processors");
        List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(cards.Count).IsGreaterThan(0);
        await Assert.That(cards.Count).IsLessThan(128).Because("only the visible rows plus overscan are mounted for hundreds of cores");
        await Assert.That((double)cards[0].GetBoundingClientRect().Height).IsCloseTo(96d, 1.5d);
        await Assert.That(cards.Any(card => (card.GetAttribute("aria-label") ?? string.Empty).StartsWith("CPU 0,", StringComparison.Ordinal))).IsTrue();

        int CoreIndex(Element card)
        {
            string label = card.GetAttribute("aria-label") ?? string.Empty;
            int comma = label.IndexOf(',');
            return int.Parse(label[4..comma], CultureInfo.InvariantCulture);
        }

        scroll.ScrollController.JumpTo(0, rowPitch * 100);
        host.RunFrames(20);
        scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-scroll"))).HasSingleItem();
        cards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(cards.Count).IsLessThan(128);
        int[] indexes = cards.Select(CoreIndex).ToArray();
        await Assert.That(indexes.Min()).IsBetween(700, 850).Because("scrolling mounts the rows around the requested offset");
        await Assert.That(indexes.Max()).IsGreaterThan(800);
        await Assert.That(indexes.Contains(0)).IsFalse().Because("far-away core cards are unmounted while scrolling");

        scroll.ScrollController.JumpTo(0, 100000);
        host.RunFrames(20);
        scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-scroll"))).HasSingleItem();
        cards = host.FindAll(e => HasClassToken(e, "wt-core"));
        indexes = cards.Select(CoreIndex).ToArray();
        await Assert.That(indexes.Contains(999)).IsTrue().Because("scrolling to the end reaches the final logical processor");
        await Assert.That(cards.Count).IsLessThan(128);

        host.Resize(960, 600);
        host.RunFrames(20);
        Element chartBody = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
        Rect bodyRect = chartBody.GetBoundingClientRect();
        grid = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-cores-grid") && HasClassToken(e, "is-virtual"))).HasSingleItem();
        await Assert.That(grid.GetBoundingClientRect().Left).IsGreaterThanOrEqualTo(bodyRect.Left - 1f);
        await Assert.That(grid.GetBoundingClientRect().Right).IsLessThanOrEqualTo(bodyRect.Right + 1f);
        cards = host.FindAll(e => HasClassToken(e, "wt-core"));
        await Assert.That(cards.Count).IsLessThan(128);
        await Assert.That(cards.Count).IsGreaterThan(8);
        Rect firstCard = cards[0].GetBoundingClientRect();
        foreach (Element card in cards)
        {
            Rect rect = card.GetBoundingClientRect();
            await Assert.That((double)rect.Height).IsCloseTo(96d, 1.5d);
            await Assert.That(rect.Width).IsCloseTo(firstCard.Width, 1.5f);
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(bodyRect.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(bodyRect.Right + 1f);
        }

        await Assert.That(ShellStyles.Css).Contains(".wt-page-performance .wt-cores-scroll { flex: 1 1 0; min-height: 0; overflow-y: auto; overflow-x: hidden; }");
        await Assert.That(ShellStyles.Css).Contains(".wt-page-performance .wt-cores-block.expanded .wt-cores-grid.is-virtual {");
    }

    [Test]
    public async Task PerformancePage_all_resources_fit_without_scrollbars_at_minimum_size()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 960, 600);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        SnapshotView snapshot = model.Snapshot.Peek();
        var gpu = new GpuAdapterMetrics
        {
            Index = 0,
            Name = "Test GPU",
            BusiestEngine = "3D",
            TemperatureCelsius = MetricValue<double>.Valid(69, MetricSource.D3dkmt),
            UtilizationPercent = MetricValue<double>.Valid(25, MetricSource.Pdh),
            DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
            DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
            SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
            SharedMemoryUsedBytes = MetricValue<double>.Valid(512L * 1024 * 1024, MetricSource.Pdh),
            Engines = [new GpuEngineSample("3D", 25), new GpuEngineSample("Copy", 2)],
        };
        SystemMetrics system = snapshot.System with { Gpus = [gpu] };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(10);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        foreach (PerformanceResourceKind kind in new[] { PerformanceResourceKind.Cpu, PerformanceResourceKind.Memory, PerformanceResourceKind.Disk, PerformanceResourceKind.Network, PerformanceResourceKind.Gpu, PerformanceResourceKind.Battery })
        {
            int index = resources.FindIndex(resource => resource.Kind == kind);
            await Assert.That(index).IsGreaterThanOrEqualTo(0);
            model.SelectResource(index);
            if (kind == PerformanceResourceKind.Cpu)
            {
                model.SetCpuChartMode(CpuChartMode.Overall);
            }

            host.RunFrames(20);
            Element main = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main"))).HasSingleItem();
            Rect mainRect = main.GetBoundingClientRect();
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head")).First().GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(mainRect.Bottom + 1f).Because($"{kind} header fits at 960x600");
            if (kind == PerformanceResourceKind.Gpu)
            {
                Element gpuStats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-gpu"))).HasSingleItem();
                await Assert.That(gpuStats.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(mainRect.Bottom + 1f).Because("GPU stats fit at 960x600");
                Element gpuOverview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-gpu-overview"))).HasSingleItem();
                foreach (Element child in gpuOverview.Children)
                {
                    await Assert.That(child.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(gpuOverview.GetBoundingClientRect().Bottom + 1f);
                }
            }
            else
            {
                Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
                await Assert.That(statsCard.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(mainRect.Bottom + 1f).Because($"{kind} stats fit at 960x600");
                Element body = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-body"))).HasSingleItem();
                Rect bodyRect = body.GetBoundingClientRect();
                foreach (Element child in body.Children)
                {
                    Rect rect = child.GetBoundingClientRect();
                    await Assert.That(rect.Bottom).IsLessThanOrEqualTo(bodyRect.Bottom + 1f).Because($"{kind} chart content fits at 960x600");
                    await Assert.That(rect.Top).IsGreaterThanOrEqualTo(bodyRect.Top - 1f);
                }
            }
        }
    }

    [Test]
    public async Task PerformancePage_summary_statistics_share_unified_layout_across_resources()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1024, 768);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        foreach (PerformanceResourceKind kind in new[] { PerformanceResourceKind.Memory, PerformanceResourceKind.Disk, PerformanceResourceKind.Network, PerformanceResourceKind.Battery })
        {
            int index = resources.FindIndex(resource => resource.Kind == kind);
            await Assert.That(index).IsGreaterThanOrEqualTo(0);
            model.SelectResource(index);
            host.RunFrames(20);

            Element statRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stat-rows"))).HasSingleItem();
            Element hwRows = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
            Element statsCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card"))).HasSingleItem();
            Element overview = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-overview"))).HasSingleItem();
            Rect leftRect = statRows.GetBoundingClientRect();
            Rect rightRect = hwRows.GetBoundingClientRect();
            Rect cardRect = statsCard.GetBoundingClientRect();
            Rect overviewRect = overview.GetBoundingClientRect();
            await Assert.That(rightRect.Left).IsGreaterThan(leftRect.Right).Because($"{kind} statistics split into dynamic metrics and hardware columns");
            await Assert.That(Math.Abs(leftRect.Top - rightRect.Top)).IsLessThan(1.5f).Because($"{kind} dynamic metrics and hardware facts share the top edge");
            await Assert.That(cardRect.Width).IsGreaterThanOrEqualTo(overviewRect.Width - 2f).Because($"{kind} statistics span the full overview width");
            await Assert.That(cardRect.Bottom).IsLessThanOrEqualTo(overviewRect.Bottom + 1f).Because($"{kind} statistics stay inside the overview");

            foreach (Element row in host.FindAll(e => HasClassToken(e, "wt-stat-row")))
            {
                Element value = row.Children.First(e => HasClassToken(e, "wt-sr-val"));
                Rect rowRect = row.GetBoundingClientRect();
                Rect valueRect = value.GetBoundingClientRect();
                await Assert.That(valueRect.Width).IsGreaterThan(10f);
                await Assert.That(valueRect.Right).IsLessThanOrEqualTo(rowRect.Right + 1f).Because($"{kind} value '{value.TextContent}' stays inside its grid cell");
            }
            foreach (Element row in host.FindAll(e => HasClassToken(e, "wt-hw-row")))
            {
                Element value = row.Children.First(e => HasClassToken(e, "wt-hw-val"));
                Rect valueRect = value.GetBoundingClientRect();
                await Assert.That(value.TextContent.Length).IsGreaterThan(0);
                await Assert.That(valueRect.Right).IsLessThanOrEqualTo(cardRect.Right + 1f).Because($"{kind} hardware fact '{value.TextContent}' stays inside the statistics block");
            }
        }
    }

    private static void InjectPeripheralMetrics(AppModel model)
    {
        var disk = new DiskDeviceMetrics
        {
            Name = "磁盘 0 (C: D:)",
            Model = "Samsung SSD 990 PRO 2TB",
            ActivityPercent = MetricValue<double>.Valid(22.9, MetricSource.Win32),
            ReadBytesPerSecond = MetricValue<double>.Valid(50_600_000, MetricSource.Win32),
            WriteBytesPerSecond = MetricValue<double>.Valid(47_800_000, MetricSource.Win32),
            AverageResponseMs = MetricValue<double>.Valid(0.6, MetricSource.Win32),
            CapacityBytes = 2L * 1024 * 1024 * 1024 * 1024,
            FreeBytes = 1_100_000_000_000,
            MediaType = "NVMe",
            IsSystemDisk = true,
            HasPageFile = true,
        };
        var adapter = new NetworkAdapterMetrics
        {
            Name = "以太网",
            Description = "Realtek USB 2.5GbE Family Controller",
            AdapterType = "Ethernet 802.3",
            SendMbps = MetricValue<double>.Valid(1.25, MetricSource.Win32),
            ReceiveMbps = MetricValue<double>.Valid(2.35, MetricSource.Win32),
            LinkSpeedBitsPerSecond = 1_000_000_000,
            Mtu = 1500,
            Ipv4 = "192.168.1.20",
            Ipv6 = "fe80::1b21:5a7c:3e",
        };
        var battery = new BatteryMetrics
        {
            IsPresent = true,
            OnAcPower = false,
            IsCharging = false,
            ChargePercent = MetricValue<double>.Valid(72.4, MetricSource.Win32),
            VoltageVolts = MetricValue<double>.Valid(15.42, MetricSource.Win32),
            DischargePowerWatts = MetricValue<double>.Valid(10.3, MetricSource.Win32),
            DesignCapacityMwh = MetricValue<double>.Valid(80_000, MetricSource.Win32),
            FullChargeCapacityMwh = MetricValue<double>.Valid(74_500, MetricSource.Win32),
            CurrentCapacityMwh = MetricValue<double>.Valid(56_600, MetricSource.Win32),
            HealthPercent = MetricValue<double>.Valid(93.1, MetricSource.Win32),
            CycleCount = MetricValue<int>.Valid(142, MetricSource.Win32),
            EstimatedRemainingMinutes = MetricValue<int>.Valid(345, MetricSource.Win32),
        };
        SnapshotView snapshot = model.Snapshot.Peek();
        SystemMetrics system = snapshot.System with { Disks = [disk], NetworkAdapters = [adapter], Battery = battery };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
    }

    private static SourceSnapshotState SourceState(string name, SourceFreshness status, long ageMs = 0) =>
        new(name, status, 1, 1_000, 1_000, 1_700_000_000_000, ageMs, 1_000, 2_500, 10_000, null);

    [Test]
    public async Task PerformancePage_network_facts_show_ssid_signal_dns_and_unknown_dash()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);

        SnapshotView snapshot = model.Snapshot.Peek();
        NetworkAdapterMetrics wifi = snapshot.System.NetworkAdapters[0] with
        {
            Name = "WLAN",
            Description = "Intel Wi-Fi 6E AX211",
            AdapterType = "802.11ac",
            Ssid = "Home Network",
            SignalQualityPercent = 73,
            DnsName = "corp.example",
            IsWireless = true,
            HasWirelessStatus = true,
        };
        SystemMetrics withWifi = snapshot.System with { NetworkAdapters = [wifi] };
        model.Snapshot.Value = snapshot with { System = withWifi };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int networkIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Network);
        await Assert.That(networkIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(networkIndex);
        host.RunFrames(20);

        Element facts = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
        string factsText = string.Join(" | ", facts.Children.Select(child => child.TextContent));
        await Assert.That(factsText).Contains("SSID");
        await Assert.That(factsText).Contains("Home Network");
        await Assert.That(factsText).Contains("信号强度");
        await Assert.That(factsText).Contains("73%");
        await Assert.That(factsText).Contains("DNS 名称");
        await Assert.That(factsText).Contains("corp.example");

        // Connected Wi-Fi with missing metadata still shows its Wi-Fi rows as — (never 0% or a fabricated name).
        SnapshotView current = model.Snapshot.Peek();
        NetworkAdapterMetrics wifiMissing = wifi with { Ssid = null, SignalQualityPercent = null, DnsName = null };
        model.Snapshot.Value = current with { System = current.System with { NetworkAdapters = [wifiMissing] } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        Element unknownFacts = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
        bool sawSsid = false;
        bool sawSignal = false;
        bool sawDns = false;
        foreach (Element row in unknownFacts.Children.Where(child => HasClassToken(child, "wt-hw-row")))
        {
            string text = row.TextContent;
            if (text.Contains("SSID", StringComparison.Ordinal))
            {
                sawSsid = true;
                await Assert.That(text).Contains("—");
            }

            if (text.Contains("信号强度", StringComparison.Ordinal))
            {
                sawSignal = true;
                await Assert.That(text).Contains("—");
            }

            if (text.Contains("DNS 名称", StringComparison.Ordinal))
            {
                sawDns = true;
                await Assert.That(text).Contains("—");
            }

            await Assert.That(text).DoesNotContain("0%");
        }

        await Assert.That(sawSsid && sawSignal && sawDns).IsTrue();

        // Ethernet hides SSID and signal strength rows entirely; DNS stays with the same missing-value rule.
        current = model.Snapshot.Peek();
        NetworkAdapterMetrics ethernet = wifi with
        {
            Name = "以太网",
            AdapterType = "Ethernet 802.3",
            Ssid = null,
            SignalQualityPercent = null,
            DnsName = null,
            IsWireless = false,
            HasWirelessStatus = false,
        };
        model.Snapshot.Value = current with { System = current.System with { NetworkAdapters = [ethernet] } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        Element ethernetFacts = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows"))).HasSingleItem();
        string ethernetFactsText = string.Join(" | ", ethernetFacts.Children.Select(child => child.TextContent));
        await Assert.That(ethernetFactsText).DoesNotContain("SSID");
        await Assert.That(ethernetFactsText).DoesNotContain("信号强度");
        await Assert.That(ethernetFactsText).Contains("DNS 名称");
        await Assert.That(ethernetFactsText).Contains("—");
    }

    [Test]
    public async Task PerformancePage_network_shows_human_byte_rates_below_existing_rates_and_single_line_ipv6()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        SnapshotView snapshot = model.Snapshot.Peek();
        const string ipv6 = "2408:8207:5432:a842:9ed3:4a40:4d8c:71ae";
        NetworkAdapterMetrics adapter = snapshot.System.NetworkAdapters[0] with
        {
            SendMbps = MetricValue<double>.Valid(0.008, MetricSource.Win32),
            ReceiveMbps = MetricValue<double>.Valid(80, MetricSource.Win32),
            SendBytesPerSecond = 1_000,
            ReceiveBytesPerSecond = 10_000_000,
            Ipv6 = ipv6,
        };
        SystemMetrics system = snapshot.System with { NetworkAdapters = [adapter] };
        model.Snapshot.Value = snapshot with { System = system };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int networkIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Network);
        await Assert.That(networkIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(networkIndex);
        host.RunFrames(20);

        List<Element> statRows = host.FindAll(e => HasClassToken(e, "wt-stat-row")).ToList();
        await Assert.That(statRows.Count).IsEqualTo(2);
        Element sendVal = statRows[0].Children.First(child => HasClassToken(child, "wt-sr-val"));
        Element sendAlt = statRows[0].Children.First(child => HasClassToken(child, "wt-sr-alt"));
        Element receiveVal = statRows[1].Children.First(child => HasClassToken(child, "wt-sr-val"));
        Element receiveAlt = statRows[1].Children.First(child => HasClassToken(child, "wt-sr-alt"));
        await Assert.That(sendVal.TextContent).IsEqualTo("8.0 Kbps").Because("existing Kbps/Mbps rate stays the primary value");
        await Assert.That(sendAlt.TextContent).IsEqualTo("1.0 KB/s");
        await Assert.That(receiveVal.TextContent).IsEqualTo("80.00 Mbps").Because("existing Kbps/Mbps rate stays the primary value");
        await Assert.That(receiveAlt.TextContent).IsEqualTo("10.0 MB/s");
        await Assert.That(sendAlt.GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(sendVal.GetBoundingClientRect().Bottom - 1f).Because("human byte rate sits below the primary send rate");
        await Assert.That(receiveAlt.GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(receiveVal.GetBoundingClientRect().Bottom - 1f).Because("human byte rate sits below the primary receive rate");

        Element ipv6Row = host.FindAll(e => HasClassToken(e, "wt-hw-row") && HasClassToken(e, "is-ipv6")).Single();
        Element ipv6Val = ipv6Row.Children.First(child => HasClassToken(child, "wt-hw-val"));
        await Assert.That(ipv6Val.TextContent).IsEqualTo(ipv6);
        await Assert.That(ipv6Row.GetAttribute("title")).IsEqualTo(ipv6);
        await Assert.That(ipv6Row.GetBoundingClientRect().Height).IsLessThan(24f).Because("IPv6 uses a single line instead of wrapping");
        string css = ShellStyles.Css;
        await Assert.That(css).Contains(".wt-page-performance .wt-hw-row.is-ipv6 .wt-hw-val { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 11px; letter-spacing: -0.02em; }");
        await Assert.That(css).Contains(".wt-page-performance .wt-sr-alt { color: var(--wt-muted-fg); font-size: 12px; font-weight: 400; line-height: 1.2; white-space: nowrap; font-variant-numeric: tabular-nums; margin-top: 1px; }");

        host.Resize(960, 600);
        host.RunFrames(20);
        ipv6Row = host.FindAll(e => HasClassToken(e, "wt-hw-row") && HasClassToken(e, "is-ipv6")).Single();
        await Assert.That(ipv6Row.GetBoundingClientRect().Height).IsLessThan(24f).Because("IPv6 stays on one line at the minimum window size");
        Element statsCard = host.FindAll(e => HasClassToken(e, "wt-stats-card")).Single();
        Element overview = host.FindAll(e => HasClassToken(e, "wt-perf-overview")).Single();
        await Assert.That(statsCard.GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(overview.GetBoundingClientRect().Bottom + 1f).Because("network statistics with byte-rate sublines fit at 960x600");

        model.SetPerformanceDetail(true);
        host.Resize(1240, 800);
        host.RunFrames(20);
        string detailText = host.Root.RootElement.TextContent;
        await Assert.That(detailText).Contains("发送速度").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailText).Contains("1.0 KB/s").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailText).Contains("接收速度").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailText).Contains("10.0 MB/s").WithComparison(StringComparison.Ordinal);
        Element detailIpv6 = host.FindAll(e => HasClassToken(e, "wt-kv-value") && HasClassToken(e, "is-ipv6")).Single();
        await Assert.That(detailIpv6.TextContent).IsEqualTo(ipv6);
        Element detailIpv6Row = detailIpv6.Parent!;
        await Assert.That(detailIpv6Row.GetAttribute("title")).IsEqualTo(ipv6);
    }

    [Test]
    public async Task PerformancePage_hides_gpu_wireless_and_battery_cards_when_monitoring_status_is_unavailable()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        SnapshotView snapshot = model.Snapshot.Peek();
        GpuAdapterMetrics hiddenGpu = new()
        {
            Index = 0,
            Name = "Unavailable GPU",
            DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
            UtilizationPercent = MetricValue<double>.Unavailable(MetricSource.Pdh),
            DedicatedMemoryUsedBytes = MetricValue<double>.Unavailable(MetricSource.Pdh),
            SharedMemoryUsedBytes = MetricValue<double>.Unavailable(MetricSource.Pdh),
            TemperatureCelsius = MetricValue<double>.Unavailable(MetricSource.D3dkmt),
        };
        NetworkAdapterMetrics hiddenWifi = new()
        {
            Name = "WLAN",
            Description = "Wi-Fi",
            AdapterType = "Wi-Fi (802.11)",
            IsWireless = true,
            HasWirelessStatus = false,
            SendMbps = MetricValue<double>.Valid(1, MetricSource.Win32),
            ReceiveMbps = MetricValue<double>.Valid(2, MetricSource.Win32),
            LinkSpeedBitsPerSecond = 1_000_000_000,
        };
        BatteryMetrics hiddenBattery = new()
        {
            IsPresent = true,
            ChargePercent = MetricValue<double>.Unavailable(MetricSource.Win32),
        };
        SystemMetrics unavailable = snapshot.System with
        {
            NetworkAdapters = [hiddenWifi],
            Gpus = [hiddenGpu],
            Battery = hiddenBattery,
            Bluetooth = BluetoothMetrics.Unavailable,
        };
        model.Snapshot.Value = snapshot with { System = unavailable };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources.Any(resource => resource.Kind is PerformanceResourceKind.Network or PerformanceResourceKind.Gpu or PerformanceResourceKind.Battery or PerformanceResourceKind.Bluetooth)).IsFalse();
        await Assert.That(resources.Count).IsEqualTo(2).Because("only CPU and memory remain; unavailable devices and the empty network placeholder are hidden");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-res-item")).Count).IsEqualTo(2);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-title")).Single().TextContent).IsEqualTo("CPU");

        // Real zero readings are accessible status: GPU 0%, Wi-Fi signal 0%, battery 0%.
        GpuAdapterMetrics visibleGpu = hiddenGpu with { UtilizationPercent = MetricValue<double>.Valid(0, MetricSource.Pdh) };
        NetworkAdapterMetrics visibleWifi = hiddenWifi with { HasWirelessStatus = true, AdapterType = "802.11ac", Ssid = "Home", SignalQualityPercent = 0 };
        BatteryMetrics visibleBattery = hiddenBattery with { ChargePercent = MetricValue<double>.Valid(0, MetricSource.Win32) };
        SnapshotView current = model.Snapshot.Peek();
        model.Snapshot.Value = current with
        {
            System = current.System with
            {
                NetworkAdapters = [visibleWifi],
                Gpus = [visibleGpu],
                Battery = visibleBattery,
            },
        };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources.Any(resource => resource.Kind == PerformanceResourceKind.Gpu)).IsTrue();
        await Assert.That(resources.Any(resource => resource.Kind == PerformanceResourceKind.Network)).IsTrue();
        await Assert.That(resources.Any(resource => resource.Kind == PerformanceResourceKind.Battery)).IsTrue();

        int networkIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Network);
        model.SelectResource(networkIndex);
        host.RunFrames(20);
        string factsText = host.FindAll(e => HasClassToken(e, "wt-hw-rows")).Single().TextContent;
        await Assert.That(factsText).Contains("SSID");
        await Assert.That(factsText).Contains("Home");
        await Assert.That(factsText).Contains("信号强度");
        await Assert.That(factsText).Contains("0%").Because("Wi-Fi signal 0% is a real reading");

        // Losing the wireless status hides the WLAN card without a placeholder and falls back to CPU.
        visibleWifi = visibleWifi with { HasWirelessStatus = false };
        current = model.Snapshot.Peek();
        model.Snapshot.Value = current with { System = current.System with { NetworkAdapters = [visibleWifi] } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources.Any(resource => resource.Kind == PerformanceResourceKind.Network)).IsFalse();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-title")).Single().TextContent).IsEqualTo("CPU");

        // GPU and battery vanish again when their monitoring status is unavailable.
        current = model.Snapshot.Peek();
        model.Snapshot.Value = current with
        {
            System = current.System with
            {
                Gpus = [hiddenGpu],
                Battery = hiddenBattery,
            },
        };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        await Assert.That(resources.Any(resource => resource.Kind is PerformanceResourceKind.Gpu or PerformanceResourceKind.Battery)).IsFalse();
    }

    [Test]
    public async Task PerformanceHistory_appends_gaps_for_stale_sources_and_never_interpolates()
    {
        var history = new PerformanceHistory();
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(20, MetricSource.NtSnapshot), KernelPercent = MetricValue<double>.Valid(5, MetricSource.NtSnapshot) },
            Memory = new MemorySystemMetrics { TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32), AvailableBytes = MetricValue<long>.Valid(400, MetricSource.Win32) },
            Disks = [new DiskDeviceMetrics { Name = "disk", ActivityPercent = MetricValue<double>.Valid(10, MetricSource.Pdh), ReadBytesPerSecond = MetricValue<double>.Valid(100, MetricSource.Pdh), WriteBytesPerSecond = MetricValue<double>.Valid(50, MetricSource.Pdh) }],
            Gpus = [new GpuAdapterMetrics { Index = 0, Name = "GPU", UtilizationPercent = MetricValue<double>.Valid(30, MetricSource.Pdh) }],
            NetworkAdapters = [new NetworkAdapterMetrics { Name = "以太网", SendMbps = MetricValue<double>.Valid(1, MetricSource.Win32), ReceiveMbps = MetricValue<double>.Valid(2, MetricSource.Win32) }],
            Battery = new BatteryMetrics { IsPresent = true, ChargePercent = MetricValue<double>.Valid(80, MetricSource.Win32) },
        };
        SourceSnapshotState[] stale =
        [
            SourceState(SourceNames.NtSnapshot, SourceFreshness.Fresh),
            SourceState(SourceNames.Disk, SourceFreshness.Fresh),
            SourceState(SourceNames.Gpu, SourceFreshness.Stale, 800),
            SourceState(SourceNames.Network, SourceFreshness.Stale, 800),
            SourceState(SourceNames.Battery, SourceFreshness.Fresh),
        ];
        history.Append(system, null, stale);
        await Assert.That(history.Cpu[^1]).IsEqualTo(20d);
        await Assert.That(history.Disk(0)[^1]).IsEqualTo(10d);
        await Assert.That(history.Gpu(0)[^1]).IsNull();
        await Assert.That(history.NetworkSend("以太网")[^1]).IsNull();
        await Assert.That(history.BatteryCharge[^1]).IsEqualTo(80d);

        SourceSnapshotState[] fresh =
        [
            SourceState(SourceNames.NtSnapshot, SourceFreshness.Fresh),
            SourceState(SourceNames.Disk, SourceFreshness.Fresh),
            SourceState(SourceNames.Gpu, SourceFreshness.Fresh),
            SourceState(SourceNames.Network, SourceFreshness.Fresh),
            SourceState(SourceNames.Battery, SourceFreshness.Fresh),
        ];
        history.Append(system, null, fresh);
        IReadOnlyList<double?> gpu = history.Gpu(0);
        await Assert.That(gpu[^2]).IsNull();
        await Assert.That(gpu[^1]).IsEqualTo(30d);
        IReadOnlyList<double?> receive = history.NetworkReceive("以太网");
        await Assert.That(receive[^2]).IsNull();
        await Assert.That(receive[^1]).IsEqualTo(2d);

        // Unavailable sources also append gaps instead of reusing the old value.
        SourceSnapshotState[] unavailable = [.. fresh];
        unavailable[2] = SourceState(SourceNames.Gpu, SourceFreshness.Unavailable);
        history.Append(system with { Gpus = [] }, null, unavailable);
        await Assert.That(history.Gpu(0)[^1]).IsNull();
    }

    [Test]
    public async Task Process_detail_copy_text_lists_pid_once_and_keeps_parent_pid()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        ProcessRowView row = model.Snapshot.Peek().Rows.First(r => r.Pid != 0);
        string text = ProcessPage.BuildDetailText(model, row.ToRow(), model.Snapshot.Peek());
        string[] lines = text.Split('\n');
        int pidLines = lines.Count(line => line.StartsWith("PID: ", StringComparison.Ordinal));
        await Assert.That(pidLines).IsEqualTo(1).Because("copied detail must not repeat the process PID twice");
        await Assert.That(lines.Any(line => line.StartsWith("父进程 PID: ", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task ApplyColumnWidths_preserves_widths_of_hidden_columns()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        model.SetColumnWidth(ProcessColumnKey.Cpu, 120);
        model.ToggleColumn(ProcessColumnKey.Cpu);
        await Assert.That(model.Ui.Peek().HiddenColumns).Contains(ProcessColumnKey.Cpu);

        model.ApplyColumnWidths(new Dictionary<ProcessColumnKey, double> { [ProcessColumnKey.Pid] = 150 });
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsEqualTo(120d);
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Pid]).IsEqualTo(150d);

        model.ToggleColumn(ProcessColumnKey.Cpu);
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsEqualTo(120d);
    }

    [Test]
    public async Task PerformanceHistory_aligns_all_series_when_devices_or_system_disappear()
    {
        var history = new PerformanceHistory();
        SystemMetrics Build(int forCores, int numaNodes, int disks, int gpus, int adapters)
        {
            var cores = new List<CpuCoreSample>();
            for (int i = 0; i < forCores; i++)
            {
                cores.Add(new CpuCoreSample(i, 10 + i, 3000));
            }

            var numa = new List<CpuNumaNodeSample>();
            for (int i = 0; i < numaNodes; i++)
            {
                numa.Add(new CpuNumaNodeSample(i, 20 + i));
            }

            var diskMetrics = new List<DiskDeviceMetrics>();
            for (int i = 0; i < disks; i++)
            {
                diskMetrics.Add(new DiskDeviceMetrics { Name = "disk" + i, ActivityPercent = MetricValue<double>.Valid(5 + i, MetricSource.Pdh), ReadBytesPerSecond = MetricValue<double>.Valid(100 + i, MetricSource.Pdh), WriteBytesPerSecond = MetricValue<double>.Valid(50 + i, MetricSource.Pdh) });
            }

            var gpuMetrics = new List<GpuAdapterMetrics>();
            for (int i = 0; i < gpus; i++)
            {
                gpuMetrics.Add(new GpuAdapterMetrics { Index = i, Name = "GPU" + i, UtilizationPercent = MetricValue<double>.Valid(30 + i, MetricSource.Pdh) });
            }

            var adapterMetrics = new List<NetworkAdapterMetrics>();
            for (int i = 0; i < adapters; i++)
            {
                string name = i == 0 ? "A" : "B";
                adapterMetrics.Add(new NetworkAdapterMetrics { Name = name, SendMbps = MetricValue<double>.Valid(1 + i, MetricSource.Win32), ReceiveMbps = MetricValue<double>.Valid(2 + i, MetricSource.Win32) });
            }

            return new SystemMetrics
            {
                Cpu = new CpuSystemMetrics
                {
                    TotalPercent = MetricValue<double>.Valid(20, MetricSource.NtSnapshot),
                    KernelPercent = MetricValue<double>.Valid(5, MetricSource.NtSnapshot),
                    Cores = cores,
                    NumaNodes = numa,
                },
                Memory = new MemorySystemMetrics { TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32), AvailableBytes = MetricValue<long>.Valid(400, MetricSource.Win32) },
                Disks = diskMetrics,
                Gpus = gpuMetrics,
                NetworkAdapters = adapterMetrics,
                Battery = new BatteryMetrics { IsPresent = true, ChargePercent = MetricValue<double>.Valid(80, MetricSource.Win32) },
            };
        }

        history.Append(Build(2, 2, 2, 2, 2));
        history.Append(Build(1, 1, 1, 1, 1));

        await Assert.That(history.CpuCore(0).Count).IsEqualTo(PerformanceHistory.Capacity);
        await Assert.That(history.CpuCore(1).Count).IsEqualTo(PerformanceHistory.Capacity);
        await Assert.That(history.CpuCore(0)[^1]).IsEqualTo(10d);
        await Assert.That(history.CpuCore(1)[^1]).IsNull().Because("a disappeared logical processor still receives a gap");
        await Assert.That(history.NumaNode(0)[^1]).IsEqualTo(20d);
        await Assert.That(history.NumaNode(1)[^1]).IsNull();
        await Assert.That(history.Disk(0)[^1]).IsEqualTo(5d);
        await Assert.That(history.Disk(1)[^1]).IsNull();
        await Assert.That(history.DiskRead(1)[^1]).IsNull();
        await Assert.That(history.Gpu(0)[^1]).IsEqualTo(30d);
        await Assert.That(history.Gpu(1)[^1]).IsNull();
        await Assert.That(history.NetworkSend("A")[^1]).IsEqualTo(1d);
        await Assert.That(history.NetworkSend("B")[^1]).IsNull();

        history.Append(null);
        await Assert.That(history.Cpu[^1]).IsNull();
        await Assert.That(history.CpuCore(0)[^1]).IsNull();
        await Assert.That(history.NumaNode(0)[^1]).IsNull();
        await Assert.That(history.Disk(0)[^1]).IsNull();
        await Assert.That(history.DiskRead(0)[^1]).IsNull();
        await Assert.That(history.Gpu(0)[^1]).IsNull();
        await Assert.That(history.NetworkSend("A")[^1]).IsNull();
        await Assert.That(history.BatteryCharge[^1]).IsNull();
        await Assert.That(history.CpuCore(0).Count).IsEqualTo(PerformanceHistory.Capacity);
    }

    [Test]
    public async Task PerformanceHistory_reclaims_disappeared_device_rings_after_retention()
    {
        var history = new PerformanceHistory();
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics
            {
                TotalPercent = MetricValue<double>.Valid(20, MetricSource.NtSnapshot),
                KernelPercent = MetricValue<double>.Valid(5, MetricSource.NtSnapshot),
                Cores = [new CpuCoreSample(0, 10, 3000), new CpuCoreSample(1, 20, 3000)],
                NumaNodes = [new CpuNumaNodeSample(0, 15), new CpuNumaNodeSample(1, 25)],
            },
            Memory = new MemorySystemMetrics { TotalBytes = MetricValue<long>.Valid(1000, MetricSource.Win32), AvailableBytes = MetricValue<long>.Valid(400, MetricSource.Win32) },
            Disks =
            [
                new DiskDeviceMetrics { Name = "disk0", ActivityPercent = MetricValue<double>.Valid(5, MetricSource.Pdh), ReadBytesPerSecond = MetricValue<double>.Valid(100, MetricSource.Pdh), WriteBytesPerSecond = MetricValue<double>.Valid(50, MetricSource.Pdh) },
                new DiskDeviceMetrics { Name = "disk1", ActivityPercent = MetricValue<double>.Valid(6, MetricSource.Pdh), ReadBytesPerSecond = MetricValue<double>.Valid(100, MetricSource.Pdh), WriteBytesPerSecond = MetricValue<double>.Valid(50, MetricSource.Pdh) },
            ],
            Gpus =
            [
                new GpuAdapterMetrics { Index = 0, Name = "GPU0", UtilizationPercent = MetricValue<double>.Valid(30, MetricSource.Pdh), DedicatedMemoryUsedBytes = MetricValue<double>.Valid(1024, MetricSource.Pdh), SharedMemoryUsedBytes = MetricValue<double>.Valid(512, MetricSource.Pdh) },
                new GpuAdapterMetrics { Index = 1, Name = "GPU1", UtilizationPercent = MetricValue<double>.Valid(40, MetricSource.Pdh), DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2048, MetricSource.Pdh), SharedMemoryUsedBytes = MetricValue<double>.Valid(1024, MetricSource.Pdh) },
            ],
            NetworkAdapters =
            [
                new NetworkAdapterMetrics { Name = "A", SendMbps = MetricValue<double>.Valid(1, MetricSource.Win32), ReceiveMbps = MetricValue<double>.Valid(2, MetricSource.Win32) },
                new NetworkAdapterMetrics { Name = "B", SendMbps = MetricValue<double>.Valid(3, MetricSource.Win32), ReceiveMbps = MetricValue<double>.Valid(4, MetricSource.Win32) },
            ],
        };

        history.Append(system);
        int initialSeries = history.DeviceSeriesCount;
        await Assert.That(initialSeries).IsGreaterThan(0);
        history.Append(null);
        await Assert.That(history.DeviceSeriesCount).IsEqualTo(initialSeries).Because("disappeared device rings are retained while they still hold history");

        for (int i = 1; i < PerformanceHistory.Capacity; i++)
        {
            history.Append(null);
        }

        await Assert.That(history.DeviceSeriesCount).IsEqualTo(0).Because("rings whose values have all aged out are reclaimed instead of accumulating per device name");
        await Assert.That(history.Gpu(0).Count).IsEqualTo(PerformanceHistory.Capacity);
        await Assert.That(history.Gpu(0)[^1]).IsNull();
        await Assert.That(history.NetworkSend("A").Count).IsEqualTo(PerformanceHistory.Capacity);
        await Assert.That(history.NetworkSend("A")[^1]).IsNull();
    }

    [Test]
    public async Task AppModel_dispose_releases_snapshot_leases_and_ignores_late_refresh()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        int before = model.RefreshCount;
        await Assert.That(runtime.Snapshots.Latest!.RefCount).IsGreaterThan(1);

        model.Dispose();
        model.Dispose();
        await Assert.That(model.IsDisposed).IsTrue();
        await Assert.That(runtime.Snapshots.Latest!.RefCount).IsEqualTo(2).Because("only the store and the coordinator's shared base snapshot reference remain after the model releases its lease");

        model.RefreshFromSnapshot(force: true);
        await Assert.That(model.RefreshCount).IsEqualTo(before);
    }

    [Test]
    public async Task StatusBar_source_freshness_summary_lives_in_tooltip_and_aria_without_banners()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        SnapshotView baseView = model.Snapshot.Peek();
        var view = baseView with
        {
            SourceStates =
            [
                SourceState(SourceNames.NtSnapshot, SourceFreshness.Fresh, 12),
                SourceState(SourceNames.Gpu, SourceFreshness.Stale, 800),
                SourceState(SourceNames.Disk, SourceFreshness.Unavailable),
            ],
        };

        Node bar = ShellPage.BuildStatusBar(model, model.Ui.Peek(), view);
        var host = new UiHost(bar, 1240, 40);
        Element live = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-live-ind"))).HasSingleItem();
        string title = live.GetAttribute("title") ?? string.Empty;
        string aria = live.GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(title).Contains("NT 快照 新鲜 (12 ms)");
        await Assert.That(title).Contains("GPU 过期 (800 ms)");
        await Assert.That(title).Contains("磁盘 不可用");
        await Assert.That(aria).IsEqualTo(title);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hw-rows")).Count).IsEqualTo(0).Because("no per-source banners or extra panels are added");

        Loc.Use(LanguagePreference.English);
        try
        {
            Node englishBar = ShellPage.BuildStatusBar(model, model.Ui.Peek(), view);
            var englishHost = new UiHost(englishBar, 1240, 40);
            Element englishLive = await Assert.That(englishHost.FindAll(e => HasClassToken(e, "wt-live-ind"))).HasSingleItem();
            string englishTitle = englishLive.GetAttribute("title") ?? string.Empty;
            await Assert.That(englishTitle).Contains("Sources");
            await Assert.That(englishTitle).Contains("NT snapshot Fresh");
            await Assert.That(englishTitle).Contains("GPU Stale");
            await Assert.That(englishTitle).Contains("Disk Unavailable");
        }
        finally
        {
            Loc.Use(LanguagePreference.SimplifiedChinese);
        }
    }

    private sealed class RecordingBluetoothSource : IBluetoothSource
    {
        public List<bool> ActiveChanges { get; } = [];

        public ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<BluetoothMetrics>.Success(BluetoothMetrics.Unavailable));

        public void SetActive(bool active) => ActiveChanges.Add(active);

        public void Dispose()
        {
        }
    }

    private static BluetoothMetrics TestBluetooth(IReadOnlyList<BluetoothDeviceMetrics>? devices = null) => new()
    {
        IsPresent = true,
        RadioState = BluetoothRadioState.On,
        AdapterName = "Intel Bluetooth Adapter",
        Address = "AA:BB:CC:DD:EE:FF",
        Manufacturer = "Intel",
        Connectable = true,
        Discoverable = false,
        Devices = devices ??
        [
            new BluetoothDeviceMetrics("Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true, 86),
            new BluetoothDeviceMetrics("Mouse", "AA:BB:CC:11:22:33", BluetoothDeviceCategory.Peripheral, true, false, 55),
            new BluetoothDeviceMetrics("Band", "", BluetoothDeviceCategory.OtherLowEnergy, true, null),
            new BluetoothDeviceMetrics("Speaker", "AA:BB:CC:22:33:44", BluetoothDeviceCategory.Audio, true, true),
        ],
    };

    [Test]
    public async Task PerformancePage_bluetooth_card_header_devices_and_stats_are_read_only_and_masked()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Privacy.ShowSensitiveInfo = false;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        SnapshotView snapshot = model.Snapshot.Peek();
        model.Snapshot.Value = snapshot with { System = snapshot.System with { Bluetooth = TestBluetooth() } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int bluetoothIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Bluetooth);
        await Assert.That(bluetoothIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(resources[bluetoothIndex].Id).IsEqualTo("bluetooth");
        await Assert.That(resources[bluetoothIndex].Title).IsEqualTo("蓝牙");
        await Assert.That(resources[bluetoothIndex].Subtitle).IsEqualTo("Intel Bluetooth Adapter");
        await Assert.That(resources[bluetoothIndex].ValueText).IsEqualTo("2 已连接 / 4 已配对");

        model.SelectResource(bluetoothIndex);
        host.RunFrames(20);
        Element head = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-head"))).HasSingleItem();
        await Assert.That(head.TextContent).Contains("蓝牙");
        await Assert.That(head.TextContent).Contains("Intel Bluetooth Adapter");
        await Assert.That(head.TextContent).Contains("已配对和已连接的设备");
        await Assert.That(head.TextContent).Contains("2 / 4");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg")).Count).IsEqualTo(0).Because("Bluetooth has no overview/detail segment");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-chart-host")).Count).IsEqualTo(0).Because("Bluetooth has no charts");
        int sidebarChartCount = host.FindAll(e => HasClassToken(e, "wt-res-chart")).Count;
        await Assert.That(sidebarChartCount).IsEqualTo(resources.Count - 1).Because("the Bluetooth card uses a static icon tile, while other resources keep their mini charts");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-res-bt-tile"))).HasSingleItem();

        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-bt-device")).ToList();
        await Assert.That(rows.Count).IsEqualTo(4);
        string row0 = rows[0].TextContent;
        await Assert.That(row0).Contains("Headphones");
        await Assert.That(row0).Contains("音频");
        await Assert.That(row0).Contains("已脱敏");
        await Assert.That(row0).Contains("已连接");
        await Assert.That(row0).Contains("86%");
        await Assert.That(row0).DoesNotContain("11:22:33:44:55:66");
        string aria0 = rows[0].GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(aria0).Contains("Headphones");
        await Assert.That(aria0).Contains("音频");
        await Assert.That(aria0).Contains("已脱敏");
        await Assert.That(aria0).Contains("已连接");
        await Assert.That(aria0).Contains("电量 86%");
        await Assert.That(rows[1].TextContent).Contains("Mouse");
        await Assert.That(rows[1].TextContent).Contains("外设");
        await Assert.That(rows[1].TextContent).Contains("已断开");
        await Assert.That(rows[1].TextContent).DoesNotContain("55%").Because("disconnected devices do not show cached battery levels");
        await Assert.That(rows[2].TextContent).Contains("Band");
        await Assert.That(rows[2].TextContent).Contains("其他 (BLE)");
        await Assert.That(rows[2].TextContent).Contains("—");
        await Assert.That(rows[3].TextContent).Contains("Speaker");
        await Assert.That(rows[3].TextContent).Contains("已连接");
        await Assert.That(rows[3].TextContent).Contains("—").Because("connected devices without a published battery level show — instead of 0%");
        string aria3 = rows[3].GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(aria3).Contains("电量 —");
        List<Element> batteryRows = host.FindAll(e => HasClassToken(e, "wt-bt-battery")).ToList();
        await Assert.That(batteryRows.Count).IsEqualTo(2).Because("only connected devices get a battery indicator");
        await Assert.That(batteryRows.Count(e => HasClassToken(e, "is-unknown"))).IsEqualTo(1);
        Element knownBattery = batteryRows.First(e => !HasClassToken(e, "is-unknown"));
        await Assert.That(knownBattery.GetAttribute("title")).IsEqualTo("电量 86%");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-device") && (e.GetAttribute("role") == "button" || e.GetAttribute("role") == "menuitem")).Count).IsEqualTo(0).Because("device rows are read-only with no write actions");

        Element stats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-bluetooth"))).HasSingleItem();
        string statsText = stats.TextContent;
        foreach (string expected in new[] { "已连接", "已配对", "可连接", "可发现", "适配器名称", "蓝牙地址", "制造商", "无线电状态", "Intel", "已开启", "已脱敏", "是", "否" })
        {
            await Assert.That(statsText).Contains(expected);
        }

        // Turning sensitive display back on reveals the real device/adapter addresses.
        model.Settings.Privacy.ShowSensitiveInfo = true;
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        Element statsVisible = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-bluetooth"))).HasSingleItem();
        await Assert.That(statsVisible.TextContent).Contains("AA:BB:CC:DD:EE:FF");
        List<Element> visibleRows = host.FindAll(e => HasClassToken(e, "wt-bt-device")).ToList();
        await Assert.That(visibleRows[0].TextContent).Contains("11:22:33:44:55:66");
    }

    [Test]
    public async Task PerformancePage_bluetooth_empty_state_unknown_radio_narrow_window_and_perf_detail_isolation()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        SnapshotView snapshot = model.Snapshot.Peek();
        BluetoothMetrics emptyOn = new()
        {
            IsPresent = true,
            RadioState = BluetoothRadioState.On,
            AdapterName = "BT Adapter",
            Address = "AA:BB:CC:DD:EE:FF",
            Connectable = null,
            Discoverable = false,
            Devices = [],
        };
        model.Snapshot.Value = snapshot with { System = snapshot.System with { Bluetooth = emptyOn } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int cpuIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Cpu);
        int bluetoothIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Bluetooth);
        await Assert.That(cpuIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(bluetoothIndex).IsGreaterThanOrEqualTo(0);
        await Assert.That(resources[bluetoothIndex].ValueText).IsEqualTo("0 已连接 / 0 已配对");

        model.SelectResource(cpuIndex);
        model.SetPerformanceDetail(true);
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg")).Count).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main") && HasClassToken(e, "is-detail")).Count).IsEqualTo(1);

        model.SelectResource(bluetoothIndex);
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-seg")).Count).IsEqualTo(0).Because("switching to Bluetooth ignores PerfDetail and hides the segment");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main") && HasClassToken(e, "is-detail")).Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-empty")).Count).IsEqualTo(1);
        await Assert.That(host.Root.RootElement.TextContent).Contains("没有已配对或已连接的设备");
        Element stats = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-stats-card") && HasClassToken(e, "is-bluetooth"))).HasSingleItem();
        List<Element> statRowElements = host.FindAll(e => HasClassToken(e, "wt-stat-row")).ToList();
        await Assert.That(statRowElements.Count).IsEqualTo(4);
        await Assert.That(statRowElements[0].TextContent).Contains("已连接");
        await Assert.That(statRowElements[0].TextContent).Contains("0");
        await Assert.That(statRowElements[1].TextContent).Contains("已配对");
        await Assert.That(statRowElements[1].TextContent).Contains("0");
        await Assert.That(statRowElements[2].TextContent).Contains("可连接");
        await Assert.That(statRowElements[2].TextContent).Contains("—").Because("unknown connectable value stays — instead of guessing");
        await Assert.That(statRowElements[3].TextContent).Contains("可发现");
        await Assert.That(statRowElements[3].TextContent).Contains("否").Because("radio On with a real false value shows 否");
        await Assert.That(stats.TextContent).Contains("已开启").Because("radio On shows 已开启");

        // Switching back restores the CPU overview/detail state (PerfDetail stayed true).
        model.SelectResource(cpuIndex);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().PerfDetail).IsTrue();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-main") && HasClassToken(e, "is-detail")).Count).IsEqualTo(1);

        // Minimum window 960x600: Bluetooth overview stays inside the viewport without horizontal overflow.
        model.SelectResource(bluetoothIndex);
        host.Resize(960, 600);
        host.RunFrames(20);
        Element card = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-device-card"))).HasSingleItem();
        Rect cardRect = card.GetBoundingClientRect();
        await Assert.That(cardRect.Left).IsGreaterThanOrEqualTo(0f);
        await Assert.That(cardRect.Right).IsLessThanOrEqualTo(960.5f);
        await Assert.That(cardRect.Bottom).IsLessThanOrEqualTo(600.5f);
    }

    [Test]
    public async Task PerformancePage_bluetooth_card_is_hidden_unless_radio_is_on()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        SnapshotView snapshot = model.Snapshot.Peek();
        model.Snapshot.Value = snapshot with { System = snapshot.System with { Bluetooth = TestBluetooth() } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int bluetoothIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Bluetooth);
        await Assert.That(bluetoothIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(bluetoothIndex);
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-device-card")).Count).IsEqualTo(1);

        foreach (BluetoothRadioState hiddenState in new[] { BluetoothRadioState.Off, BluetoothRadioState.Disabled, BluetoothRadioState.Unknown })
        {
            SnapshotView current = model.Snapshot.Peek();
            model.Snapshot.Value = current with { System = current.System with { Bluetooth = TestBluetooth() with { RadioState = hiddenState } } };
            model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
            host.RunFrames(20);

            List<PerformanceResource> hiddenResources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
            await Assert.That(hiddenResources.Any(resource => resource.Kind == PerformanceResourceKind.Bluetooth)).IsFalse().Because($"{hiddenState} hides the Bluetooth card from the performance resource list");
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-res-bt-tile")).Count).IsEqualTo(0);
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-device-card")).Count).IsEqualTo(0);
            Element title = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-perf-title"))).HasSingleItem();
            await Assert.That(title.TextContent).IsEqualTo("CPU").Because("when the selected Bluetooth resource disappears the page falls back to the first resource");
        }

        // Turning Bluetooth back on restores the card automatically.
        SnapshotView restored = model.Snapshot.Peek();
        model.Snapshot.Value = restored with { System = restored.System with { Bluetooth = TestBluetooth() } };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-bt-device-card")).Count).IsEqualTo(1);
    }

    [Test]
    public async Task AppModel_activates_bluetooth_only_while_performance_page_is_visible()
    {
        var bluetooth = new RecordingBluetoothSource();
        AppRuntime runtime = CreateRuntime(bluetoothSource: bluetooth);
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        await Assert.That(bluetooth.ActiveChanges.Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsFalse().Because("initial Processes page keeps Bluetooth inactive");

        model.SetPage(AppPage.Performance);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsTrue();
        model.SetPerformanceVisibility(false);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsFalse();
        model.SetPerformanceVisibility(true);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsTrue();
        model.SetPage(AppPage.Processes);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsFalse();
        model.SetPerformanceVisibility(true);
        await Assert.That(bluetooth.ActiveChanges[^1]).IsFalse().Because("window visibility changes do not activate Bluetooth outside the performance page");
    }

    [Test]
    public async Task PerformancePage_battery_uses_trend_chart_tiles_and_power_chart()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        var battery = new BatteryMetrics
        {
            IsPresent = true,
            OnAcPower = false,
            IsCharging = false,
            ChargePercent = MetricValue<double>.Valid(72.4, MetricSource.Win32),
            DischargePowerWatts = MetricValue<double>.Valid(10.3, MetricSource.Win32),
            HealthPercent = MetricValue<double>.Valid(93.1, MetricSource.Win32),
            CycleCount = MetricValue<int>.Valid(142, MetricSource.Win32),
            EstimatedRemainingMinutes = MetricValue<int>.Valid(345, MetricSource.Win32),
        };
        SnapshotView snapshot = model.Snapshot.Peek();
        SystemMetrics system = snapshot.System with { Battery = battery };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(10);
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        int batteryIndex = resources.FindIndex(resource => resource.Kind == PerformanceResourceKind.Battery);
        await Assert.That(batteryIndex).IsGreaterThanOrEqualTo(0);
        model.SelectResource(batteryIndex);
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("剩余电量").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("预计剩余时间").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("放电功率趋势（估算）").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-quick-tile").Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-chart-plot")).Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-battery-visual")).Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-batt-shell")).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Context_menu_flips_inside_window_and_avoids_horizontal_scroll_content()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        model.OpenContextMenu(new ContextMenuModel(
            [
                new ContextMenuItem("详情"),
                new ContextMenuItem("一个很长很长的菜单选项用于验证不会出现横向滚动条"),
                new ContextMenuItem("禁用项", Disabled: true, DisabledReason: "这是一个很长的禁用原因说明"),
            ],
            1200,
            760,
            "测试菜单"));
        host.RunFrames(20);

        Element menu = await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-menu")).HasSingleItem();
        Rect rect = menu.GetBoundingClientRect();
        await Assert.That(rect.Left).IsGreaterThanOrEqualTo(0f);
        await Assert.That(rect.Top).IsGreaterThanOrEqualTo(0f);
        await Assert.That(rect.Right).IsLessThanOrEqualTo(1240f + 0.5f);
        await Assert.That(rect.Bottom).IsLessThanOrEqualTo(800f + 0.5f);
        await Assert.That(menu.GetStyleOverride("left")).IsNotNull();
        await Assert.That(menu.GetStyleOverride("top")).IsNotNull();
        await Assert.That(host.FindAll(e => HasClass(e, "wt-menu-reason")).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Management_lists_type_ahead_selects_rows_and_resolves_app_icons()
    {
        var serviceStore = new FakeServiceStore();
        serviceStore.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "A", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", @"C:\Windows\System32\notepad.exe", "A", [], [], false, false));
        serviceStore.Items.Add(new ServiceInfo("BetaSvc", "Beta Service", "B", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Windows\System32\notepad.exe", "B", [], [], false, false));
        serviceStore.Items.Add(new ServiceInfo("GammaSvc", "Gamma Service", "G", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", @"C:\Windows\System32\notepad.exe", "G", [], [], false, false));
        var startupStore = new FakeStartupStore();
        startupStore.Items.Add(new StartupItem("alpha", "Alpha Startup", null, null, true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Windows\\notepad.exe\"", @"C:\Windows\notepad.exe", false, false));
        startupStore.Items.Add(new StartupItem("beta", "Beta Startup", null, null, true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Windows\\notepad.exe\"", @"C:\Windows\notepad.exe", false, false));
        var connectionStore = new FakeConnectionStore();
        connectionStore.Items.Add(new ConnectionInfo("c1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\Windows\notepad.exe", new ProcessKey(100, 1000)));
        connectionStore.Items.Add(new ConnectionInfo("c2", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5001, "127.0.0.1", 443, ConnectionState.Established, 101, "beta.exe", @"C:\Windows\notepad.exe", new ProcessKey(101, 1000)));

        AppRuntime runtime = CreateRuntime(icons: new StubIconSource(), services: serviceStore, startup: startupStore, connections: connectionStore);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);
        PressKey(host, PhysicalKey.KeyB, "b", "b");
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SelectedServices).Contains("BetaSvc");
        await Assert.That(model.Ui.Peek().ManagementScrollKey).IsEqualTo("BetaSvc");
        await Assert.That(model.Ui.Peek().ManagementScrollRevision).IsGreaterThan(0);
        for (int attempt = 0; attempt < 100 && model.Icons.CachedProcessCount < serviceStore.Items.Count; attempt++)
        {
            await Task.Delay(10);
        }

        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-app-icon")).Count).IsGreaterThan(0);

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);
        PressKey(host, PhysicalKey.KeyB, "b", "b");
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SelectedStartup).Contains("beta");

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);
        PressKey(host, PhysicalKey.KeyB, "b", "b");
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SelectedConnections).Contains("c2");
    }

    [Test]
    public async Task Process_table_hover_card_shows_path_and_key_fields_and_clears_on_leave()
    {
        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(40);
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
        var table = new ProcessTable
        {
            Rows = view,
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var host = new UiHost(new TableHost(table), 1240, 800, manualClock: true);
        byte[] baseline = RenderFrame(host);

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, scrollRect.Left + 160, scrollRect.Top + 16, PointerButtons.None, PointerButtons.None);
        host.RunFrames(4);

        await Assert.That(table.LastHoverTooltipText).IsEqualTo(string.Empty).Because("hover card waits for the show delay before painting");
        host.AdvanceHover(400);
        ProcessViewRow hovered = view[0];
        string card = table.LastHoverTooltipText;
        await Assert.That(card).Contains(hovered.Row.Path!).WithComparison(StringComparison.Ordinal).Because("hover card must show the executable path");
        await Assert.That(card).Contains("PID " + hovered.Row.Pid.ToString(CultureInfo.InvariantCulture)).WithComparison(StringComparison.Ordinal);
        await Assert.That(card).DoesNotContain("内存").Because("process hover card omits memory usage");
        await Assert.That(card).DoesNotContain("CPU").Because("process hover card omits CPU usage");
        byte[] hoveredPixels = RenderFrame(host);
        await Assert.That(CountPixelDiffs(baseline, hoveredPixels)).IsGreaterThan(500).Because("hover card is painted into the table surface");

        SendPointer(host, RawPointerEventType.Move, scrollRect.Right - 30, scrollRect.Top + 16, PointerButtons.None, PointerButtons.None);
        host.AdvanceHover(200);
        await Assert.That(table.LastHoverTooltipText).IsEqualTo(string.Empty).Because("hover card only triggers over the Name column");
        await Assert.That(CountPixelDiffs(hoveredPixels, RenderFrame(host))).IsGreaterThan(500).Because("hover card disappears after leaving the Name column");

        SendPointer(host, RawPointerEventType.Move, -10, -10, PointerButtons.None, PointerButtons.None);
        host.RunFrames(4);
        await Assert.That(table.LastHoverTooltipText).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Management_pages_show_row_hover_cards_with_key_fields_and_wrap_long_paths()
    {
        var serviceStore = new FakeServiceStore();
        string longPath = @"C:\Program Files\VeryLongDirectoryName\" + new string('X', 160) + @"\service.exe";
        serviceStore.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha description", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Program Files\Alpha\Alpha.exe", "Net", [], [], false, false));
        serviceStore.Items.Add(new ServiceInfo("BetaSvc", "Beta Service", "Beta description", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", longPath, "Net", [], [], false, false));
        var startupStore = new FakeStartupStore();
        startupStore.Items.Add(new StartupItem("alpha", "Alpha Startup", "Alpha Publisher", null, true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Alpha\\alpha.exe\" --run", @"C:\Program Files\Alpha\alpha.exe", false, false));
        var connectionStore = new FakeConnectionStore();
        connectionStore.Items.Add(new ConnectionInfo("c1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "93.184.216.34", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\Program Files\Alpha\alpha.exe", new ProcessKey(100, 1000)));

        AppRuntime runtime = CreateRuntime(services: serviceStore, startup: startupStore, connections: connectionStore);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800, manualClock: true);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        static bool IsTipShown(Element tip) => string.Equals(tip.GetStyleOverride("display"), "flex", StringComparison.Ordinal);

        async Task<Element> HoverRowAsync(Element row)
        {
            Element nameCell = row.Children.First(c => HasClassToken(c, "name"));
            Rect rect = nameCell.GetBoundingClientRect();
            SendPointer(host, RawPointerEventType.Move, rect.Left + (rect.Width * 0.4), rect.Top + (rect.Height * 0.5), PointerButtons.None, PointerButtons.None);
            host.RunFrames(4);
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-row-tip") && IsTipShown(e)).Count).IsEqualTo(0).Because("hover card waits for the show delay");
            host.AdvanceHover(400);
            List<Element> visible = host.FindAll(e => HasClassToken(e, "wt-row-tip") && IsTipShown(e));
            return await Assert.That(visible).HasSingleItem();
        }

        async Task LeaveAsync()
        {
            SendPointer(host, RawPointerEventType.Move, -10, -10, PointerButtons.None, PointerButtons.None);
            host.AdvanceHover(200);
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-row-tip") && IsTipShown(e)).Count).IsEqualTo(0);
        }

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);
        List<Element> serviceRows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(serviceRows.Count).IsGreaterThanOrEqualTo(2);
        Element serviceTip = await HoverRowAsync(serviceRows[0]);
        string serviceText = serviceTip.TextContent;
        await Assert.That(serviceText).Contains("Alpha Service").WithComparison(StringComparison.Ordinal);
        await Assert.That(serviceText).Contains("运行中 · 自动").WithComparison(StringComparison.Ordinal);
        await Assert.That(serviceText).Contains(@"C:\Program Files\Alpha\Alpha.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(serviceText).Contains("Alpha description").WithComparison(StringComparison.Ordinal);
        float shortHeight = serviceTip.GetBoundingClientRect().Height;
        await LeaveAsync();

        Element pidCell = serviceRows[0].Children.First(c => HasClassToken(c, "num"));
        Rect pidRect = pidCell.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, pidRect.Left + (pidRect.Width * 0.5), pidRect.Top + (pidRect.Height * 0.5), PointerButtons.None, PointerButtons.None);
        host.AdvanceHover(400);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-row-tip") && IsTipShown(e)).Count).IsEqualTo(0).Because("hover card only triggers over the Name cell");
        await LeaveAsync();

        Element longTip = await HoverRowAsync(serviceRows[1]);
        await Assert.That(longTip.TextContent).Contains(longPath).WithComparison(StringComparison.Ordinal);
        float longHeight = longTip.GetBoundingClientRect().Height;
        await Assert.That(longHeight).IsGreaterThan(shortHeight + 10f).Because("long paths wrap inside the hover card instead of clipping");
        await LeaveAsync();

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);
        List<Element> startupRows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(startupRows.Count).IsGreaterThanOrEqualTo(1);
        Element startupTip = await HoverRowAsync(startupRows[0]);
        string startupText = startupTip.TextContent;
        await Assert.That(startupText).Contains("Alpha Startup").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupText).Contains("已启用").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupText).Contains("注册表（当前用户）").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupText).Contains("--run").WithComparison(StringComparison.Ordinal);
        await LeaveAsync();

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);
        List<Element> connectionRows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(connectionRows.Count).IsGreaterThanOrEqualTo(1);
        Element connectionTip = await HoverRowAsync(connectionRows[0]);
        string connectionText = connectionTip.TextContent;
        await Assert.That(connectionText).Contains("127.0.0.1:5000").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionText).Contains("93.184.216.34:443").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionText).Contains("TCP · 已建立 · IPv4").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionText).Contains(@"C:\Program Files\Alpha\alpha.exe").WithComparison(StringComparison.Ordinal);
        await LeaveAsync();

        model.SetConnectionGrouped(true);
        host.RunFrames(20);
        Element? groupRow = host.FindAll(e => HasClassToken(e, "wt-mt-row") && HasClassToken(e, "group")).FirstOrDefault();
        await Assert.That(groupRow).IsNotNull();
        Element groupTip = await HoverRowAsync(groupRow!);
        await Assert.That(groupTip.TextContent).Contains("个连接").WithComparison(StringComparison.Ordinal);
        await Assert.That(groupTip.TextContent).Contains(@"C:\Program Files\Alpha\alpha.exe").WithComparison(StringComparison.Ordinal);
        await LeaveAsync();
    }

    [Test]
    public async Task Management_hover_card_delays_then_fades_in_and_out()
    {
        var serviceStore = new FakeServiceStore();
        serviceStore.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha description", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Alpha.exe", "Net", [], [], false, false));
        AppRuntime runtime = CreateRuntime(services: serviceStore);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800, manualClock: true);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);

        Element row = host.FindAll(e => HasClassToken(e, "wt-mt-row")).First();
        Element nameCell = row.Children.First(c => HasClassToken(c, "name"));
        Rect rect = nameCell.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, rect.Left + 20, rect.Top + (rect.Height * 0.5), PointerButtons.None, PointerButtons.None);
        host.RunFrames(4);
        Element tip = host.FindAll(e => HasClassToken(e, "wt-row-tip")).Single();

        host.AdvanceHover(160);
        await Assert.That(tip.GetStyleOverride("display")).IsNotEqualTo("flex").Because("card stays hidden during the show delay");
        host.AdvanceHover(32);
        await Assert.That(tip.GetStyleOverride("display")).IsEqualTo("flex");
        await Assert.That(ParseStyleNumber(tip.GetStyleOverride("opacity"))).IsEqualTo(0d);
        host.AdvanceHover(32);
        double fadingIn = ParseStyleNumber(tip.GetStyleOverride("opacity"));
        await Assert.That(fadingIn).IsGreaterThan(0d).And.IsLessThan(1d);
        host.AdvanceHover(160);
        await Assert.That(ParseStyleNumber(tip.GetStyleOverride("opacity"))).IsEqualTo(1d);

        Element pidCell = row.Children.First(c => HasClassToken(c, "num"));
        Rect pidRect = pidCell.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, pidRect.Left + (pidRect.Width * 0.5), pidRect.Top + (pidRect.Height * 0.5), PointerButtons.None, PointerButtons.None);
        host.RunFrames(2);
        host.AdvanceHover(48);
        double fadingOut = ParseStyleNumber(tip.GetStyleOverride("opacity"));
        await Assert.That(tip.GetStyleOverride("display")).IsEqualTo("flex");
        await Assert.That(fadingOut).IsGreaterThan(0d).And.IsLessThan(1d);
        host.AdvanceHover(120);
        await Assert.That(tip.GetStyleOverride("display")).IsEqualTo("none");
    }

    private static double ParseStyleNumber(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : -1d;

    [Test]
    public async Task Dark_theme_uses_cool_charcoal_layers_with_clear_borders()
    {
        string block = ExtractCssBlock(ShellStyles.Css, ".wt-app[data-wt-dark=\"true\"]");
        string chrome = CssToken(block, "--wt-chrome");
        string bg = CssToken(block, "--wt-bg");
        string card = CssToken(block, "--wt-card");
        string surface = CssToken(block, "--wt-surface");
        string elevated = CssToken(block, "--wt-elevated");
        string fg = CssToken(block, "--wt-fg");
        string fg2 = CssToken(block, "--wt-fg2");
        string muted = CssToken(block, "--wt-muted-fg");
        string primary = CssToken(block, "--wt-primary");
        string border = CssToken(block, "--wt-border-subtle");
        string line = CssToken(block, "--wt-line");

        string[] layers = [chrome, bg, card, surface, elevated];
        double previous = -1d;
        foreach (string layer in layers)
        {
            (int r, int g, int b) = ParseHex(layer);
            await Assert.That(b).IsGreaterThanOrEqualTo(r + 1).Because("dark layers keep a restrained cool graphite tint: " + layer);
            await Assert.That(b).IsLessThanOrEqualTo(r + 4).Because("dark layers stay close to neutral gray after the daylight rebalance: " + layer);
            await Assert.That(r).IsEqualTo(g).Because("dark layers keep equal red/green channels: " + layer);
            double luminance = RelativeLuminance(layer);
            await Assert.That(luminance).IsGreaterThan(previous).Because("layers ascending chrome < bg < card < surface < elevated");
            previous = luminance;
        }

        (int bgR, _, _) = ParseHex(bg);
        (int cardR, _, int cardBlue) = ParseHex(card);
        (int borderR, _, _) = ParseHex(border);
        (int lineR, _, _) = ParseHex(line);
        await Assert.That(bgR).IsGreaterThanOrEqualTo(32).Because("dark canvas is raised to lighter matte graphite for natural ambient light");
        await Assert.That(cardR - bgR).IsGreaterThanOrEqualTo(8).Because("card clearly separates from the dark canvas");
        await Assert.That(borderR - cardR).IsGreaterThanOrEqualTo(12).Because("card outline is crisp against the card fill");
        await Assert.That(lineR - cardR).IsGreaterThanOrEqualTo(8).Because("row dividers remain visible on cards");
        await Assert.That(cardBlue - cardR).IsLessThanOrEqualTo(4).Because("card gray is less blue than the former cool charcoal");
        await Assert.That(ContrastRatio(border, card)).IsGreaterThanOrEqualTo(1.2d);
        await Assert.That(ContrastRatio(fg, card)).IsGreaterThanOrEqualTo(7d);
        await Assert.That(ContrastRatio(fg2, card)).IsGreaterThanOrEqualTo(4.5d);
        await Assert.That(ContrastRatio(muted, card)).IsGreaterThanOrEqualTo(4.5d);
        await Assert.That(ContrastRatio(primary, card)).IsGreaterThanOrEqualTo(4.5d);
        string resSel = CssToken(block, "--wt-res-sel");
        (int selR, int selG, int selB) = ParseHex(resSel);
        await Assert.That(selR).IsBetween(40, 55).Because("dark resource and history selected surfaces stay subdued instead of glowing blue");
        await Assert.That(selB - selR).IsBetween(6, 18).Because("selected surfaces keep a restrained slate tint");
        await Assert.That(RelativeLuminance(resSel)).IsLessThan(RelativeLuminance(elevated)).Because("selected rows stay darker than elevated panels in the dark theme");
        await Assert.That(ShellStyles.Css).Contains(".wt-page-performance .wt-res-item.active { background: var(--wt-res-sel); border-color: transparent; box-shadow: inset 2px 0 0 var(--wt-primary); }");
        await Assert.That(ShellStyles.Css).Contains(".wt-kpi-card.active { background: var(--wt-res-sel); box-shadow: inset 2.5px 0 0 var(--wt-primary); }").Because("history KPI selection shares the same selected surface token as the performance sidebar");
        await Assert.That(ShellStyles.Css).Contains(".wt-tl-item.active { background: var(--wt-res-sel); box-shadow: inset 2.5px 0 0 var(--wt-primary); }");

        string groupCss = ExtractCssBlock(ShellStyles.Css, ".wt-mt-row.group");
        await Assert.That(groupCss).DoesNotContain("background").Because("group rows keep the card surface instead of a full-row tint");
        await Assert.That(ShellStyles.Css).Contains(".wt-app[data-wt-dark=\"true\"] .wt-settings-nav { background: var(--wt-bg);").Because("dark settings sidebar uses the canvas layer like the reference");
        await Assert.That(ShellStyles.Css).Contains(".wt-app[data-wt-dark=\"true\"] .wt-settings-list-card > .wt-field-row + .wt-field-row { border-top: 1px solid var(--wt-line); }").Because("dark settings rows keep visible dividers");
        await Assert.That(ShellStyles.Css).Contains("linear-gradient(180deg, rgba(255, 255, 255, 0.035) 0%").Because("dark performance panels receive a soft top-lit daylight sheen");

        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(5);
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
        var tableHost = new UiHost(new DarkScrollHost(view), 1240, 800);
        byte[] pixels = RenderFrame(tableHost);
        int offset = (700 * 1240 + 600) * 4;
        (int cardRgb, int cardG, int cardB) = ParseHex(card);
        await Assert.That(pixels[offset]).IsEqualTo((byte)cardRgb).Because("dark table surface matches the CSS card layer");
        await Assert.That(pixels[offset + 1]).IsEqualTo((byte)cardG);
        await Assert.That(pixels[offset + 2]).IsEqualTo((byte)cardB);
    }

    private static string ExtractCssBlock(string css, string selector)
    {
        int start = css.IndexOf(selector + " {", StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        int open = css.IndexOf('{', start);
        int close = css.IndexOf('}', open + 1);
        return close > open ? css[(open + 1)..close] : string.Empty;
    }

    private static string CssToken(string block, string token)
    {
        int start = block.IndexOf(token + ":", StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        int valueStart = start + token.Length + 1;
        int end = block.IndexOf(';', valueStart);
        return end > valueStart ? block[valueStart..end].Trim() : string.Empty;
    }

    private static (int R, int G, int B) ParseHex(string value)
    {
        if (!value.StartsWith('#') || value.Length < 7)
        {
            return (-1, -1, -1);
        }

        return (
            int.Parse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private static double RelativeLuminance(string hex)
    {
        (int r, int g, int b) = ParseHex(hex);
        static double Linear(int channel)
        {
            double s = channel / 255d;
            return s <= 0.04045d ? s / 12.92d : Math.Pow((s + 0.055d) / 1.055d, 2.4d);
        }

        return (0.2126d * Linear(r)) + (0.7152d * Linear(g)) + (0.0722d * Linear(b));
    }

    private static double ContrastRatio(string first, string second)
    {
        double a = RelativeLuminance(first);
        double b = RelativeLuminance(second);
        double lighter = Math.Max(a, b);
        double darker = Math.Min(a, b);
        return (lighter + 0.05d) / (darker + 0.05d);
    }

    private static void PressKey(UiHost host, PhysicalKey key, string logical, string text, KeyModifiers modifiers = KeyModifiers.None)
    {
        var raw = new RawKeyEvent(RawKeyEventType.Down, key, modifiers, false, 0, TimeSpan.Zero, logical);
        host.Root.Input.DispatchKey(in raw, text);
    }

    private static byte[] RenderFrame(UiHost host, int width = 1240, int height = 800)
    {
        var backend = new SoftwareRenderBackend();
        using RenderTarget target = backend.CreateOffscreenTarget(new PixelSize(width, height), 1f);
        var options = new RenderOptions(Color.White, null, null, null, host.Pipeline.VisualSlots);
        target.Render(host.Pipeline.Frame, in options);
        byte[] pixels = new byte[width * height * 4];
        target.ReadPixels(new PixelRect(0, 0, width, height), pixels, PixelFormat.Rgba8888);
        return pixels;
    }

    private static int CountPixelDiffs(byte[] before, byte[] after)
    {
        int diff = 0;
        for (int i = 0; i + 3 < before.Length; i += 4)
        {
            if (before[i] != after[i] || before[i + 1] != after[i + 1] || before[i + 2] != after[i + 2])
            {
                diff++;
            }
        }

        return diff;
    }

    private static void SendPointer(
        UiHost host,
        RawPointerEventType type,
        double x,
        double y,
        PointerButtons changedButton,
        PointerButtons buttons)
    {
        var raw = new RawPointerEvent(
            type,
            PointerType.Mouse,
            1,
            new Point((float)x, (float)y),
            changedButton,
            buttons,
            KeyModifiers.None,
            TimeSpan.Zero,
            1f,
            0,
            0,
            false);
        host.Root.Input.DispatchPointer(in raw);
    }

    private static void ClickElementCenter(UiHost host, Element element)
    {
        Rect rect = element.GetBoundingClientRect();
        double x = rect.Left + (rect.Width / 2);
        double y = rect.Top + (rect.Height / 2);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
    }

    [Test]
    public async Task PerformancePage_resource_cards_can_be_dragged_to_reorder_and_keep_selection()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<Element> items = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(items.Count).IsGreaterThanOrEqualTo(3);
        Rect first = items[0].GetBoundingClientRect();
        Rect second = items[1].GetBoundingClientRect();
        double x = first.Left + Math.Min(40f, first.Width / 2f);
        double startY = first.Top + first.Height / 2f;
        double endY = second.Top + second.Height + 4f;
        SendPointer(host, RawPointerEventType.Down, x, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, startY + 4, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, endY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Up, x, endY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);

        await Assert.That(model.Settings.Performance.ResourceOrder[0]).IsEqualTo("memory");
        await Assert.That(model.Settings.Performance.ResourceOrder[1]).IsEqualTo("cpu");
        await Assert.That(model.Ui.Peek().ResourceIndex).IsEqualTo(1);
        List<Element> reordered = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(reordered[0].GetAttribute("aria-label")).Contains("内存").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task PerformancePage_resource_drag_preserves_hidden_resource_order_entries()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Performance.ResourceOrder = ["gpu-9", "cpu", "memory"];
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<Element> items = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(items.Count).IsGreaterThanOrEqualTo(2);
        Rect first = items[0].GetBoundingClientRect();
        Rect second = items[1].GetBoundingClientRect();
        double x = first.Left + Math.Min(40f, first.Width / 2f);
        double startY = first.Top + first.Height / 2f;
        double endY = second.Top + second.Height + 4f;
        SendPointer(host, RawPointerEventType.Down, x, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, startY + 4, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, endY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Up, x, endY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);

        await Assert.That(model.Settings.Performance.ResourceOrder).Contains("gpu-9").Because("dragging visible cards must not drop the saved position of a hidden resource");
        await Assert.That(model.Settings.Performance.ResourceOrder[0]).IsEqualTo("gpu-9");
        await Assert.That(model.Settings.Performance.ResourceOrder[1]).IsEqualTo("memory");
        await Assert.That(model.Settings.Performance.ResourceOrder[2]).IsEqualTo("cpu");
        await Assert.That(model.Ui.Peek().ResourceIndex).IsEqualTo(1);
    }

    [Test]
    public async Task PerformancePage_resource_drag_shifts_siblings_and_settles_without_overlap()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        host.RunFrames(20);

        List<Element> items = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That(items.Count).IsGreaterThanOrEqualTo(3);
        Rect first = items[0].GetBoundingClientRect();
        Rect second = items[1].GetBoundingClientRect();
        double x = first.Left + Math.Min(40f, first.Width / 2f);
        double startY = first.Top + first.Height / 2f;
        double endY = second.Top + second.Height + 4f;
        SendPointer(host, RawPointerEventType.Down, x, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, startY + 4, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, endY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(30);

        List<Element> shifted = host.FindAll(e => HasClass(e, "wt-res-item"));
        Rect secondDuringDrag = shifted[1].GetBoundingClientRect();
        await Assert.That(secondDuringDrag.Top).IsLessThan(second.Top - 20f).Because("sibling card slides up to make room while dragging");
        await Assert.That(shifted[0].GetBoundingClientRect().Top).IsGreaterThan(first.Top + 20f).Because("dragged card follows the pointer");

        SendPointer(host, RawPointerEventType.Up, x, endY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(40);
        await Assert.That(model.Settings.Performance.ResourceOrder[0]).IsEqualTo("memory");
        List<Element> settled = host.FindAll(e => HasClass(e, "wt-res-item"));
        for (int i = 0; i + 1 < settled.Count; i++)
        {
            Rect current = settled[i].GetBoundingClientRect();
            Rect next = settled[i + 1].GetBoundingClientRect();
            await Assert.That(current.Bottom).IsLessThanOrEqualTo(next.Top + 1f).Because("settle animation finishes without overlapping cards");
        }
    }

    [Test]
    public async Task PerformancePage_resource_drag_survives_snapshot_refresh_and_restores_card_style()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        List<Element> items = host.FindAll(e => HasClass(e, "wt-res-item"));
        Rect first = items[0].GetBoundingClientRect();
        Rect second = items[1].GetBoundingClientRect();
        double x = first.Left + Math.Min(40f, first.Width / 2f);
        double startY = first.Top + first.Height / 2f;
        double endY = second.Top + second.Height + 4f;
        SendPointer(host, RawPointerEventType.Down, x, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x, startY + 6, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);

        // Simulate the 1-second snapshot refresh that rebuilds the page mid-drag.
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        SendPointer(host, RawPointerEventType.Move, x, endY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(20);

        List<Element> duringRefresh = host.FindAll(e => HasClass(e, "wt-res-item"));
        await Assert.That((double)duringRefresh[0].GetBoundingClientRect().Top).IsGreaterThan(first.Top + 20d)
            .Because("dragged card still follows the pointer after a snapshot refresh");
        await Assert.That((double)duringRefresh[0].GetBoundingClientRect().Left).IsCloseTo(first.Left, 1.5)
            .Because("dragging only moves vertically and never shifts horizontally");
        await Assert.That((double)duringRefresh[1].GetBoundingClientRect().Top).IsLessThan(second.Top - 20d)
            .Because("sibling card keeps its shifted slot after a snapshot refresh");

        SendPointer(host, RawPointerEventType.Up, x, endY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(40);
        await Assert.That(model.Settings.Performance.ResourceOrder[0]).IsEqualTo("memory");
        List<Element> settled = host.FindAll(e => HasClass(e, "wt-res-item"));
        foreach (Element element in settled)
        {
            await Assert.That(HasClass(element, "dragging")).IsFalse().Because("drag class and lifted style reset after drop");
            await Assert.That(element.HasVisualOverride).IsFalse().Because("drag transform override is cleared after drop");
            await Assert.That(element.GetStyleOverride("transform")).IsNull();
            await Assert.That(element.GetStyleOverride("background")).IsNull().Because("lifted drag background returns to normal");
            await Assert.That(element.GetStyleOverride("box-shadow")).IsNull().Because("lifted drag shadow returns to normal");
        }

        for (int i = 0; i + 1 < settled.Count; i++)
        {
            await Assert.That(settled[i].GetBoundingClientRect().Bottom).IsLessThanOrEqualTo(settled[i + 1].GetBoundingClientRect().Top + 1f);
        }
    }

    [Test]
    public async Task Theme_applies_thin_scrollbars_and_switches_thumb_color_in_dark_mode()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);

        Element scroll = await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-pt-scroll")).HasSingleItem();
        await Assert.That(scroll.ComputedStyle).IsNotNull();
        await Assert.That(scroll.ComputedStyle!.ScrollbarWidth.ToString()).IsEqualTo("Thin");
        await Assert.That(scroll.ComputedStyle.ScrollbarColor.IsAuto).IsFalse();
        Color lightThumb = scroll.ComputedStyle.ScrollbarColor.Thumb.Value;

        page.Model!.UpdateSettings(s => s.Appearance.Theme = WinTask.Domain.AppTheme.Dark);
        host.RunFrames(20);
        scroll = await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-pt-scroll")).HasSingleItem();
        await Assert.That(scroll.ComputedStyle).IsNotNull();
        await Assert.That(scroll.ComputedStyle!.ScrollbarWidth.ToString()).IsEqualTo("Thin");
        await Assert.That(scroll.ComputedStyle.ScrollbarColor.IsAuto).IsFalse();
        Color darkThumb = scroll.ComputedStyle.ScrollbarColor.Thumb.Value;
        await Assert.That(darkThumb.Equals(lightThumb)).IsFalse();
        await Assert.That(darkThumb.Equals(Color.FromRgb(255, 255, 255))).IsFalse();
    }

    private sealed class TableHost : Component
    {
        private readonly ProcessTable _table;

        public TableHost(ProcessTable table) => _table = table;

        protected override string GlobalStyleSheet => ShellStyles.Css;

        protected override Node Build() => new Div
        {
            Class = "wt-app",
            Children = [_table],
        };
    }

    private sealed class DarkScrollHost : Component
    {
        private readonly ProcessViewRow[] _rows;

        public DarkScrollHost(ProcessViewRow[] rows) => _rows = rows;

        protected override string GlobalStyleSheet => ShellStyles.Css;

        protected override Node Build()
        {
            var app = new Div
            {
                Class = "wt-app",
                Children =
                [
                    new ProcessTable
                    {
                        Rows = _rows,
                        Columns = ProcessRow.DefaultColumns,
                        Selected = new HashSet<ProcessKey>(),
                        RowHeight = 32,
                        Dark = true,
                    },
                ],
            };
            app.Attributes["data-wt-dark"] = "true";
            return app;
        }
    }

    [Test]
    public async Task Dark_process_table_scrollbar_renders_dark_thumb_pixels()
    {
        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(1000);
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
        var host = new UiHost(new DarkScrollHost(view), 1240, 800);
        Element scroll = await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-pt-scroll")).HasSingleItem();
        scroll.ScrollController.JumpTo(0, 400);
        host.RunFrames(2);
        await Assert.That(scroll.ScrollController.OffsetY).IsGreaterThan(0);

        Rect scrollRect = scroll.GetBoundingClientRect();
        var backend = new SoftwareRenderBackend();
        using RenderTarget target = backend.CreateOffscreenTarget(new PixelSize(1240, 800), 1f);
        var options = new RenderOptions(Color.White, null, null, null, host.Pipeline.VisualSlots);
        target.Render(host.Pipeline.Frame, in options);
        byte[] pixels = new byte[1240 * 800 * 4];
        target.ReadPixels(new PixelRect(0, 0, 1240, 800), pixels, PixelFormat.Rgba8888);
        int thumbMaxChannel = 0;
        int right = (int)MathF.Floor(scrollRect.Right);
        int left = Math.Max(0, right - 10);
        int top = Math.Max(0, (int)MathF.Ceiling(scrollRect.Top));
        int bottom = Math.Min(800, (int)MathF.Floor(scrollRect.Bottom));
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int offset = (y * 1240 + x) * 4;
                thumbMaxChannel = Math.Max(thumbMaxChannel, Math.Max(pixels[offset], Math.Max(pixels[offset + 1], pixels[offset + 2])));
            }
        }

        await Assert.That(thumbMaxChannel).IsGreaterThan(50);
        await Assert.That(thumbMaxChannel).IsLessThan(180);
    }

    [Test]
    public async Task Titlebar_uses_icon_command_trigger_and_tabs_show_shortcut_tooltips()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);

        await Assert.That(host.FindAll(e => HasClass(e, "wt-cmd-trigger")).Count).IsEqualTo(0);
        Element titleRight = await Assert.That(host.FindAll(e => HasClass(e, "wt-title-right"))).HasSingleItem();
        List<Element> iconButtons = titleRight.Children.Where(e => HasClass(e, "wt-icon-btn")).ToList();
        await Assert.That(iconButtons.Count).IsEqualTo(4);
        Element command = iconButtons[0];
        await Assert.That(command.GetAttribute("aria-label")).IsEqualTo("打开命令面板");
        await Assert.That(command.Children.Any(e => HasClass(e, "wt-tip") && e.TextContent.Contains("Ctrl+K", StringComparison.Ordinal))).IsTrue();
        await Assert.That(iconButtons[1].GetAttribute("aria-label")).IsEqualTo("切换浅色 / 深色主题");

        Rect commandRect = command.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, commandRect.Left + commandRect.Width / 2, commandRect.Top + commandRect.Height / 2, PointerButtons.None, PointerButtons.None);
        host.RunFrames(3);
        Element commandTip = command.Children.First(e => HasClass(e, "wt-tip"));
        await Assert.That(commandTip.ComputedStyle?.Display.ToString()).IsNotEqualTo("None");

        List<Element> tabs = host.FindAll(e => HasClassToken(e, "wt-tab"));
        string[] expected = ["进程 (Ctrl+1)", "性能 (Ctrl+2)", "服务 (Ctrl+3)", "启动 (Ctrl+4)", "连接 (Ctrl+5)", "历史 (Ctrl+6)"];
        await Assert.That(tabs.Count).IsEqualTo(expected.Length);
        for (int i = 0; i < tabs.Count; i++)
        {
            Element tip = await Assert.That(tabs[i].Children.Where(e => HasClassToken(e, "wt-tip"))).HasSingleItem();
            await Assert.That(tip.TextContent).IsEqualTo(expected[i]);
            await Assert.That(tabs[i].GetAttribute("title")).IsEqualTo(expected[i]);
        }

        Rect perfRect = tabs[1].GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, perfRect.Left + perfRect.Width / 2, perfRect.Top + perfRect.Height / 2, PointerButtons.None, PointerButtons.None);
        host.RunFrames(3);
        Element perfTip = tabs[1].Children.First(e => HasClassToken(e, "wt-tip"));
        await Assert.That(perfTip.ComputedStyle?.Display.ToString()).IsNotEqualTo("None");
    }

    [Test]
    public async Task Process_header_hover_highlights_shows_tooltip_and_resize_draws_vertical_guide()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        page.Model!.ToggleColumn(ProcessColumnKey.Pid);
        host.RunFrames(20);

        Element pidHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.Contains("PID", StringComparison.Ordinal));
        Rect headerRect = pidHeader.GetBoundingClientRect();
        await Assert.That((double)headerRect.Height).IsGreaterThanOrEqualTo(54d).Because("process header matches Task Manager two-line column headers");
        Element headClip = await Assert.That(host.FindAll(e => HasClass(e, "wt-pt-head-clip"))).HasSingleItem();
        await Assert.That((double)headClip.GetBoundingClientRect().Height).IsGreaterThanOrEqualTo(54d);
        byte[] before = RenderFrame(host);
        SendPointer(host, RawPointerEventType.Move, headerRect.Left + 10, headerRect.Top + headerRect.Height / 2, PointerButtons.None, PointerButtons.None);
        host.RunFrames(4);
        byte[] after = RenderFrame(host);
        await Assert.That(CountPixelDiffs(before, after)).IsGreaterThan(100);

        Element tip = await Assert.That(host.FindAll(e => HasClass(e, "wt-head-tip") && e.TextContent == "进程 ID")).HasSingleItem();
        await Assert.That(tip.GetStyleOverride("display")).IsEqualTo("block");

        Element resizer = await Assert.That(pidHeader.Children.Where(e => HasClass(e, "wt-col-resizer"))).HasSingleItem();
        Rect resizerRect = resizer.GetBoundingClientRect();
        double startX = resizerRect.Left + resizerRect.Width / 2;
        double y = resizerRect.Top + resizerRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, startX, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Move, startX + 20, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(3);
        Element guide = await Assert.That(host.FindAll(e => HasClass(e, "wt-col-resize-guide"))).HasSingleItem();
        await Assert.That(guide.GetStyleOverride("display")).IsEqualTo("block");
        string? left = guide.GetStyleOverride("left");
        await Assert.That(left).IsNotNull();

        SendPointer(host, RawPointerEventType.Up, startX + 20, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(3);
        guide = await Assert.That(host.FindAll(e => HasClass(e, "wt-col-resize-guide"))).HasSingleItem();
        await Assert.That(guide.GetStyleOverride("display")).IsNotEqualTo("block");
    }

    [Test]
    public async Task Performance_chart_hover_renders_crosshair_and_value_tooltip()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        page.Model!.SelectResource(1);
        host.RunFrames(20);

        Element overlay = await Assert.That(host.FindAll(e => HasClass(e, "wt-chart-overlay"))).HasSingleItem();
        Rect rect = overlay.GetBoundingClientRect();
        byte[] before = RenderFrame(host);
        SendPointer(host, RawPointerEventType.Move, rect.Left + rect.Width * 0.5, rect.Top + rect.Height * 0.5, PointerButtons.None, PointerButtons.None);
        host.RunFrames(4);
        byte[] after = RenderFrame(host);
        await Assert.That(CountPixelDiffs(before, after)).IsGreaterThan(200);
    }

    [Test]
    public async Task Performance_sidebar_cards_scale_with_window_and_sidebar_resize()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        AddGpus(model, 1);
        host.RunFrames(20);

        Element Sidebar() => host.FindAll(e => HasClassToken(e, "wt-perf-side")).Single();
        List<Element> Items() => host.FindAll(e => HasClassToken(e, "wt-res-item"));
        Element ChartOf(Element item) => item.Children.First(e => HasClassToken(e, "wt-res-chart"));
        Element TextOf(Element item) => item.Children.First(e => HasClassToken(e, "wt-res-text"));

        List<Element> initialItems = Items();
        await Assert.That(initialItems.Count).IsEqualTo(6);
        Element sidebar = Sidebar();
        Rect sidebarRect = sidebar.GetBoundingClientRect();
        Element first = initialItems[0];
        Element firstChart = ChartOf(first);
        Element firstText = TextOf(first);
        Rect beforeCard = first.GetBoundingClientRect();
        Rect beforeChart = firstChart.GetBoundingClientRect();
        Rect beforeText = firstText.GetBoundingClientRect();
        await Assert.That(sidebarRect.Width).IsCloseTo(300f, 1.5f);
        await Assert.That(beforeCard.Height).IsCloseTo(64f, 0.6f);
        await Assert.That(beforeCard.Top).IsGreaterThanOrEqualTo(sidebarRect.Top - 1f);
        await Assert.That(beforeCard.Bottom).IsLessThanOrEqualTo(sidebarRect.Bottom + 1f);
        await Assert.That(beforeText.Right).IsLessThanOrEqualTo(sidebarRect.Right + 1f);
        await Assert.That(beforeChart.Right).IsLessThanOrEqualTo(beforeText.Left + 1f).Because("mini chart stays left of its text at the default size");
        foreach (Element item in initialItems)
        {
            Rect rect = item.GetBoundingClientRect();
            await Assert.That(Math.Abs(rect.Height - beforeCard.Height)).IsLessThanOrEqualTo(0.6f).Because("all sidebar cards share one fixed height rhythm");
        }

        // Viewport resize alone (no page rebuild) shrinks the frames continuously and keeps them inside the rail.
        host.Resize(960, 600);
        host.RunFrames(20);
        List<Element> resizedItems = Items();
        await Assert.That(resizedItems.Count).IsEqualTo(initialItems.Count);
        await Assert.That(ReferenceEquals(first, resizedItems[0])).IsTrue().Because("window resize only relayouts the existing cards instead of rebuilding them");
        Rect afterCard = resizedItems[0].GetBoundingClientRect();
        Rect afterChart = ChartOf(resizedItems[0]).GetBoundingClientRect();
        Rect afterText = TextOf(resizedItems[0]).GetBoundingClientRect();
        await Assert.That(afterCard.Height).IsCloseTo(beforeCard.Height, 0.6f).Because("sidebar cards keep a fixed height instead of drifting while the window resizes");
        await Assert.That(afterChart.Height).IsLessThanOrEqualTo(afterCard.Height - 11f);
        await Assert.That(afterText.Right).IsLessThanOrEqualTo(afterCard.Right + 1f);
        Rect smallSidebar = Sidebar().GetBoundingClientRect();
        Rect smallPerf = host.FindAll(e => HasClassToken(e, "wt-perf")).Single().GetBoundingClientRect();
        await Assert.That(smallSidebar.Left).IsCloseTo(smallPerf.Left + 16f, 0.6f).Because("compact-height window keeps the sidebar pinned to the left rail inset instead of drifting");
        foreach (Element item in resizedItems)
        {
            Rect rect = item.GetBoundingClientRect();
            await Assert.That(rect.Bottom).IsLessThanOrEqualTo(smallSidebar.Bottom + 1f).Because("all cards fit inside the sidebar at 960x600");
            await Assert.That(rect.Top).IsGreaterThanOrEqualTo(smallSidebar.Top - 1f);
            await Assert.That(Math.Abs(rect.Height - afterCard.Height)).IsLessThanOrEqualTo(1.5f);
        }

        // Sidebar drag resize scales the chart box and flexible text column instead of clipping a fixed 310 px card.
        host.Resize(1240, 800);
        host.RunFrames(20);
        model.SetPerformanceSidebarWidth(PerformanceSettings.MinSidebarWidth);
        host.RunFrames(20);
        Element sidebarMin = Sidebar();
        Rect sidebarMinRect = sidebarMin.GetBoundingClientRect();
        Element minItem = Items()[0];
        Rect minCard = minItem.GetBoundingClientRect();
        Rect minChart = ChartOf(minItem).GetBoundingClientRect();
        Rect minText = TextOf(minItem).GetBoundingClientRect();
        await Assert.That(sidebarMinRect.Width).IsCloseTo((float)PerformanceSettings.MinSidebarWidth, 1.5f);
        await Assert.That(minCard.Right).IsLessThanOrEqualTo(sidebarMinRect.Right + 1f).Because("sidebar cards no longer overflow the rail when dragged narrow");
        await Assert.That(minChart.Width).IsLessThan(beforeChart.Width - 5f).Because("mini chart boxes scale down with sidebar width");
        await Assert.That(minText.Width).IsLessThan(beforeText.Width - 5f).Because("the text column flexes with sidebar width");
        await Assert.That(minText.Left).IsGreaterThanOrEqualTo(minChart.Right - 1f);
        await Assert.That(minText.Right).IsLessThanOrEqualTo(minCard.Right + 1f);

        model.SetPerformanceSidebarWidth(PerformanceSettings.MaxSidebarWidth);
        host.RunFrames(20);
        Element maxItem = Items()[0];
        Rect maxCard = maxItem.GetBoundingClientRect();
        Rect maxChart = ChartOf(maxItem).GetBoundingClientRect();
        Rect maxText = TextOf(maxItem).GetBoundingClientRect();
        await Assert.That(maxCard.Width).IsCloseTo((float)PerformanceSettings.MaxSidebarWidth, 1.5f);
        await Assert.That(maxChart.Width).IsGreaterThan(minChart.Width + 5f);
        await Assert.That(maxText.Width).IsGreaterThan(minText.Width + 5f);
        await Assert.That(maxText.Right).IsLessThanOrEqualTo(Sidebar().GetBoundingClientRect().Right + 1f);

        // Many resources keep a fixed 64 px card height and scroll vertically inside the anchored rail.
        host.Resize(960, 600);
        model.SetPerformanceSidebarWidth(null);
        AddGpus(model, 4);
        host.RunFrames(20);
        List<Element> crowded = Items();
        await Assert.That(crowded.Count).IsEqualTo(9);
        Rect crowdedSidebar = Sidebar().GetBoundingClientRect();
        Element crowdedList = Sidebar().Children.First(child => HasClassToken(child, "wt-res-list"));
        Rect crowdedListRect = crowdedList.GetBoundingClientRect();
        await Assert.That((double)crowdedList.ScrollController.MaxOffset.X).IsEqualTo(0d);
        await Assert.That((double)crowdedList.ScrollController.MaxOffset.Y).IsGreaterThan(0d).Because("overflowing left cards scroll vertically instead of compressing or drifting");
        await Assert.That(crowded[0].GetBoundingClientRect().Left).IsCloseTo(afterCard.Left, 0.6f).Because("overflowing cards keep the same horizontal anchor");
        await Assert.That(crowded[0].GetBoundingClientRect().Width).IsCloseTo(afterCard.Width, 0.6f).Because("reserved stable scrollbar gutter prevents card width drift when overflow appears");
        double crowdedFirstHeight = crowded[0].GetBoundingClientRect().Height;
        await Assert.That(crowdedFirstHeight).IsCloseTo(beforeCard.Height, 0.6f).Because("nine resource cards keep the fixed card height instead of compressing");
        foreach (Element item in crowded)
        {
            Rect rect = item.GetBoundingClientRect();
            await Assert.That(rect.Left).IsGreaterThanOrEqualTo(crowdedSidebar.Left - 1f);
            await Assert.That(rect.Right).IsLessThanOrEqualTo(crowdedSidebar.Right + 1f);
            await Assert.That(Math.Abs(rect.Height - crowdedFirstHeight)).IsLessThanOrEqualTo(1.5f);
            await Assert.That(rect.Width).IsCloseTo(afterCard.Width, 0.6f);
            Element chart = ChartOf(item);
            Element text = TextOf(item);
            Rect chartRect = chart.GetBoundingClientRect();
            Rect textRect = text.GetBoundingClientRect();
            await Assert.That(chartRect.Height).IsGreaterThanOrEqualTo(36f).Because("mini charts keep a readable height at 960x600 with nine resources");
            await Assert.That(chartRect.Left).IsGreaterThanOrEqualTo(rect.Left - 0.5f);
            await Assert.That(chartRect.Right).IsLessThanOrEqualTo(textRect.Left + 0.5f).Because("mini chart never overlaps its text column");
            await Assert.That(textRect.Right).IsLessThanOrEqualTo(rect.Right + 0.5f);
            await Assert.That(textRect.Top).IsGreaterThanOrEqualTo(rect.Top - 0.5f);
            await Assert.That(textRect.Bottom).IsLessThanOrEqualTo(rect.Bottom + 0.5f).Because("text column stays inside its fixed-height card");
        }

        await Assert.That(crowded[0].GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(crowdedListRect.Top - 1f);
        await Assert.That(crowded[^1].GetBoundingClientRect().Bottom).IsGreaterThan(crowdedListRect.Bottom + 1f).Because("overflowing cards extend below the rail and remain reachable by vertical scrolling");
        crowdedList.ScrollController.JumpTo(0, crowdedList.ScrollController.MaxOffset.Y);
        host.RunFrames(20);
        Rect lastAfterScroll = crowded[^1].GetBoundingClientRect();
        await Assert.That(lastAfterScroll.Bottom).IsLessThanOrEqualTo(crowdedListRect.Bottom + 1f).Because("the last overflowing card is fully visible after scrolling the left rail");
        await Assert.That(lastAfterScroll.Top).IsGreaterThanOrEqualTo(crowdedListRect.Top - 1f);
        Rect scrolledSidebar = Sidebar().GetBoundingClientRect();
        await Assert.That(scrolledSidebar.Left).IsCloseTo(crowdedSidebar.Left, 0.6f).Because("scrolling the left rail never moves the rail itself");
        await Assert.That(scrolledSidebar.Top).IsCloseTo(crowdedSidebar.Top, 0.6f);

        // Many GPU entries overflow the rail and become scrollable instead of being clipped or squashed.
        host.Resize(1240, 800);
        model.SetPerformanceSidebarWidth(null);
        AddGpus(model, 30);
        host.RunFrames(20);
        List<Element> many = Items();
        await Assert.That(many.Count).IsGreaterThan(30);
        Element resourceList = Sidebar().Children.First(child => HasClassToken(child, "wt-res-list"));
        Rect manyListRect = resourceList.GetBoundingClientRect();
        await Assert.That(many[0].GetBoundingClientRect().Top).IsGreaterThanOrEqualTo(manyListRect.Top - 1f);
        await Assert.That(many[^1].GetBoundingClientRect().Bottom).IsGreaterThan(manyListRect.Bottom + 1f).Because("overflowing resource cards extend below the rail and are reachable by scrolling");
        await Assert.That(many[0].GetBoundingClientRect().Height).IsCloseTo(64f, 0.6f);

        string css = ShellStyles.Css;
        await Assert.That(css).Contains("flex: 0 0 auto; height: 64px; min-height: 64px; max-height: 64px;");
        await Assert.That(css).Contains("flex: 0 0 30%; width: 30%; min-width: 64px; max-width: 104px; align-self: stretch; max-height: 56px; margin: auto 0;");
        await Assert.That(css).Contains("padding: 2px 0; box-sizing: border-box; border-radius: 6px;");
        await Assert.That(css).Contains(".wt-page-performance .wt-perf {");
        await Assert.That(css).Contains("--wt-perf-side-w: 300px;");
        await Assert.That(css).Contains("max-width: calc(100% - 528px);");
        await Assert.That(css).Contains("align-content: flex-start; gap: 4px; padding: 0; scrollbar-gutter: stable;").Because("the left rail reserves a stable scrollbar gutter to avoid width drift");
        await Assert.That(css).Contains(".wt-page-performance .wt-res-text { flex: 1 1 auto; width: auto; min-width: 0; min-height: 0; overflow: hidden;");
        await Assert.That(css).Contains(".wt-app .wt-page-performance .wt-res-name { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; overflow-wrap: normal; }");
        await Assert.That(css).Contains(".wt-splitter {");
        await Assert.That(css).Contains(".wt-splitter-line { width: 1px; height: 100%; border-radius: 2px; background: var(--wt-splitter-active, transparent); }");
    }

    [Test]
    public async Task Performance_sidebar_mini_charts_bleed_to_side_edges_without_clipping_vertically()
    {
        AppRuntime runtime = CreateRuntime();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        for (int i = 0; i < 12; i++)
        {
            await runtime.Sampler.SampleOnceAsync();
            page.RefreshNow();
            host.RunFrames(3);
        }

        host.RunFrames(20);
        Element item = host.FindAll(e => HasClassToken(e, "wt-res-item")).First();
        Element chart = item.Children.First(e => HasClassToken(e, "wt-res-chart"));
        Rect rect = chart.GetBoundingClientRect();
        byte[] pixels = RenderFrame(host);
        int minX = int.MaxValue;
        int maxX = -1;
        int minY = int.MaxValue;
        int maxY = -1;
        int top = (int)MathF.Ceiling(rect.Top);
        int bottom = (int)MathF.Floor(rect.Bottom);
        int left = (int)MathF.Ceiling(rect.Left);
        int right = (int)MathF.Floor(rect.Right) - 1;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int offset = ((y * 1240) + x) * 4;
                byte r = pixels[offset];
                byte g = pixels[offset + 1];
                byte b = pixels[offset + 2];
                if (b > 150 && b > r + 45 && g > r + 20)
                {
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        await Assert.That(maxX).IsGreaterThan(left).Because("the sidebar CPU sparkline renders inside its rectangle");
        float leftGap = minX - rect.Left;
        float rightGap = rect.Right - 1 - maxX;
        float topGap = minY - rect.Top;
        float bottomGap = rect.Bottom - 1 - maxY;
        await Assert.That(leftGap).IsLessThanOrEqualTo(1.5f).Because("sidebar mini charts bleed from the left edge so the curve appears to flow in from outside the tile");
        await Assert.That(rightGap).IsLessThanOrEqualTo(1.5f).Because("sidebar mini charts flow into the right edge with no inner gutter");
        await Assert.That(topGap).IsGreaterThanOrEqualTo(2.5f).Because("mini chart strokes never touch the rounded top edge");
        await Assert.That(bottomGap).IsGreaterThanOrEqualTo(2.5f).Because("mini chart strokes never touch the rounded bottom edge");
    }

    [Test]
    public async Task Performance_sidebar_mini_chart_endpoint_scales_with_value_and_stays_joined_to_line()
    {
        Charts.EndpointMarkerStyle zero = Charts.EndpointStyleForRatio(0, "#3b82f6");
        Charts.EndpointMarkerStyle half = Charts.EndpointStyleForRatio(0.5, "#3b82f6");
        Charts.EndpointMarkerStyle full = Charts.EndpointStyleForRatio(1, "#3b82f6");
        await Assert.That(half.OuterRadius).IsGreaterThan(zero.OuterRadius).Because("higher current value grows the endpoint halo");
        await Assert.That(full.OuterRadius).IsGreaterThan(half.OuterRadius).Because("growth stays monotonic toward 100%");
        await Assert.That(full.InnerRadius).IsGreaterThan(zero.InnerRadius).Because("the solid core also grows with the value");
        await Assert.That(full.HaloOpacity).IsGreaterThan(half.HaloOpacity).Because("higher current value makes the halo brighter");
        await Assert.That(RgbSum(full.CoreColor)).IsLessThan(RgbSum(zero.CoreColor)).Because("the core color deepens as the current value rises");
        await Assert.That(full.OuterRadius).IsLessThanOrEqualTo(3.4f).Because("the largest marker still fits the mini chart's vertical padding without moving off the line end");

        const int width = 88;
        const int height = 50;
        double?[] lowSeries = Enumerable.Repeat<double?>(20, 60).ToArray();
        double?[] highSeries = Enumerable.Repeat<double?>(90, 60).ToArray();
        string lowMarkup = Charts.MiniChartMarkup(lowSeries, null, 100, "#3b82f6", null, width, height, false);
        string highMarkup = Charts.MiniChartMarkup(highSeries, null, 100, "#3b82f6", null, width, height, false);
        List<Marker> lowMarkers = ReadMarkers(lowMarkup);
        List<Marker> highMarkers = ReadMarkers(highMarkup);
        await Assert.That(lowMarkers.Count).IsEqualTo(2).Because("each mini chart draws an outer halo and a solid core");
        await Assert.That(highMarkers.Count).IsEqualTo(2);
        await Assert.That(highMarkers[0].Radius).IsGreaterThan(lowMarkers[0].Radius).Because("the rendered endpoint grows with the current value");
        await Assert.That(highMarkers[0].Opacity).IsGreaterThan(lowMarkers[0].Opacity).Because("the rendered halo brightens with the current value");
        await Assert.That(RgbSum(highMarkers[1].Fill)).IsLessThan(RgbSum(lowMarkers[1].Fill)).Because("the rendered core deepens with the current value");

        foreach (string markup in new[] { lowMarkup, highMarkup })
        {
            List<Marker> markers = ReadMarkers(markup);
            (double X, double Y) lineEnd = ReadLineEndpoints(markup).Single();
            await Assert.That(markers[0].X).IsEqualTo(lineEnd.X).Because("the halo center shares the line endpoint");
            await Assert.That(markers[0].Y).IsEqualTo(lineEnd.Y).Because("the halo never detaches vertically from the line");
            await Assert.That(markers[1].X).IsEqualTo(lineEnd.X).Because("the solid core shares the line endpoint");
            await Assert.That(markers[1].Y).IsEqualTo(lineEnd.Y);
            await Assert.That(lineEnd.X + markers[0].Radius).IsBetween(width - 0.02, width + 0.02).Because("the line and its endpoint dot hug the right edge together");
        }

        double?[] receive = Enumerable.Repeat<double?>(30, 60).ToArray();
        double?[] send = Enumerable.Repeat<double?>(80, 60).ToArray();
        string dualMarkup = Charts.MiniChartMarkup(receive, send, 100, "#3b82f6", "#f59e0b", width, height, false);
        List<(double X, double Y)> endpoints = ReadLineEndpoints(dualMarkup);
        List<Marker> dualMarkers = ReadMarkers(dualMarkup);
        await Assert.That(endpoints.Count).IsEqualTo(2).Because("network mini charts draw both receive and send series");
        await Assert.That(dualMarkers.Count).IsEqualTo(4).Because("each series owns its own integrated endpoint marker");
        for (int i = 0; i < endpoints.Count; i++)
        {
            Marker outer = dualMarkers[i * 2];
            Marker inner = dualMarkers[(i * 2) + 1];
            await Assert.That(outer.X).IsEqualTo(endpoints[i].X).Because("each line ends at its own halo center");
            await Assert.That(outer.Y).IsEqualTo(endpoints[i].Y);
            await Assert.That(inner.X).IsEqualTo(endpoints[i].X).Because("each line ends at its own core center");
            await Assert.That(inner.Y).IsEqualTo(endpoints[i].Y);
            await Assert.That(endpoints[i].X + outer.Radius).IsBetween(width - 0.02, width + 0.02).Because("both network series endpoints touch the right edge with their line");
        }

        await Assert.That(dualMarkers[0].Radius).IsGreaterThan(dualMarkers[2].Radius).Because("send at 80% is visibly larger than receive at 30%");
    }

    private readonly record struct Marker(double X, double Y, double Radius, double Opacity, string Fill);

    private static List<Marker> ReadMarkers(string markup)
    {
        return XDocument.Parse(markup).Descendants()
            .Where(e => e.Name.LocalName == "circle")
            .Select(e => new Marker(
                double.Parse(e.Attribute("cx")!.Value, CultureInfo.InvariantCulture),
                double.Parse(e.Attribute("cy")!.Value, CultureInfo.InvariantCulture),
                double.Parse(e.Attribute("r")!.Value, CultureInfo.InvariantCulture),
                double.Parse(e.Attribute("fill-opacity")?.Value ?? "1", CultureInfo.InvariantCulture),
                e.Attribute("fill")!.Value))
            .ToList();
    }

    private static List<(double X, double Y)> ReadLineEndpoints(string markup)
    {
        var results = new List<(double X, double Y)>();
        foreach (XElement line in XDocument.Parse(markup).Descendants().Where(e => e.Name.LocalName == "polyline"))
        {
            string[] points = line.Attribute("points")!.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] last = points[^1].Split(',');
            results.Add((
                double.Parse(last[0], CultureInfo.InvariantCulture),
                double.Parse(last[1], CultureInfo.InvariantCulture)));
        }

        return results;
    }

    private static int RgbSum(string color)
    {
        if (color.Length != 7 || color[0] != '#')
        {
            return int.MaxValue;
        }

        return int.Parse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            + int.Parse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            + int.Parse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    [Test]
    public async Task Performance_sidebar_charts_stay_unclipped_at_minimum_window_with_extreme_values()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 960, 600);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        InjectPeripheralMetrics(model);
        AddGpus(model, 4);
        host.RunFrames(20);

        List<Element> items = host.FindAll(e => HasClassToken(e, "wt-res-item"));
        await Assert.That(items.Count).IsEqualTo(9).Because("the minimum window exercises the full nine-resource rail");
        Element cpuItem = items[0];
        Element cpuChart = await Assert.That(cpuItem.Children.Where(e => HasClassToken(e, "wt-res-chart"))).HasSingleItem();
        Rect chartRect = cpuChart.GetBoundingClientRect();
        await Assert.That(chartRect.Height).IsGreaterThanOrEqualTo(36f).Because("charts keep a readable height in the compressed nine-resource rail");
        await Assert.That(chartRect.Width).IsGreaterThanOrEqualTo(64f);

        SnapshotView snapshot = model.Snapshot.Peek();
        int HaloCount(int x0, int y0, int x1, int y1)
        {
            byte[] pixels = RenderFrame(host, 960, 600);
            int count = 0;
            int left = Math.Max(0, x0);
            int top = Math.Max(0, y0);
            int right = Math.Min(959, x1);
            int bottom = Math.Min(599, y1);
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    int offset = ((y * 960) + x) * 4;
                    byte r = pixels[offset];
                    byte g = pixels[offset + 1];
                    byte b = pixels[offset + 2];
                    if (b > 150 && b > r + 45 && g > r + 20 && b > g + 20)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        Rect VisibleChartRect()
        {
            Element current = host.FindAll(e => HasClassToken(e, "wt-res-item")).First()
                .Children.First(e => HasClassToken(e, "wt-res-chart"));
            return current.GetBoundingClientRect();
        }

        // Drive CPU to 100% so the stroke and endpoint dot sit at the chart's top bound.
        SystemMetrics highSystem = snapshot.System with
        {
            Cpu = snapshot.System.Cpu with { TotalPercent = MetricValue<double>.Valid(100, MetricSource.Win32) },
        };
        for (int i = 0; i < 24; i++)
        {
            model.History.Append(highSystem);
        }

        model.Snapshot.Value = snapshot with { System = highSystem };
        model.UpdateUi(ui => ui with { SettingsRevision = ui.SettingsRevision + 1 });
        host.RunFrames(20);
        Rect highRect = VisibleChartRect();
        int highBorderLeft = (int)MathF.Ceiling(highRect.Left);
        int highBorderTop = (int)MathF.Ceiling(highRect.Top);
        int highBorderRight = (int)MathF.Floor(highRect.Right) - 1;
        int highBorderBottom = (int)MathF.Floor(highRect.Bottom) - 1;
        await Assert.That(HaloCount(highBorderLeft, highBorderTop, highBorderRight, highBorderTop + 1)).IsEqualTo(0).Because("100% CPU stroke never clips against the tile's top border");
        await Assert.That(HaloCount(highBorderLeft + 2, highBorderTop, highBorderRight - 2, highBorderTop + 5)).IsGreaterThan(0).Because("100% CPU stroke stays close to the top edge rather than floating in the middle");
        await Assert.That(HaloCount(highBorderLeft, highBorderTop + 4, highBorderRight, highBorderBottom)).IsGreaterThan(20).Because("the 100% CPU sparkline remains visible inside the padded tile");
        await Assert.That(HaloCount(highBorderLeft, highBorderTop + 2, highBorderLeft, highBorderBottom)).IsGreaterThan(0).Because("the 100% CPU stroke touches the left edge as a bleed");
        await Assert.That(HaloCount(highBorderRight, highBorderTop + 2, highBorderRight, highBorderBottom)).IsGreaterThan(0).Because("the 100% CPU stroke reaches the right edge");

        // Drive CPU to 0% so the baseline and endpoint dot sit at the chart's bottom bound.
        SnapshotView highSnapshot = model.Snapshot.Peek();
        SystemMetrics lowSystem = highSnapshot.System with
        {
            Cpu = highSnapshot.System.Cpu with { TotalPercent = MetricValue<double>.Valid(0, MetricSource.Win32) },
        };
        for (int i = 0; i < 60; i++)
        {
            model.History.Append(lowSystem);
        }

        model.Snapshot.Value = highSnapshot with { System = lowSystem };
        model.UpdateUi(ui => ui with { SettingsRevision = ui.SettingsRevision + 1 });
        host.RunFrames(20);
        Rect lowRect = VisibleChartRect();
        int lowLeft = (int)MathF.Ceiling(lowRect.Left);
        int lowTop = (int)MathF.Ceiling(lowRect.Top);
        int lowRight = (int)MathF.Floor(lowRect.Right) - 1;
        int lowBottom = (int)MathF.Floor(lowRect.Bottom) - 1;
        await Assert.That(HaloCount(lowLeft, lowBottom - 1, lowRight, lowBottom)).IsEqualTo(0).Because("0% CPU baseline never clips against the tile's bottom border");
        await Assert.That(HaloCount(lowLeft + 2, lowBottom - 5, lowRight - 2, lowBottom)).IsGreaterThan(0).Because("0% CPU baseline stays close to the bottom edge rather than floating in the middle");
        await Assert.That(HaloCount(lowLeft, lowTop, lowRight, lowBottom - 4)).IsGreaterThan(20).Because("the 0% CPU baseline remains visible above the tile's padded bottom border");
        await Assert.That(HaloCount(lowLeft, lowTop, lowLeft, lowBottom - 2)).IsGreaterThan(0).Because("the 0% CPU baseline bleeds from the left edge");
        await Assert.That(HaloCount(lowRight, lowTop, lowRight, lowBottom - 2)).IsGreaterThan(0).Because("the 0% CPU baseline reaches the right edge");
    }

    private static void AddGpus(AppModel model, int count)
    {
        SnapshotView snapshot = model.Snapshot.Peek();
        var gpus = new List<GpuAdapterMetrics>();
        for (int i = 0; i < count; i++)
        {
            gpus.Add(new GpuAdapterMetrics
            {
                Index = i,
                Name = "Test GPU " + i.ToString(CultureInfo.InvariantCulture),
                BusiestEngine = "3D",
                UtilizationPercent = MetricValue<double>.Valid(25 + i, MetricSource.Pdh),
                DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
                DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024, MetricSource.Pdh),
                SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
                SharedMemoryUsedBytes = MetricValue<double>.Valid(512L * 1024 * 1024, MetricSource.Pdh),
            });
        }

        SystemMetrics system = snapshot.System with { Gpus = gpus };
        model.Snapshot.Value = snapshot with { System = system };
        model.History.Append(system);
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
    }

    [Test]
    public async Task Management_table_rows_have_no_internal_border_lines()
    {
        var store = new FakeServiceStore();
        store.Items.Add(new ServiceInfo("Spooler", "Print Spooler", "打印后台处理服务", ServiceState.Running, ServiceStartType.Automatic, false, 120, "LocalSystem", @"C:\Windows\System32\spoolsv.exe", "打印", [], [], true, true));
        store.Items.Add(new ServiceInfo("TestSvc", "测试服务", "测试描述", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", @"C:\test.exe", "测试", [], [], true, false));
        AppRuntime runtime = CreateRuntime(services: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);

        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(rows.Count).IsGreaterThanOrEqualTo(2);
        foreach (Element row in rows)
        {
            await Assert.That(row.ComputedStyle).IsNotNull();
            await Assert.That(row.ComputedStyle!.BorderTopWidth).IsEqualTo(0f);
            await Assert.That(row.ComputedStyle!.BorderBottomWidth).IsEqualTo(0f);
        }
    }

    [Test]
    public async Task Shell_titlebar_uses_window_regions_and_single_process_search()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();

        Element titlebar = await Assert.That(host.FindAll(e => HasClass(e, "wt-titlebar"))).HasSingleItem();
        await Assert.That(titlebar.GetAttribute("data-window-region")).IsNull();
        await Assert.That(host.FindAll(e => HasClass(e, "wt-resize")).Count).IsEqualTo(8);

        List<Element> buttons = host.FindAll(e => HasClass(e, "wt-win-btn"));
        await Assert.That(buttons.Count).IsEqualTo(3);
        string[] regions = buttons.Select(b => b.GetAttribute("data-window-region") ?? string.Empty).OrderBy(r => r, StringComparer.Ordinal).ToArray();
        await Assert.That(string.Join(",", regions)).IsEqualTo("close,maximize,minimize");

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("命令面板");
        await Assert.That(text).DoesNotContain("搜索或运行命令");
        await Assert.That(host.FindAll(e => e.GetAttribute("class") == "wt-search").Count).IsEqualTo(1);

        Element versionPill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(versionPill.TextContent).IsEqualTo(runtime.Version);
        await Assert.That(versionPill.GetBoundingClientRect().Width).IsGreaterThan(10f);
        await Assert.That(versionPill.GetBoundingClientRect().Right).IsLessThan(titlebar.GetBoundingClientRect().Right);
        await Assert.That(ShellStyles.Css).DoesNotContain(".wt-version-pill { display: none; }");
        host.Resize(960, 600);
        host.RunFrames(12);
        Element narrowVersionPill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(narrowVersionPill.TextContent).IsEqualTo(runtime.Version);
        await Assert.That(narrowVersionPill.GetBoundingClientRect().Width).IsGreaterThan(10f).Because("the version badge stays visible at the minimum window width");
        await Assert.That(narrowVersionPill.GetBoundingClientRect().Right).IsLessThan(host.FindAll(e => HasClassToken(e, "wt-titlebar")).Single().GetBoundingClientRect().Right);
    }

    [Test]
    public async Task Version_pill_background_blends_with_titlebar_and_deepens_when_update_available()
    {
        const string releaseUrl = "https://github.com/yuebo119/WinTask/releases/tag/v0.2.0";
        var fake = new FakeUpdateCoordinator
        {
            CheckResult = new UpdateCheckResult(
                UpdateCheckState.UpdateAvailable,
                "发现新版本 v0.2.0",
                "0.2.0",
                new UpdateRelease(
                    "0.2.0",
                    "v0.2.0",
                    releaseUrl,
                    "https://github.com/yuebo119/WinTask/releases/download/v0.2.0/WinTask.exe",
                    new string('a', 64),
                    17_800_000,
                    "notes")),
        };
        AppRuntime runtime = CreateRuntime(updates: fake);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        await Assert.That(ShellStyles.Css).Contains("--wt-version-bg: #f4f4f5;").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("--wt-version-update-bg: #e8e8ea;").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("--wt-version-bg: #212123;").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("--wt-version-update-bg: #19191b;").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("background: var(--wt-version-bg);").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("background: var(--wt-version-update-bg);").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-version-pill.is-ready { color: var(--wt-primary); }").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).DoesNotContain(".wt-version-pill.is-ready { color: var(--wt-primary-fg); background: var(--wt-primary); }").WithComparison(StringComparison.Ordinal);

        Element titlebar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-titlebar"))).HasSingleItem();
        Element pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        Rect pillRect = pill.GetBoundingClientRect();
        Rect titleRect = titlebar.GetBoundingClientRect();
        byte[] normalPixels = RenderFrame(host);
        (byte R, byte G, byte B) Sample(byte[] pixels, float x, float y)
        {
            int ix = (int)MathF.Round(x);
            int iy = (int)MathF.Round(y);
            int offset = ((iy * 1240) + ix) * 4;
            return (pixels[offset], pixels[offset + 1], pixels[offset + 2]);
        }

        (byte R, byte G, byte B) titleBg = Sample(normalPixels, pillRect.Left + (pillRect.Width * 0.5f), titleRect.Top + 4f);
        (byte R, byte G, byte B) normalBg = Sample(normalPixels, pillRect.Left + 3f, pillRect.Top + (pillRect.Height * 0.5f));
        await Assert.That((int)normalBg.R - titleBg.R).IsBetween(0, 8).Because("resting version pill background is a light tone that blends into the titlebar");
        await Assert.That(Math.Abs((int)normalBg.G - titleBg.G)).IsLessThanOrEqualTo(8);
        await Assert.That(Math.Abs((int)normalBg.B - titleBg.B)).IsLessThanOrEqualTo(8);

        await model.CheckForUpdatesOnStartupAsync();
        host.RunFrames(20);
        pill = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-version-pill"))).HasSingleItem();
        await Assert.That(HasClassToken(pill, "is-available")).IsTrue();
        pillRect = pill.GetBoundingClientRect();
        byte[] updatePixels = RenderFrame(host);
        (byte R, byte G, byte B) updateBg = Sample(updatePixels, pillRect.Left + 3f, pillRect.Top + (pillRect.Height * 0.5f));
        await Assert.That((int)normalBg.R - updateBg.R).IsBetween(4, 20).Because("available update state deepens the neutral background slightly instead of using a saturated fill");
        await Assert.That((int)normalBg.G - updateBg.G).IsBetween(4, 20);
        await Assert.That((int)normalBg.B - updateBg.B).IsBetween(4, 20);
    }

    [Test]
    public async Task Status_bar_keeps_shortcuts_away_from_far_right_and_orders_privilege_and_counts()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        (AppPage Page, int RightChildren)[] pages =
        [
            (AppPage.Processes, 2),
            (AppPage.Performance, 2),
            (AppPage.Services, 3),
            (AppPage.Startup, 2),
            (AppPage.Connections, 2),
            (AppPage.History, 1),
        ];
        foreach ((AppPage target, int expectedRightChildren) in pages)
        {
            model.SetPage(target);
            host.RunFrames(20);
            Element statusbar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-statusbar"))).HasSingleItem();
            List<Element> groups = host.FindAll(e => HasClassToken(e, "wt-status-group"));
            await Assert.That(groups.Count).IsEqualTo(2);
            Element left = groups[0];
            Element right = groups[1];
            await Assert.That(left.Children.Any(child => child.TextContent.Contains("标准权限", StringComparison.Ordinal))).IsFalse()
                .Because($"{target}: the privilege badge is no longer part of the left status group");
            await Assert.That(left.Children.Any(child => child.TextContent.Contains("管理员", StringComparison.Ordinal))).IsFalse()
                .Because($"{target}: no privilege text stays on the left");

            List<Element> rightChildren = right.Children.ToList();
            await Assert.That(rightChildren.Count).IsEqualTo(expectedRightChildren).Because($"{target}: page items keep their order before the privilege badge");
            Element privilegeBadge = rightChildren[^1];
            await Assert.That(privilegeBadge.TextContent).Contains(runtime.IsElevated ? "管理员" : "标准权限").WithComparison(StringComparison.Ordinal)
                .Because($"{target}: the privilege badge is the rightmost status item");
            Rect barRect = statusbar.GetBoundingClientRect();
            Rect privilegeRect = privilegeBadge.GetBoundingClientRect();
            await Assert.That(privilegeRect.Right).IsGreaterThan(barRect.Right - 24f)
                .Because($"{target}: the privilege badge sits at the bottom-right corner of the window");
            await Assert.That(privilegeRect.Right).IsLessThanOrEqualTo(barRect.Right + 1f);
            await Assert.That(privilegeRect.Bottom).IsLessThanOrEqualTo(barRect.Bottom + 1f);
            for (int i = 0; i < rightChildren.Count - 1; i++)
            {
                Rect itemRect = rightChildren[i].GetBoundingClientRect();
                await Assert.That(itemRect.Right).IsLessThanOrEqualTo(privilegeRect.Left + 1f)
                    .Because($"{target}: existing right-side item {i} stays to the left of the privilege badge");
            }

            foreach (Element leftChild in left.Children)
            {
                Rect leftRect = leftChild.GetBoundingClientRect();
                await Assert.That(leftRect.Right).IsLessThanOrEqualTo(privilegeRect.Left + 1f)
                    .Because($"{target}: existing left-side status items stay to the left of the privilege badge");
            }

            if (target == AppPage.Performance)
            {
                await Assert.That(rightChildren[0].TextContent).Contains("打开资源监视器").WithComparison(StringComparison.Ordinal);
                await Assert.That(HasClassToken(rightChildren[0], "wt-btn")).IsTrue();
                Rect monitorRect = rightChildren[0].GetBoundingClientRect();
                await Assert.That(monitorRect.Right).IsLessThanOrEqualTo(privilegeRect.Left + 1f)
                    .Because("the resource monitor shortcut sits to the left of the privilege badge");
            }
            else if (target == AppPage.Services)
            {
                Element servicesButton = rightChildren[0];
                Element servicesSummary = rightChildren[1];
                await Assert.That(servicesButton.TextContent).Contains("打开服务").WithComparison(StringComparison.Ordinal);
                await Assert.That(HasClassToken(servicesButton, "wt-btn")).IsTrue();
                await Assert.That(servicesSummary.TextContent).Contains("个服务").WithComparison(StringComparison.Ordinal);
                await Assert.That(servicesSummary.TextContent).Contains("运行中").WithComparison(StringComparison.Ordinal);
                Rect serviceButtonRect = servicesButton.GetBoundingClientRect();
                Rect serviceSummaryRect = servicesSummary.GetBoundingClientRect();
                await Assert.That(serviceButtonRect.Right).IsLessThanOrEqualTo(serviceSummaryRect.Left + 1f)
                    .Because("the services shortcut is adjacent to the left of the service counts");
                await Assert.That(serviceSummaryRect.Right).IsLessThanOrEqualTo(privilegeRect.Left + 1f)
                    .Because("the service counts sit to the left of the privilege badge, which occupies the far-right non-clickable zone");
            }
            else if (target == AppPage.History)
            {
                await Assert.That(statusbar.TextContent).DoesNotContain("页面不可用").WithComparison(StringComparison.Ordinal)
                    .Because("the history page is implemented and does not render the unavailable-page fallback");
            }
        }

        host.Resize(960, 600);
        model.SetPage(AppPage.Services);
        host.RunFrames(20);
        Element narrowBar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-statusbar"))).HasSingleItem();
        List<Element> narrowGroups = host.FindAll(e => HasClassToken(e, "wt-status-group"));
        Element narrowBadge = narrowGroups[1].Children.ToList()[^1];
        await Assert.That(narrowBadge.TextContent).Contains("标准权限").WithComparison(StringComparison.Ordinal);
        Rect narrowBarRect = narrowBar.GetBoundingClientRect();
        Rect narrowBadgeRect = narrowBadge.GetBoundingClientRect();
        await Assert.That(narrowBadgeRect.Right).IsGreaterThan(narrowBarRect.Right - 24f)
            .Because("the privilege badge stays pinned to the bottom-right corner at the minimum window width");
        await Assert.That(narrowBadgeRect.Right).IsLessThanOrEqualTo(narrowBarRect.Right + 1f);
    }

    [Test]
    public async Task PerformancePage_chart_cards_do_not_overlap_at_minimum_size()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 960, 600);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        for (int resource = 0; resource < 2; resource++)
        {
            model.SelectResource(resource);
            host.RunFrames();
            Element body = await Assert.That(host.FindAll(e => HasClass(e, "wt-chart-body"))).HasSingleItem();
            Element chartHead = await Assert.That(host.FindAll(e => HasClass(e, "wt-chart-head"))).HasSingleItem();
            Rect bodyRect = body.GetBoundingClientRect();
            await Assert.That(chartHead.GetBoundingClientRect().Bottom - 1f).IsLessThanOrEqualTo(bodyRect.Top + 1f).Because("chart head and chart body stay separated at 960x600");
            List<Element> sections = body.Children.ToList();
            await Assert.That(sections.Count).IsGreaterThanOrEqualTo(1);
            float previousBottom = bodyRect.Top;
            foreach (Element section in sections)
            {
                Rect rect = section.GetBoundingClientRect();
                await Assert.That(rect.Top + 1f).IsGreaterThanOrEqualTo(previousBottom).Because($"section {section.GetAttribute("class")} overlaps previous at 960x600");
                previousBottom = rect.Bottom;
            }

            await Assert.That(previousBottom).IsLessThanOrEqualTo(bodyRect.Bottom + 1f).Because("chart body clips or scrolls its content at 960x600");
        }

        foreach (Element item in host.FindAll(e => HasClass(e, "wt-res-item")))
        {
            Element chart = await Assert.That(item.Children.Where(e => HasClass(e, "wt-res-chart"))).HasSingleItem();
            Element text = await Assert.That(item.Children.Where(e => HasClass(e, "wt-res-text"))).HasSingleItem();
            await Assert.That(chart.GetBoundingClientRect().Right).IsLessThanOrEqualTo(text.GetBoundingClientRect().Left + 1f).Because("resource mini chart must sit left of its text");
        }
    }

    [Test]
    public async Task TrayStatusText_builds_metrics_only_hover_card()
    {
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics
            {
                TotalPercent = MetricValue<double>.Valid(12.5),
                KernelPercent = MetricValue<double>.Valid(4.5),
                UserPercent = MetricValue<double>.Valid(8.0),
                ThreadCount = 1234,
                HandleCount = 56789,
            },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(31_302_240_256),
                AvailableBytes = MetricValue<long>.Valid(19_515_228_160),
                UsedBytes = MetricValue<long>.Valid(11_787_012_096),
            },
        };

        TrayCard card = TrayStatusText.BuildCard(system, 324);
        await Assert.That(card.Metrics.Count).IsEqualTo(3);
        await Assert.That(card.Metrics[0].Label).IsEqualTo("CPU");
        await Assert.That(card.Metrics[0].Value).IsEqualTo("12.5%");
        await Assert.That(card.Metrics[0].Detail).Contains("内核 4.5%").And.Contains("用户 8.0%");
        await Assert.That(card.Metrics[0].Ratio!.Value).IsCloseTo(0.125, 0.0001);
        await Assert.That(card.Metrics[1].Label).IsEqualTo("内存");
        await Assert.That(card.Metrics[1].Value).IsEqualTo("37.7%");
        await Assert.That(card.Metrics[1].Detail).Contains("已用");
        await Assert.That(card.Metrics[1].Ratio).IsNotNull();
        await Assert.That(card.Metrics[2].Label).IsEqualTo("进程");
        await Assert.That(card.Metrics[2].Value).IsEqualTo("324");
        await Assert.That(card.Metrics[2].Detail).Contains("线程 1234").And.Contains("句柄 56789");
        await Assert.That(card.Metrics[2].Ratio).IsNull();

        TrayCard english = TrayStatusText.BuildCard(system, 324, LanguagePreference.English);
        await Assert.That(english.Metrics[0].Detail).Contains("Kernel 4.5%").And.Contains("User 8.0%");
        await Assert.That(english.Metrics[1].Label).IsEqualTo("Memory");
        await Assert.That(english.Metrics[2].Label).IsEqualTo("Processes");

        TrayCard unavailable = TrayStatusText.BuildCard(SystemMetrics.Unavailable, 0);
        await Assert.That(unavailable.Metrics[0].Value).IsEqualTo("—");
        await Assert.That(unavailable.Metrics[0].Ratio).IsNull();
        await Assert.That(unavailable.Metrics[1].Value).IsEqualTo("—");
        await Assert.That(unavailable.Metrics[2].Value).IsEqualTo("0");
        await Assert.That(unavailable.Metrics[2].Detail).IsEqualTo("—");
    }

    [Test]
    public async Task ShellPage_switches_between_chinese_and_english()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();

        string chinese = host.Root.RootElement.TextContent;
        await Assert.That(chinese).Contains("进程").WithComparison(StringComparison.Ordinal);
        string chineseLabels = string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(chineseLabels).Contains("运行中").WithComparison(StringComparison.Ordinal);

        AppModel model = page.Model!;
        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.English);
        host.RunFrames();
        string english = host.Root.RootElement.TextContent;
        await Assert.That(english).Contains("Processes").WithComparison(StringComparison.Ordinal);
        await Assert.That(english).Contains("Performance").WithComparison(StringComparison.Ordinal);
        await Assert.That(english).Contains("Name").WithComparison(StringComparison.Ordinal);
        string englishLabels = string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(englishLabels).Contains("Running").WithComparison(StringComparison.Ordinal);
        await Assert.That(englishLabels.Contains("运行中", StringComparison.Ordinal)).IsFalse();

        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.SimplifiedChinese);
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("进程").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task TrayIconRenderer_renders_wpulse_icon_with_distinct_cpu_dots()
    {
        byte[] low = TrayIconRenderer.RenderPixels(32, 15, dark: false);
        byte[] mid = TrayIconRenderer.RenderPixels(32, 65, dark: false);
        byte[] high = TrayIconRenderer.RenderPixels(32, 95, dark: true);
        byte[] empty = TrayIconRenderer.RenderPixels(32, 0, dark: false);
        byte[] full = TrayIconRenderer.RenderPixels(32, 100, dark: false);

        await Assert.That(low.Length).IsEqualTo(32 * 32 * 4);
        await Assert.That(low.SequenceEqual(mid)).IsFalse();
        await Assert.That(mid.SequenceEqual(high)).IsFalse();
        await Assert.That(empty.SequenceEqual(full)).IsFalse();
        await Assert.That(low[3]).IsEqualTo((byte)0);

        int visible = 0;
        int white = 0;
        int blue = 0;
        for (int i = 0; i < low.Length; i += 4)
        {
            if (low[i + 3] > 0)
            {
                visible++;
            }

            if (low[i + 3] == 255 && low[i] > 220 && low[i + 1] > 220 && low[i + 2] > 220)
            {
                white++;
            }

            if (low[i + 3] == 255 && low[i + 2] > 160 && low[i] is > 20 and < 100)
            {
                blue++;
            }
        }

        await Assert.That(visible).IsGreaterThan(100);
        await Assert.That(white).IsGreaterThan(10);
        await Assert.That(blue).IsGreaterThan(100);

        // W-Pulse 活性点位于右上角；负载分档只改变该点颜色，图标主体保持一致。
        int dot = ((8 * 32) + 24) * 4;
        await Assert.That((low[dot], low[dot + 1], low[dot + 2])).IsEqualTo(((byte)52, (byte)211, (byte)153));
        await Assert.That((mid[dot], mid[dot + 1], mid[dot + 2])).IsEqualTo(((byte)245, (byte)158, (byte)11));
        await Assert.That((high[dot], high[dot + 1], high[dot + 2])).IsEqualTo(((byte)239, (byte)68, (byte)68));

        // 除右上角活性点区域外，低/中/高档应共享同一 W-Pulse 底图。
        int bodyDiffs = 0;
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                if (x is >= 21 and <= 27 && y is >= 5 and <= 11)
                {
                    continue;
                }

                int i = ((y * 32) + x) * 4;
                if (low[i] != mid[i] || low[i] != high[i]
                    || low[i + 1] != mid[i + 1] || low[i + 1] != high[i + 1]
                    || low[i + 2] != mid[i + 2] || low[i + 2] != high[i + 2]
                    || low[i + 3] != mid[i + 3] || low[i + 3] != high[i + 3])
                {
                    bodyDiffs++;
                }
            }
        }

        await Assert.That(bodyDiffs).IsEqualTo(0);
    }

    [Test]
    public async Task ProcessIconCache_resolves_asynchronously_and_reuses_cached_bitmaps()
    {
        var icons = new StubIconSource();
        var cache = new ProcessIconCache(icons);
        int updates = 0;
        cache.IconsUpdated += () => Interlocked.Increment(ref updates);
        var key1 = new ProcessKey(100, 1);
        var key2 = new ProcessKey(200, 2);

        Bitmap? first = cache.GetBitmap(key1, "notepad.exe", @"C:\Windows\notepad.exe");
        await Assert.That(first).IsNull();
        for (int attempt = 0; attempt < 100 && first is null; attempt++)
        {
            await Task.Delay(20);
            first = cache.GetBitmap(key1, "notepad.exe", @"C:\Windows\notepad.exe");
        }

        await Assert.That(first).IsNotNull();
        int calls = icons.Calls;
        await Assert.That(calls).IsBetween(1, 3);

        Bitmap? second = cache.GetBitmap(key2, "ping.exe", @"C:\Windows\System32\ping.exe");
        for (int attempt = 0; attempt < 100 && second is null; attempt++)
        {
            await Task.Delay(20);
            second = cache.GetBitmap(key2, "ping.exe", @"C:\Windows\System32\ping.exe");
        }

        await Assert.That(second).IsNotNull();
        await Assert.That(ReferenceEquals(first, second)).IsTrue();
        int callsAfter = icons.Calls;
        await Assert.That(ReferenceEquals(cache.GetBitmap(key1, "notepad.exe", @"C:\Windows\notepad.exe"), first)).IsTrue();
        await Task.Delay(50);
        await Assert.That(icons.Calls).IsEqualTo(callsAfter);
        await Assert.That(updates).IsGreaterThan(0);
    }

    [Test]
    public async Task ProcessIconCache_notifies_progressively_and_bounds_pending_requests()
    {
        var icons = new StubIconSource();
        var cache = new ProcessIconCache(
            icons,
            maxProcessEntries: 64,
            maxPathEntries: 16,
            emptyRetryInterval: null,
            maxRequests: 8,
            notifyInterval: TimeSpan.Zero);
        int updates = 0;
        cache.IconsUpdated += () => Interlocked.Increment(ref updates);
        for (int i = 0; i < 6; i++)
        {
            cache.GetBitmap(new ProcessKey((uint)(100 + i), 1000 + i), "app" + i + ".exe");
        }

        for (int attempt = 0; attempt < 200 && (Volatile.Read(ref updates) < 6 || cache.PendingRequestCount > 0); attempt++)
        {
            await Task.Delay(10);
        }

        await Assert.That(Volatile.Read(ref updates)).IsGreaterThanOrEqualTo(6).Because("long batches notify progressively instead of only at queue end");

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new BlockingIconSource(gate);
        var bounded = new ProcessIconCache(blocking, maxRequests: 2);
        Bitmap? first = bounded.GetBitmap(new ProcessKey(1, 1), "first.exe");
        await Assert.That(first).IsNull();
        for (int i = 0; i < 20 && blocking.Calls == 0; i++)
        {
            await Task.Delay(5);
        }

        for (int i = 0; i < 5; i++)
        {
            bounded.GetBitmap(new ProcessKey((uint)(2 + i), 100 + i), "extra" + i + ".exe");
        }

        await Assert.That(bounded.PendingRequestCount).IsLessThanOrEqualTo(2).Because("pending icon requests are bounded");
        gate.SetResult(true);
        for (int attempt = 0; attempt < 200 && bounded.PendingRequestCount > 0; attempt++)
        {
            await Task.Delay(10);
        }

        await Assert.That(bounded.PendingRequestCount).IsEqualTo(0);
    }

    [Test]
    public async Task ProcessIconCache_dispose_cancels_and_clear_drops_cached_entries()
    {
        var source = new StubIconSource();
        var cache = new ProcessIconCache(source, notifyInterval: TimeSpan.Zero);
        var key = new ProcessKey(701, 1);
        Bitmap? bitmap = cache.GetBitmap(key, "demo.exe");
        for (int attempt = 0; attempt < 100 && bitmap is null; attempt++)
        {
            await Task.Delay(10);
            bitmap = cache.GetBitmap(key, "demo.exe");
        }

        await Assert.That(bitmap).IsNotNull();
        await Assert.That(cache.CachedProcessCount).IsGreaterThan(0);
        await Assert.That(cache.Clear()).IsGreaterThan(0);
        await Assert.That(cache.CachedProcessCount).IsEqualTo(0);
        await Assert.That(cache.CachedPathCount).IsEqualTo(0);

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new BlockingIconSource(gate);
        var disposedCache = new ProcessIconCache(blocking, maxRequests: 4);
        disposedCache.GetBitmap(new ProcessKey(702, 2), "blocked.exe");
        for (int i = 0; i < 100 && blocking.Calls == 0; i++)
        {
            await Task.Delay(5);
        }

        disposedCache.Dispose();
        disposedCache.Dispose();
        await Assert.That(disposedCache.CachedProcessCount).IsEqualTo(0);
        await Assert.That(disposedCache.PendingRequestCount).IsEqualTo(0);
        await Assert.That(disposedCache.GetBitmap(new ProcessKey(702, 2), "blocked.exe")).IsNull();
        gate.SetResult(true);
        cache.Dispose();
    }

    [Test]
    public async Task G02_icon_cache_discards_late_result_after_clear_and_recovers_after_dispatcher_queue_full()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new BlockingIconSource(gate);
        using var cache = new ProcessIconCache(blocking, notifyInterval: TimeSpan.Zero);
        var key = new ProcessKey(900, 1);
        await Assert.That(cache.GetBitmap(key, "late.exe")).IsNull();
        for (int attempt = 0; attempt < 200 && blocking.Calls == 0; attempt++)
        {
            await Task.Delay(5);
        }

        await Assert.That(cache.Clear()).IsEqualTo(0).Because("the in-flight request has not been stored yet");
        await Assert.That(cache.PendingRequestCount).IsEqualTo(0);
        gate.SetResult(true);
        for (int attempt = 0; attempt < 200 && blocking.Completed == 0; attempt++)
        {
            await Task.Delay(5);
        }

        await Assert.That(blocking.Completed).IsEqualTo(1);
        await Assert.That(cache.CachedProcessCount).IsEqualTo(0).Because("a result resolving after Clear must not repopulate the cache");
        await Assert.That(cache.CachedPathCount).IsEqualTo(0);

        // A later request works normally after the discarded completion.
        Bitmap? resolved;
        do
        {
            resolved = cache.GetBitmap(key, "late.exe");
            if (resolved is null)
            {
                await Task.Delay(10);
            }
        }
        while (resolved is null && blocking.Calls < 3);
        for (int attempt = 0; attempt < 200 && resolved is null; attempt++)
        {
            await Task.Delay(5);
            resolved = cache.GetBitmap(key, "late.exe");
        }

        await Assert.That(resolved).IsNotNull();

        using var dispatcher = new BoundedWorkerDispatcher("icons-queue-full-test", workerCount: 1, queueCapacity: 1);
        using var release = new ManualResetEventSlim(false);
        var started = new ManualResetEventSlim(false);
        Task blocker = dispatcher.RunAsync(() =>
        {
            started.Set();
            release.Wait();
        });
        await Assert.That(started.Wait(TimeSpan.FromSeconds(2))).IsTrue();
        Task filler = dispatcher.RunAsync(() => { });
        await Assert.That(dispatcher.QueueDepth).IsEqualTo(1);
        var source = new StubIconSource();
        using var boundedCache = new ProcessIconCache(source, notifyInterval: TimeSpan.Zero) { Dispatcher = dispatcher };
        var fullKey = new ProcessKey(901, 2);
        await Assert.That(boundedCache.GetBitmap(fullKey, "full.exe")).IsNull();
        for (int attempt = 0; attempt < 200 && boundedCache.PendingRequestCount > 0; attempt++)
        {
            await Task.Delay(5);
        }

        await Assert.That(boundedCache.PendingRequestCount).IsEqualTo(0).Because("a full work-domain queue must drop pending keys and reset the worker flag");
        await Assert.That(source.Calls).IsEqualTo(0).Because("the rejected dispatch did not run the resolver");
        release.Set();
        await Task.WhenAll(blocker, filler);
        Bitmap? recovered = null;
        for (int attempt = 0; attempt < 200 && recovered is null; attempt++)
        {
            recovered = boundedCache.GetBitmap(fullKey, "full.exe");
            if (recovered is null)
            {
                await Task.Delay(10);
            }
        }

        await Assert.That(recovered).IsNotNull().Because("the next visible-row request restarts the worker after the queue drains");
        await Assert.That(source.Calls).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task G02_icon_cache_bounds_unique_icons_notifies_progressively_and_disposes_owned_bitmaps()
    {
        var source = new TimedUniqueIconSource(TimeSpan.FromMilliseconds(8));
        var cache = new ProcessIconCache(
            source,
            maxProcessEntries: 24,
            maxPathEntries: 12,
            maxRequests: 128,
            notifyInterval: TimeSpan.FromMilliseconds(25));
        var notifyTimes = new List<long>();
        var timeLock = new object();
        var watch = Stopwatch.StartNew();
        cache.IconsUpdated += () =>
        {
            lock (timeLock)
            {
                notifyTimes.Add(watch.ElapsedMilliseconds);
            }
        };

        ProcessKey Key(int index) => new((uint)(1000 + index), 5000 + index);
        string Path(int index) => @"C:\Icons\unique" + index.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + ".exe";
        const int total = 80;
        for (int i = 0; i < 60; i++)
        {
            await Assert.That(cache.GetBitmap(Key(i), "unique" + i + ".exe", Path(i))).IsNull();
        }

        for (int i = 60; i < total; i++)
        {
            await Assert.That(cache.GetBitmap(Key(i), "unique" + i + ".exe", Path(i))).IsNull();
            await Task.Delay(4);
        }

        await Assert.That(cache.PendingRequestCount).IsLessThanOrEqualTo(cache.RequestQueueCapacity);
        for (int attempt = 0; attempt < 400 && (source.Completed < total || cache.PendingRequestCount > 0); attempt++)
        {
            await Task.Delay(10);
        }

        await Assert.That(source.Completed).IsEqualTo(total);
        await Assert.That(source.Calls).IsEqualTo(total).Because("unique paths each resolve once");
        await Assert.That(source.MaxConcurrentCalls).IsEqualTo(1).Because("one resident icon worker serializes resolution");
        await Assert.That(cache.CachedProcessCount).IsLessThanOrEqualTo(24);
        await Assert.That(cache.CachedPathCount).IsLessThanOrEqualTo(12);

        long[] times;
        lock (timeLock)
        {
            times = [.. notifyTimes];
        }

        await Assert.That(times.Length).IsGreaterThanOrEqualTo(3).Because("continuous enqueue still produces progressive UI notifications");
        long maxGap = 0;
        for (int i = 1; i < times.Length; i++)
        {
            maxGap = Math.Max(maxGap, times[i] - times[i - 1]);
        }

        await Assert.That(maxGap).IsLessThan(300L).Because("notification throttling stays bounded under continuous enqueue");

        Bitmap? retained = cache.GetBitmap(Key(total - 1), "unique" + (total - 1) + ".exe", Path(total - 1));
        await Assert.That(retained).IsNotNull();
        await Assert.That(retained!.IsDisposed).IsFalse();
        await Assert.That(cache.Clear()).IsGreaterThan(0);
        await Assert.That(cache.CachedProcessCount).IsEqualTo(0);
        await Assert.That(cache.CachedPathCount).IsEqualTo(0);
        await Assert.That(retained.IsDisposed).IsFalse().Because("Clear drops cache references without disposing shared UI images");

        Bitmap? refreshed = null;
        for (int attempt = 0; attempt < 200 && refreshed is null; attempt++)
        {
            refreshed = cache.GetBitmap(Key(total - 1), "unique" + (total - 1) + ".exe", Path(total - 1));
            if (refreshed is null)
            {
                await Task.Delay(10);
            }
        }

        await Assert.That(refreshed).IsNotNull().Because("cache can repopulate after a memory-pressure Clear");
        await Assert.That(source.Calls).IsEqualTo(total + 1);
        await Assert.That(refreshed!.IsDisposed).IsFalse();
        cache.Dispose();
        await Assert.That(refreshed.IsDisposed).IsTrue().Because("Dispose releases cache-owned bitmap resources at shutdown");
    }

    [Test]
    public async Task ProcessTable_paints_cached_icons_and_falls_back_to_glyph()
    {
        var icons = new StubIconSource();
        AppRuntime runtime = CreateRuntime(icons);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var model = new AppModel(runtime, ChineseSettings()) { AutoSave = false };
        model.RefreshFromSnapshot(force: true);
        ProcessRowCollection rows = model.Snapshot.Peek().Rows;
        for (int i = 0; i < Math.Min(rows.Count, 30); i++)
        {
            ProcessRowView row = rows[i];
            Bitmap? resolved = model.Icons.GetBitmap(row.Key, row.Name, row.Path);
            for (int attempt = 0; attempt < 100 && resolved is null; attempt++)
            {
                await Task.Delay(10);
                resolved = model.Icons.GetBitmap(row.Key, row.Name, row.Path);
            }

            await Assert.That(resolved).IsNotNull();
        }
        ProcessViewRow[] view = ProcessViewLogic.BuildView(rows, null, ProcessSort.Default, ProcessViewMode.List);
        var table = new ProcessTable
        {
            Model = model,
            Rows = view,
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var host = new UiHost(table, 1240, 800);
        await Assert.That(table.LastPaintedImages).IsGreaterThan(0);
        await Assert.That(table.LastPaintedGlyphs).IsEqualTo(0);

        var missingIcons = new StubIconSource(returnNull: true);
        AppRuntime missingRuntime = CreateRuntime(missingIcons);
        await missingRuntime.Sampler.SampleOnceAsync();
        await missingRuntime.Sampler.SampleOnceAsync();
        var missingModel = new AppModel(missingRuntime, ChineseSettings()) { AutoSave = false };
        missingModel.RefreshFromSnapshot(force: true);
        ProcessRowCollection missingRows = missingModel.Snapshot.Peek().Rows;
        ProcessViewRow[] missingView = ProcessViewLogic.BuildView(missingRows, null, ProcessSort.Default, ProcessViewMode.List);
        var fallbackTable = new ProcessTable
        {
            Model = missingModel,
            Rows = missingView,
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var fallbackHost = new UiHost(fallbackTable, 1240, 800);
        await Task.Delay(80);
        fallbackHost.RunFrames();
        await Assert.That(fallbackTable.LastPaintedImages).IsEqualTo(0);
        await Assert.That(fallbackTable.LastPaintedGlyphs).IsGreaterThan(0);
    }

    [Test]
    public async Task ProcessIconCache_retries_missing_icon_when_executable_path_arrives()
    {
        var source = new PathAwareIconSource();
        var cache = new ProcessIconCache(source);
        var key = new ProcessKey(100, 1);
        await Assert.That(cache.GetBitmap(key, "app.exe", null)).IsNull();
        for (int i = 0; i < 50 && source.Calls < 1; i++)
        {
            await Task.Delay(10);
        }

        await Task.Delay(40);
        await Assert.That(cache.GetBitmap(key, "app.exe", null)).IsNull();
        await Task.Delay(40);
        await Assert.That(source.Calls).IsEqualTo(1).Because("a miss without a concrete path must not retry on every frame");

        Bitmap? resolved = cache.GetBitmap(key, "app.exe", @"C:\Windows\notepad.exe");
        for (int i = 0; i < 100 && resolved is null; i++)
        {
            await Task.Delay(10);
            resolved = cache.GetBitmap(key, "app.exe", @"C:\Windows\notepad.exe");
        }

        await Assert.That(resolved).IsNotNull();
        await Assert.That(source.Calls).IsGreaterThanOrEqualTo(2);
        await Assert.That(source.Paths).Contains(@"C:\Windows\notepad.exe");
    }

    [Test]
    public async Task ProcessIconCache_refreshes_cached_icon_when_package_logo_path_arrives()
    {
        var source = new PathAwareIconSource();
        var cache = new ProcessIconCache(source);
        var key = new ProcessKey(100, 1);
        const string ExePath = @"C:\Program Files\WindowsApps\Contoso.Calc\CalcApp.exe";
        const string LogoPath = @"C:\Program Files\WindowsApps\Contoso.Calc\Assets\Logo.png";

        Bitmap? exeIcon = cache.GetBitmap(key, "CalcApp.exe", ExePath);
        for (int attempt = 0; attempt < 100 && exeIcon is null; attempt++)
        {
            await Task.Delay(10);
            exeIcon = cache.GetBitmap(key, "CalcApp.exe", ExePath);
        }
        await Assert.That(exeIcon).IsNotNull();
        int callsAfterExe = source.Calls;

        Bitmap? logoIcon = cache.GetBitmap(key, "CalcApp.exe", LogoPath);
        await Assert.That(ReferenceEquals(logoIcon, exeIcon)).IsTrue().Because("the cached executable icon stays visible until the package logo resolves");
        for (int attempt = 0; attempt < 100 && ReferenceEquals(logoIcon, exeIcon); attempt++)
        {
            await Task.Delay(10);
            logoIcon = cache.GetBitmap(key, "CalcApp.exe", LogoPath);
        }
        await Assert.That(logoIcon).IsNotNull();
        await Assert.That(ReferenceEquals(logoIcon, exeIcon)).IsFalse();
        await Assert.That(source.Calls).IsGreaterThan(callsAfterExe);
        await Assert.That(source.Paths).Contains(LogoPath);

        int callsAfterLogo = source.Calls;
        await Assert.That(ReferenceEquals(cache.GetBitmap(key, "CalcApp.exe", LogoPath), logoIcon)).IsTrue();
        await Task.Delay(40);
        await Assert.That(source.Calls).IsEqualTo(callsAfterLogo).Because("the same logo path is not resolved on every paint");
    }

    [Test]
    public async Task ProcessIconCache_resolves_system_idle_process_with_empty_process_key()
    {
        var source = new StubIconSource();
        var cache = new ProcessIconCache(source);
        Bitmap? icon = cache.GetBitmap(new ProcessKey(0, 0), "System Idle Process");
        for (int attempt = 0; attempt < 100 && icon is null; attempt++)
        {
            await Task.Delay(10);
            icon = cache.GetBitmap(new ProcessKey(0, 0), "System Idle Process");
        }

        await Assert.That(icon).IsNotNull();
        await Assert.That(source.Calls).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task ProcessIconCache_shares_bitmap_for_same_normalized_path_across_all_list_kinds()
    {
        var source = new PathAwareIconSource();
        var cache = new ProcessIconCache(source);
        const string ExePath = @"C:\Windows\notepad.exe";
        var key = new ProcessKey(100, 1);

        Bitmap? first = cache.GetBitmap(key, "notepad.exe", ExePath);
        for (int attempt = 0; attempt < 100 && first is null; attempt++)
        {
            await Task.Delay(10);
            first = cache.GetBitmap(key, "notepad.exe", ExePath);
        }

        await Assert.That(first).IsNotNull();
        int callsAfterFirst = source.Calls;

        Bitmap? varied = cache.GetBitmap(new ProcessKey(200, 2), "notepad.exe", @"C:\Windows\.\notepad.exe");
        await Assert.That(ReferenceEquals(varied, first)).IsTrue();
        await Assert.That(source.Calls).IsEqualTo(callsAfterFirst).Because("normalized path hits the shared path cache without another resolution");

        ImageSource? service = cache.GetOrRequestByPath("service|AlphaSvc", "Alpha Service", ExePath);
        ImageSource? startup = cache.GetOrRequestByPath("startup|alpha", "Alpha Startup", ExePath);
        await Assert.That(service is not null && ReferenceEquals(service.Key, first)).IsTrue();
        await Assert.That(startup is not null && ReferenceEquals(startup.Key, first)).IsTrue();
        await Assert.That(source.Calls).IsEqualTo(callsAfterFirst);
    }

    [Test]
    public async Task ProcessIconCache_retries_failed_path_after_retry_interval()
    {
        var source = new FlakyIconSource();
        var cache = new ProcessIconCache(source, emptyRetryInterval: TimeSpan.FromMilliseconds(30));
        var key = new ProcessKey(101, 1);
        const string ExePath = @"C:\Windows\notepad.exe";

        await Assert.That(cache.GetBitmap(key, "notepad.exe", ExePath)).IsNull();
        for (int attempt = 0; attempt < 50 && source.Calls < 1; attempt++)
        {
            await Task.Delay(10);
        }

        await Assert.That(source.Calls).IsEqualTo(1);
        await Task.Delay(50);
        Bitmap? resolved = null;
        for (int attempt = 0; attempt < 100 && resolved is null; attempt++)
        {
            await Task.Delay(10);
            resolved = cache.GetBitmap(key, "notepad.exe", ExePath);
        }

        await Assert.That(resolved).IsNotNull();
        await Assert.That(source.Calls).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task Friendly_names_roles_icons_and_connection_enrichment_work_end_to_end()
    {
        var source = new NamingProcessSource();
        var icons = new StubIconSource();
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("edge", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 201, "msedge.exe", null, new ProcessKey(201, 50_201)));
        connections.Items.Add(new ConnectionInfo("svc", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "0.0.0.0", 135, "*", 0, ConnectionState.Listen, 300, "svchost.exe", null, new ProcessKey(300, 50_300)));
        connections.Items.Add(new ConnectionInfo("qq", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5353, "*", 0, ConnectionState.Unknown, 400, "QQPCTray.exe", null, new ProcessKey(400, 50_400)));
        AppRuntime runtime = CreateRuntime(icons: icons, connections: connections, snapshotSource: source, metadataResolver: new NamingMetadataResolver());
        await runtime.Sampler.SampleOnceAsync();
        for (int i = 0; i < 150 && runtime.Metadata.Count < 5; i++)
        {
            await Task.Delay(15);
        }

        await Assert.That(runtime.Metadata.Count).IsEqualTo(5);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        ProcessRowView explorer = model.Snapshot.Peek().Rows.First(r => r.Pid == 100);
        await Assert.That(explorer.DisplayName).IsEqualTo("Windows 资源管理器");
        await Assert.That(explorer.Path).IsEqualTo(@"C:\Windows\explorer.exe");
        ProcessRowView gpu = model.Snapshot.Peek().Rows.First(r => r.Pid == 201);
        await Assert.That(gpu.DisplayName).IsEqualTo("GPU 进程");
        ProcessRowView serviceHost = model.Snapshot.Peek().Rows.First(r => r.Pid == 300);
        await Assert.That(serviceHost.DisplayName).IsEqualTo("服务主机: Diagnostic Policy Service");
        ProcessRowView qqProcess = model.Snapshot.Peek().Rows.First(r => r.Pid == 400);
        await Assert.That(qqProcess.Is32Bit).IsTrue();
        await Assert.That(model.Snapshot.Peek().Rows.First(r => r.Pid == 100).Is32Bit).IsFalse();

        string edgeKey = Grouping.PathKeyFor(@"C:\Edge\msedge.exe", 1);
        ProcessViewRow[] viewRows = model.BuildViewRows();
        ProcessViewRow edgeGroup = viewRows.First(r => r.IsGroup && r.GroupKey == edgeKey);
        await Assert.That(edgeGroup.Row.DisplayName).IsEqualTo("Microsoft Edge");
        await Assert.That(edgeGroup.Row.Path).IsEqualTo(@"C:\Edge\msedge.exe");
        await Assert.That(viewRows.First(r => r.IsProcess && r.Row.Pid == 100).Row.DisplayName).IsEqualTo("Windows 资源管理器");
        model.ToggleGroupCollapsed(edgeKey);
        host.RunFrames(20);
        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("Windows 资源管理器 (explorer.exe)").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("GPU 进程 (msedge.exe)").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("腾讯电脑管家 (QQPCTray.exe)，32 位").WithComparison(StringComparison.Ordinal);

        for (int attempt = 0; attempt < 100 && model.Icons.CachedProcessCount < 5; attempt++)
        {
            await Task.Delay(15);
        }

        await Assert.That(icons.Paths).Contains(@"C:\Windows\explorer.exe");
        await Assert.That(icons.Paths).Contains(@"C:\Edge\msedge.exe");
        await Assert.That(icons.Paths).Contains(@"C:\Windows\System32\svchost.exe");

        model.OpenDetail(explorer);
        host.RunFrames(20);
        string detailText = host.Root.RootElement.TextContent;
        await Assert.That(detailText).Contains("Windows 资源管理器").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailText).Contains("可执行文件").WithComparison(StringComparison.Ordinal);
        await Assert.That(detailText).Contains("explorer.exe").WithComparison(StringComparison.Ordinal);
        model.CloseDetail();

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);
        IReadOnlyList<ConnectionInfo> enriched = model.Connections.Peek();
        ConnectionInfo edgeConnection = enriched.First(c => c.Id == "edge");
        await Assert.That(edgeConnection.ProcessPath).IsEqualTo(@"C:\Edge\msedge.exe");
        await Assert.That(edgeConnection.ProcessDisplayName).IsEqualTo("GPU 进程");
        await Assert.That(edgeConnection.ProcessApplicationName).IsEqualTo("Microsoft Edge");
        ConnectionInfo serviceConnection = enriched.First(c => c.Id == "svc");
        await Assert.That(serviceConnection.ProcessPath).IsEqualTo(@"C:\Windows\System32\svchost.exe");
        await Assert.That(serviceConnection.ProcessApplicationName).IsEqualTo("服务主机: Diagnostic Policy Service");
        ConnectionInfo qqConnection = enriched.First(c => c.Id == "qq");
        await Assert.That(qqConnection.ProcessApplicationName).IsEqualTo("腾讯电脑管家");

        model.SetConnectionGrouped(true);
        host.RunFrames(20);
        string connectionsText = host.Root.RootElement.TextContent;
        await Assert.That(connectionsText).Contains("Microsoft Edge").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionsText).Contains("服务主机: Diagnostic Policy Service").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionsText).Contains("腾讯电脑管家").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionsText).Contains("msedge.exe · C:\\Edge\\msedge.exe").WithComparison(StringComparison.Ordinal);
        for (int attempt = 0; attempt < 100 && model.Icons.CachedProcessCount < 8; attempt++)
        {
            await Task.Delay(15);
        }

        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-mt-group-cell") && e.Children.Count > 0).Any(cell => cell.TextContent.Contains("Microsoft Edge", StringComparison.Ordinal))).IsTrue();
        await Assert.That(host.FindAll(e => HasClass(e, "wt-app-icon")).Count).IsGreaterThan(0);

        model.SetPage(AppPage.Processes);
        host.RunFrames(20);
        model.OpenDetail(qqProcess);
        host.RunFrames(20);
        await Assert.That(host.Root.RootElement.TextContent).Contains("32 位").WithComparison(StringComparison.Ordinal);
        Element? bitnessBadge = host.FindAll(e => HasClassToken(e, "wt-status-badge") && HasClassToken(e, "bitness")).FirstOrDefault();
        await Assert.That(bitnessBadge).IsNotNull().Because("detail header uses the unified bitness badge style");
        await Assert.That(bitnessBadge!.TextContent).IsEqualTo("32 位");
        model.CloseDetail();
        model.SetPage(AppPage.Connections);
        host.RunFrames(20);
        model.OpenConnectionDetail(edgeConnection);
        host.RunFrames(20);
        string connectionDetail = host.Root.RootElement.TextContent;
        await Assert.That(connectionDetail).Contains("Microsoft Edge").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionDetail).Contains("进程角色").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionDetail).Contains("GPU 进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionDetail).Contains("msedge.exe").WithComparison(StringComparison.Ordinal);
        model.CloseConnectionDetail();
    }

    [Test]
    public async Task Group_headers_use_main_program_name_instead_of_child_descriptions()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource(), metadataResolver: new MainProgramMetadataResolver());
        await runtime.Sampler.SampleOnceAsync();
        for (int i = 0; i < 150 && runtime.Metadata.Count < 3; i++)
        {
            await Task.Delay(15);
        }

        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        string zcodeKey = Grouping.PathKeyFor(@"C:\Apps\ZCode.exe", 1);
        string magpieKey = Grouping.PathKeyFor(@"C:\Apps\magpie.exe", 1);
        ProcessViewRow[] rows = model.BuildViewRows();
        ProcessViewRow zcode = rows.First(r => r.IsGroup && r.GroupKey == zcodeKey);
        await Assert.That(zcode.Row.DisplayName).IsEqualTo("ZCode");
        await Assert.That(zcode.Row.Path).IsEqualTo(@"C:\Apps\ZCode.exe");
        ProcessViewRow magpie = rows.First(r => r.IsGroup && r.GroupKey == magpieKey);
        await Assert.That(magpie.Row.DisplayName).IsEqualTo("magpie");
        await Assert.That(magpie.Row.Path).IsEqualTo(@"C:\Apps\magpie.exe");
        model.ToggleGroupCollapsed(magpieKey);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.First(r => r.IsProcess && r.Row.Pid == 201).Row.DisplayName).IsEqualTo("Bun");

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("ZCode (ZCode.exe) 分组").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("magpie (magpie.exe) 分组").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Service_tree_group_shows_friendly_main_process_name_and_includes_windowed_children()
    {
        const string QqDir = @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\";
        AppRuntime runtime = CreateRuntime(snapshotSource: new QqProcessSource(), metadataResolver: new QqMetadataResolver());
        await runtime.Sampler.SampleOnceAsync();
        for (int i = 0; i < 150 && runtime.Metadata.Count < 4; i++)
        {
            await Task.Delay(15);
        }

        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        string qqKey = Grouping.ProcessFallbackKey(0, 700, 50_700);
        ProcessViewRow[] rows = model.BuildViewRows();
        ProcessViewRow group = rows.First(r => r.IsGroup && r.GroupKey == qqKey);
        await Assert.That(group.ChildCount).IsEqualTo(5);
        await Assert.That(group.Row.DisplayName).IsEqualTo("腾讯电脑管家");
        await Assert.That(group.Row.Path).IsEqualTo(QqDir + "QQPCTray.exe");
        model.ToggleGroupCollapsed(qqKey);
        host.RunFrames(20);
        rows = model.BuildViewRows();
        await Assert.That(rows.Count(r => r.IsProcess && r.GroupKey == qqKey)).IsEqualTo(5);
        ProcessViewRow windowedChild = rows.First(r => r.IsProcess && r.Row.Pid == 702);
        await Assert.That(windowedChild.Row.HasVisibleWindow).IsTrue();
        await Assert.That(windowedChild.GroupKey).IsEqualTo(qqKey);
        await Assert.That(rows.Any(r => r.IsProcess && r.GroupKey == "MiniHomePagePro")).IsFalse();

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("腾讯电脑管家 (QQPCTray.exe) 分组，5 个进程").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Packaged_processes_migrate_expanded_group_state_when_metadata_arrives()
    {
        var metadataResolver = new GatedPackageMetadataResolver();
        AppRuntime runtime = CreateRuntime(snapshotSource: new PackagedProcessSource(), metadataResolver: metadataResolver);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        string initialKey = Grouping.PathKeyFor(@"C:\Program Files\WindowsApps\Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe\CalcApp.exe", 1);
        ProcessViewRow[] before = model.BuildViewRows();
        ProcessViewRow legacyGroup = before.First(r => r.IsGroup && r.GroupKey == initialKey);
        await Assert.That(legacyGroup.ChildCount).IsEqualTo(2);
        await Assert.That(legacyGroup.IsExpanded).IsFalse();
        model.ToggleGroupCollapsed(initialKey);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().ExpandedGroups.Contains(initialKey)).IsTrue();

        metadataResolver.Release();
        for (int i = 0; i < 200 && runtime.Metadata.Count < 2; i++)
        {
            await Task.Delay(10);
        }
        await Assert.That(runtime.Metadata.Count).IsEqualTo(2);
        await runtime.Sampler.SampleOnceAsync();
        using (SnapshotLease latest = runtime.Snapshots.AcquireLatest()!)
        {
            ProcessRowView packaged = latest.Snapshot.Rows.Single(r => r.Pid == 101);
            await Assert.That(packaged.GroupKey).IsEqualTo("pkg:Contoso.Calc_8wekyb3d8bbwe");
        }

        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);

        const string PackageKey = "pkg:Contoso.Calc_8wekyb3d8bbwe";
        ProcessViewRow[] diagnostic = model.BuildViewRows();
        await Assert.That(diagnostic.Any(r => r.IsGroup && r.GroupKey == PackageKey)).IsTrue().Because("snapshot metadata upgrade rebuilds the package group");
        await Assert.That(model.Ui.Peek().ExpandedGroups.Contains(PackageKey)).IsTrue().Because("an expanded path group keeps its open state when package metadata replaces the key");
        await Assert.That(model.Ui.Peek().ExpandedGroups.Contains(initialKey)).IsFalse().Because("the superseded group key is removed");
        ProcessViewRow[] after = model.BuildViewRows();
        ProcessViewRow packageGroup = after.First(r => r.IsGroup && r.GroupKey == PackageKey);
        await Assert.That(packageGroup.IsExpanded).IsTrue();
        await Assert.That(packageGroup.ChildCount).IsEqualTo(2);
        await Assert.That(packageGroup.Row.DisplayName).IsEqualTo("计算器");
        await Assert.That(after.Any(r => r.IsProcess && r.Row.Pid == 101 && r.GroupKey == PackageKey && r.GroupReason == ProcessGroupReason.PackageIdentity)).IsTrue();
        await Assert.That(after.Any(r => r.IsGroup && r.GroupKey == initialKey)).IsFalse();

        string labels = string.Join('\n', host.FindAll(e => e.GetAttribute("part") == "item").Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("计算器").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("CalcHelper.exe").WithComparison(StringComparison.Ordinal);
    }

    private sealed class BlockingIconSource : IProcessIconSource
    {
        private readonly TaskCompletionSource<bool> _gate;
        private int _calls;
        private int _completed;

        public BlockingIconSource(TaskCompletionSource<bool> gate) => _gate = gate;

        public int Calls => Volatile.Read(ref _calls);

        public int Completed => Volatile.Read(ref _completed);

        public async ValueTask<Result<ProcessIconData?>> ResolveAsync(
            ProcessKey key,
            string processName,
            string? knownPath = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            await _gate.Task.ConfigureAwait(false);
            Interlocked.Increment(ref _completed);
            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 37;
                rgba[i + 1] = 99;
                rgba[i + 2] = 235;
                rgba[i + 3] = 255;
            }

            return Result<ProcessIconData?>.Success(new ProcessIconData(rgba, 4, 4, knownPath ?? "blocked-icon"));
        }
    }

    private sealed class TimedUniqueIconSource : IProcessIconSource
    {
        private readonly TimeSpan _delay;
        private int _calls;
        private int _completed;
        private int _active;
        private int _maxConcurrent;

        public TimedUniqueIconSource(TimeSpan delay) => _delay = delay;

        public int Calls => Volatile.Read(ref _calls);

        public int Completed => Volatile.Read(ref _completed);

        public int MaxConcurrentCalls => Volatile.Read(ref _maxConcurrent);

        public async ValueTask<Result<ProcessIconData?>> ResolveAsync(
            ProcessKey key,
            string processName,
            string? knownPath = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            int active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = Volatile.Read(ref _maxConcurrent)))
            {
                Interlocked.CompareExchange(ref _maxConcurrent, active, observed);
            }

            try
            {
                await Task.Delay(_delay, cancellationToken).ConfigureAwait(false);
                byte[] rgba = new byte[4 * 4 * 4];
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    rgba[i] = (byte)(key.Pid & 0xFF);
                    rgba[i + 1] = (byte)((key.Pid >> 8) & 0xFF);
                    rgba[i + 2] = 120;
                    rgba[i + 3] = 255;
                }

                return Result<ProcessIconData?>.Success(new ProcessIconData(
                    rgba,
                    4,
                    4,
                    knownPath ?? (processName + "|" + key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                Interlocked.Increment(ref _completed);
            }
        }
    }

    private sealed class StubIconSource : IProcessIconSource
    {
        private readonly bool _returnNull;
        private int _calls;
        private readonly List<string?> _paths = [];

        public StubIconSource(bool returnNull = false) => _returnNull = returnNull;

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlyList<string?> Paths
        {
            get
            {
                lock (_paths)
                {
                    return _paths.ToArray();
                }
            }
        }

        public ValueTask<Result<ProcessIconData?>> ResolveAsync(
            ProcessKey key,
            string processName,
            string? knownPath = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            lock (_paths)
            {
                _paths.Add(knownPath);
            }

            if (_returnNull)
            {
                return ValueTask.FromResult(Result<ProcessIconData?>.Success(null));
            }

            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 37;
                rgba[i + 1] = 99;
                rgba[i + 2] = 235;
                rgba[i + 3] = 255;
            }

            return ValueTask.FromResult(Result<ProcessIconData?>.Success(new ProcessIconData(rgba, 4, 4, "stub-app-icon")));
        }
    }

    private sealed class PathAwareIconSource : IProcessIconSource
    {
        private int _calls;
        private readonly List<string?> _paths = [];

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlyList<string?> Paths
        {
            get
            {
                lock (_paths)
                {
                    return _paths.ToArray();
                }
            }
        }

        public ValueTask<Result<ProcessIconData?>> ResolveAsync(
            ProcessKey key,
            string processName,
            string? knownPath = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            lock (_paths)
            {
                _paths.Add(knownPath);
            }

            if (string.IsNullOrWhiteSpace(knownPath))
            {
                return ValueTask.FromResult(Result<ProcessIconData?>.Success(null));
            }

            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 37;
                rgba[i + 1] = 99;
                rgba[i + 2] = 235;
                rgba[i + 3] = 255;
            }

            return ValueTask.FromResult(Result<ProcessIconData?>.Success(new ProcessIconData(rgba, 4, 4, knownPath)));
        }
    }

    private sealed class FlakyIconSource : IProcessIconSource
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public ValueTask<Result<ProcessIconData?>> ResolveAsync(
            ProcessKey key,
            string processName,
            string? knownPath = null,
            CancellationToken cancellationToken = default)
        {
            int call = Interlocked.Increment(ref _calls);
            if (call == 1)
            {
                return ValueTask.FromResult(Result<ProcessIconData?>.Success(null));
            }

            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = 37;
                rgba[i + 1] = 99;
                rgba[i + 2] = 235;
                rgba[i + 3] = 255;
            }

            return ValueTask.FromResult(Result<ProcessIconData?>.Success(new ProcessIconData(rgba, 4, 4, knownPath ?? "flaky-icon")));
        }
    }

    private sealed class NamingProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long tick = _calls * 1_000_000L;
            RawProcessSample[] processes =
            [
                new(new ProcessKey(100, 50_100), 0, "explorer.exe", null, tick * 8, 10, 100, 8, 1, 20L * 1024 * 1024, 30L * 1024 * 1024, 40L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, true),
                new(new ProcessKey(200, 50_200), 0, "msedge.exe", null, tick * 6, 12, 100, 8, 1, 30L * 1024 * 1024, 40L * 1024 * 1024, 50L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, true),
                new(new ProcessKey(201, 50_201), 200, "msedge.exe", null, tick * 3, 8, 100, 8, 1, 10L * 1024 * 1024, 14L * 1024 * 1024, 18L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, false),
                new(new ProcessKey(300, 50_300), 0, "svchost.exe", null, tick * 2, 6, 100, 8, 1, 8L * 1024 * 1024, 12L * 1024 * 1024, 16L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, false),
                new(new ProcessKey(400, 50_400), 0, "QQPCTray.exe", null, tick, 4, 100, 8, 1, 5L * 1024 * 1024, 7L * 1024 * 1024, 9L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, false, Is32Bit: true),
            ];
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                CpuSystemMetrics.Unavailable,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _calls)));
        }
    }

    private sealed class NamingMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            ProcessMetadata? metadata = key.Pid switch
            {
                100 => new ProcessMetadata(key, @"C:\Windows\explorer.exe", "explorer.exe", "User", "S-1-5-21-1", "Microsoft", "有效", false, null, "Windows 资源管理器", "Microsoft Windows Operating System", "Windows 资源管理器", "Windows 资源管理器"),
                200 => new ProcessMetadata(key, @"C:\Edge\msedge.exe", "msedge.exe", "User", "S-1-5-21-1", "Microsoft", "有效", false, null, "Microsoft Edge", "Microsoft Edge", "Microsoft Edge", "Microsoft Edge"),
                201 => new ProcessMetadata(key, @"C:\Edge\msedge.exe", "msedge.exe --type=gpu-process --field-trial-handle=1", "User", "S-1-5-21-1", "Microsoft", "有效", false, null, "Microsoft Edge", "Microsoft Edge", "GPU 进程", "Microsoft Edge"),
                300 => new ProcessMetadata(key, @"C:\Windows\System32\svchost.exe", "svchost.exe", "SYSTEM", "S-1-5-18", "Microsoft", "有效", true, null, "Windows 服务主进程", "Microsoft Windows Operating System", "服务主机: Diagnostic Policy Service", "服务主机: Diagnostic Policy Service"),
                400 => new ProcessMetadata(key, @"C:\Tencent\QQPCTray.exe", "QQPCTray.exe", "User", "S-1-5-21-1", "Tencent", "有效", false, null, "腾讯电脑管家", "腾讯电脑管家", "腾讯电脑管家", "腾讯电脑管家"),
                _ => null,
            };
            return ValueTask.FromResult(metadata is null
                ? Result<ProcessMetadata>.Failure(WinTaskErrorCodes.ProcessGone, "gone", "metadata")
                : Result<ProcessMetadata>.Success(metadata));
        }
    }

    private sealed class MainProgramMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            ProcessMetadata? metadata = key.Pid switch
            {
                100 => new ProcessMetadata(key, @"C:\Apps\ZCode.exe", "ZCode.exe", "User", "S-1-5-21-1", "ZCode", "有效", false, null, "ZCode", "ZCode", "ZCode", "ZCode"),
                200 => new ProcessMetadata(key, @"C:\Apps\magpie.exe", "magpie.exe", "User", "S-1-5-21-1", "Oven", "有效", false, null, "magpie", "magpie", "magpie", "magpie"),
                201 => new ProcessMetadata(key, @"C:\Apps\magpie-bun.exe", "magpie-bun.exe run --preload app.js", "User", "S-1-5-21-1", "Oven", "有效", false, null, "Bun", "Bun", "Bun", "Bun"),
                _ => null,
            };
            return ValueTask.FromResult(metadata is null
                ? Result<ProcessMetadata>.Failure(WinTaskErrorCodes.ProcessGone, "gone", "metadata")
                : Result<ProcessMetadata>.Success(metadata));
        }
    }

    private sealed class PackagedProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(uint pid, uint parent, string name, string path, bool visible, long cpuTicks) =>
            new(
                new ProcessKey(pid, 60_000 + pid),
                parent,
                name,
                path,
                cpuTicks,
                4,
                100,
                8,
                1,
                16L * 1024 * 1024,
                20L * 1024 * 1024,
                24L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long tick = _calls * 1_000_000L;
            RawProcessSample[] processes =
            [
                Sample(100, 0, "CalcApp.exe", @"C:\Program Files\WindowsApps\Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe\CalcApp.exe", true, tick * 4),
                Sample(101, 100, "CalcHelper.exe", @"C:\Program Files\WindowsApps\Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe\CalcHelper.exe", false, tick * 2),
            ];
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                CpuSystemMetrics.Unavailable,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _calls)));
        }
    }

    private sealed class GatedPackageMetadataResolver : IProcessMetadataResolver
    {
        private readonly TaskCompletionSource<bool> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _gate.TrySetResult(true);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public async ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            string path = key.Pid == 100
                ? @"C:\Program Files\WindowsApps\Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe\CalcApp.exe"
                : @"C:\Program Files\WindowsApps\Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe\CalcHelper.exe";
            var metadata = new ProcessMetadata(
                key,
                Path: path,
                CommandLine: key.Pid == 100 ? "CalcApp.exe" : "CalcHelper.exe",
                UserName: "User",
                UserSid: "S-1-5-21-1",
                Publisher: "Contoso",
                Signature: "有效",
                IsElevated: false,
                HasVisibleWindow: key.Pid == 100,
                FileDescription: "计算器",
                ProductName: "Contoso Calculator",
                DisplayName: "计算器",
                ApplicationName: "计算器",
                PackageFullName: "Contoso.Calc_1.0.0.0_x64__8wekyb3d8bbwe",
                PackageFamilyName: "Contoso.Calc_8wekyb3d8bbwe",
                ApplicationUserModelId: "Contoso.Calc_8wekyb3d8bbwe!App",
                PackageIsMultiApp: false,
                PackageDisplayName: "计算器",
                PackageLogoPath: null);
            return Result<ProcessMetadata>.Success(metadata);
        }
    }

    private sealed class QqProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(uint pid, uint parent, string name, string path, bool visible, long cpuTicks, int session = 1) =>
            new(
                new ProcessKey(pid, 50_000 + pid),
                parent,
                name,
                path,
                cpuTicks,
                4,
                100,
                8,
                session,
                16L * 1024 * 1024,
                20L * 1024 * 1024,
                24L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long tick = _calls * 1_000_000L;
            RawProcessSample[] processes =
            [
                Sample(700, 1352, "QQPCRTP.exe", "", false, tick, session: 0),
                Sample(701, 700, "QQPCTray.exe", @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\QQPCTray.exe", false, tick * 2),
                Sample(702, 701, "MiniHomePagePro.exe", @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\MiniHomePagePro.exe", true, tick * 3),
                Sample(703, 701, "lmg.exe", @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\lmg.exe", false, tick * 4),
                Sample(704, 701, "WeChatOCR.exe", @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\WeChatOCR.exe", false, tick * 5),
            ];
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes, CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _calls)));
        }
    }

    private sealed class QqMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ResolveAsync(key, null, cancellationToken);

        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
        {
            const string QqDir = @"C:\Program Files (x86)\Tencent\QQPCMgr\18.3.31342.208\";
            ProcessMetadata? metadata = key.Pid switch
            {
                701 => new ProcessMetadata(key, QqDir + "QQPCTray.exe", "QQPCTray.exe", "User", "S-1-5-21-1", "Tencent", "有效", false, null, "腾讯电脑管家", "腾讯电脑管家", "腾讯电脑管家", "腾讯电脑管家"),
                702 => new ProcessMetadata(key, QqDir + "MiniHomePagePro.exe", "MiniHomePagePro.exe", "User", "S-1-5-21-1", "Tencent", "有效", false, null, "腾讯电脑管家-电脑实时状态", "腾讯电脑管家-电脑实时状态", "腾讯电脑管家-电脑实时状态", "腾讯电脑管家-电脑实时状态"),
                703 => new ProcessMetadata(key, QqDir + "lmg.exe", "lmg.exe", "User", "S-1-5-21-1", "Tencent", "有效", false, null, "腾讯电脑管家-本地模型工具", "腾讯电脑管家-本地模型工具", "腾讯电脑管家-本地模型工具", "腾讯电脑管家-本地模型工具"),
                704 => new ProcessMetadata(key, QqDir + "WeChatOCR.exe", "WeChatOCR.exe", "User", "S-1-5-21-1", "Tencent", "有效", false, null, "TencentOCR", "TencentOCR", "TencentOCR", "TencentOCR"),
                _ => null,
            };
            return ValueTask.FromResult(metadata is null
                ? Result<ProcessMetadata>.Failure(WinTaskErrorCodes.AccessDenied, "denied", "metadata")
                : Result<ProcessMetadata>.Success(metadata));
        }
    }

    private sealed class TreeProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(uint pid, uint parent, string name, string path, bool visible, long cpuTicks) =>
            new(
                new ProcessKey(pid, 50_000 + pid),
                parent,
                name,
                path,
                cpuTicks,
                4,
                100,
                8,
                1,
                16L * 1024 * 1024,
                20L * 1024 * 1024,
                24L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long tick = _calls * 1_000_000L;
            var processes = new List<RawProcessSample>
            {
                Sample(100, 0, "ZCode.exe", @"C:\Apps\ZCode.exe", true, tick * 10),
                Sample(101, 100, "node.exe", @"C:\Apps\node.exe", false, tick * 6),
                Sample(102, 101, "conhost.exe", @"C:\Windows\System32\conhost.exe", false, tick),
                Sample(200, 0, "magpie.exe", @"C:\Apps\magpie.exe", true, tick * 12),
                Sample(201, 200, "magpie-bun.exe", @"C:\Apps\magpie-bun.exe", false, tick * 4),
                Sample(300, 0, "explorer.exe", @"C:\Windows\explorer.exe", true, tick * 3),
                Sample(301, 300, "childapp.exe", @"C:\Apps\childapp.exe", true, tick * 5),
                Sample(302, 300, "startupapp.exe", @"C:\Apps\startupapp.exe", false, tick * 2),
                Sample(400, 0, "svchost.exe", @"C:\Windows\System32\svchost.exe", false, tick),
                Sample(500, 0, "ping.exe", @"C:\Windows\System32\ping.exe", false, tick),
            };
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(12.5, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(4100, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Registry),
                Cores = [new CpuCoreSample(0, 25, 4100), new CpuCoreSample(1, 75, 4050), new CpuCoreSample(2, 50, 3900), new CpuCoreSample(3, 0, 3850)],
                NumaNodes = [new CpuNumaNodeSample(0, 50)],
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(8L * 1024 * 1024 * 1024, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid(5L * 1024 * 1024 * 1024, MetricSource.Win32),
                UsedBytes = MetricValue<long>.Valid(3L * 1024 * 1024 * 1024, MetricSource.Win32),
                CompressedBytes = MetricValue<long>.Valid(512L * 1024 * 1024, MetricSource.Win32),
                HardwareReservedBytes = MetricValue<long>.Valid(256L * 1024 * 1024, MetricSource.Win32),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes.ToArray(), cpu, memory, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _calls)));
        }
    }

    private sealed class FoldSectionsProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(uint pid, uint parent, string name, string path, bool visible, long cpuTicks) =>
            new(
                new ProcessKey(pid, 70_000 + pid),
                parent,
                name,
                path,
                cpuTicks,
                4,
                100,
                8,
                1,
                8L * 1024 * 1024,
                10L * 1024 * 1024,
                12L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long tick = _calls * 1_000_000L;
            var processes = new List<RawProcessSample>
            {
                Sample(1000, 0, "alpha.exe", @"C:\Apps\alpha.exe", true, tick * 4),
                Sample(1001, 1000, "alpha.exe", @"C:\Apps\alpha.exe", false, tick),
                Sample(2000, 0, "beta.exe", @"C:\Apps\beta.exe", false, tick * 3),
                Sample(2001, 2000, "beta.exe", @"C:\Apps\beta.exe", false, tick),
                Sample(3000, 0, "winproc.exe", @"C:\Windows\System32\winproc.exe", false, tick * 2),
                Sample(3001, 3000, "winproc.exe", @"C:\Windows\System32\winproc.exe", false, tick),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes.ToArray(),
                CpuSystemMetrics.Unavailable,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _calls)));
        }
    }

    private sealed class StaleProcessSource : IProcessSnapshotSource
    {
        public long TimestampUnixMs { get; set; } = DateTimeOffset.UtcNow.AddSeconds(-10).ToUnixTimeMilliseconds();

        private int _calls;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            var processes = new List<RawProcessSample>
            {
                new(new ProcessKey(100, 1000), 0, "notepad.exe", @"C:\Windows\notepad.exe", _calls * 10_000_000L, 4, 100, 8, 1, 64L * 1024 * 1024, 70L * 1024 * 1024, 80L * 1024 * 1024, _calls * 1000, 0, 0, 0, 0, 0, false, false, false, true),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes.ToArray(), CpuSystemMetrics.Unavailable, MemorySystemMetrics.Unavailable, TimestampUnixMs, _calls)));
        }
    }

    private sealed class IncrementalStatsProcessSource(HeadlessTimeProvider time) : IProcessSnapshotSource
    {
        private static readonly long[] s_cpu500 = [1_000_000, 2_000_000, 6_000_000, 7_000_000];
        private static readonly long[] s_cpu501 = [500_000, 1_000_000, 3_000_000, 3_500_000];
        private int _call;

        private static RawProcessSample Sample(uint pid, long creation, string name, long cpuTicks, bool visible) =>
            new(
                new ProcessKey(pid, creation),
                0,
                name,
                @"C:\Apps\demo.exe",
                cpuTicks,
                4,
                100,
                8,
                1,
                32L * 1024 * 1024,
                40L * 1024 * 1024,
                48L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _call++;
            int index = Math.Min(_call - 1, s_cpu500.Length - 1);
            RawProcessSample[] processes =
            [
                Sample(500, 5000, "demo.exe", s_cpu500[index], visible: true),
                Sample(501, 5001, "demo-helper.exe", s_cpu501[index], visible: false),
            ];
            int usedGb = _call switch { 1 => 2, 2 => 3, _ => 4 };
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 2,
                TotalPercent = MetricValue<double>.Valid(_call switch { 1 => 10, 2 => 20, _ => 60 }, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Registry),
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(8L * 1024 * 1024 * 1024, MetricSource.Win32),
                UsedBytes = MetricValue<long>.Valid(usedGb * 1024L * 1024 * 1024, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid((8L - usedGb) * 1024 * 1024 * 1024, MetricSource.Win32),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                memory,
                time.GetUtcNow().ToUnixTimeMilliseconds(),
                (long)_call)));
        }
    }

    private sealed class RealtimeStatsProcessSource : IProcessSnapshotSource
    {
        private int _call;

        private static RawProcessSample Sample(uint pid, int threads, int handles, long cpuTicks) =>
            new(
                new ProcessKey(pid, 60_000 + pid),
                0,
                "stats.exe",
                @"C:\stats.exe",
                cpuTicks,
                threads,
                handles,
                8,
                1,
                32L * 1024 * 1024,
                40L * 1024 * 1024,
                48L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                true);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _call++;
            RawProcessSample[] processes = _call switch
            {
                1 => [Sample(100, 111, 1111, 1_000_000)],
                2 => [Sample(100, 222, 2222, 2_000_000), Sample(101, 333, 3333, 3_000_000)],
                _ => [Sample(100, 444, 4444, 3_000_000), Sample(101, 555, 5555, 4_000_000), Sample(102, 666, 6666, 5_000_000)],
            };
            long totalMemory = 8L * 1024 * 1024 * 1024;
            long usedGb = _call == 1 ? 1 : _call == 2 ? 2 : 3;
            long usedBytes = usedGb * 1024L * 1024 * 1024;
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 2,
                PhysicalCoreCount = 1,
                TotalPercent = MetricValue<double>.Valid(_call == 1 ? 10 : _call == 2 ? 55 : 77, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(_call == 1 ? 3200 : _call == 2 ? 4250 : 3900, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3000, MetricSource.Registry),
                Cores = [new CpuCoreSample(0, 25, 4100), new CpuCoreSample(1, 75, 4050)],
                UptimeSeconds = 3599 + _call,
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(totalMemory, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid(totalMemory - usedBytes, MetricSource.Win32),
                UsedBytes = MetricValue<long>.Valid(usedBytes, MetricSource.Win32),
                CompressedBytes = MetricValue<long>.Valid(_call * 100L * 1024 * 1024, MetricSource.Win32),
                CommitTotalBytes = MetricValue<long>.Valid((_call + 1L) * 1024 * 1024 * 1024, MetricSource.Win32),
                CommitLimitBytes = MetricValue<long>.Valid(16L * 1024 * 1024 * 1024, MetricSource.Win32),
                CachedBytes = MetricValue<long>.Valid(_call * 128L * 1024 * 1024, MetricSource.Win32),
                PagedPoolBytes = MetricValue<long>.Valid(_call * 16L * 1024 * 1024, MetricSource.Win32),
                NonPagedPoolBytes = MetricValue<long>.Valid(_call * 8L * 1024 * 1024, MetricSource.Win32),
                HardwareReservedBytes = MetricValue<long>.Valid(64L * 1024 * 1024, MetricSource.Win32),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                memory,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _call)));
        }
    }

    private sealed class ChangingCoresProcessSource : IProcessSnapshotSource
    {
        private int _call;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _call++;
            double total = _call switch { 1 => 25, 2 => 75, 3 => 40, _ => 60 };
            double core0 = _call switch { 1 => 25, 2 => 75, 3 => 40, _ => 50 };
            double core1 = _call switch { 1 => 50, 2 => 10, 3 => 60, _ => 50 };
            double core0Freq = _call switch { 1 => 4000, 2 => 4250, 3 => 4200, _ => 4100 };
            double core1Freq = _call switch { 1 => 4000, 2 => 4300, 3 => 4100, _ => 4050 };
            double numa0 = _call switch { 1 => 30, 2 => 60, 3 => 15, _ => 50 };
            double numa1 = _call switch { 1 => 40, 2 => 20, 3 => 85, _ => 50 };
            RawProcessSample[] processes =
            [
                new(new ProcessKey(100, 1000), 0, "core.exe", @"C:\core.exe", _call * 1_000_000, 8, 100, 8, 1, 32L * 1024 * 1024, 40L * 1024 * 1024, 48L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, true),
            ];
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 2,
                PhysicalCoreCount = 1,
                TotalPercent = MetricValue<double>.Valid(total, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(core0Freq, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3200, MetricSource.Registry),
                Cores = [new CpuCoreSample(0, core0, core0Freq), new CpuCoreSample(1, core1, core1Freq)],
                NumaNodes = [new CpuNumaNodeSample(0, numa0), new CpuNumaNodeSample(1, numa1)],
                ProcessCount = 1,
                ThreadCount = 8,
                HandleCount = 100,
                UptimeSeconds = 60 + _call,
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _call)));
        }
    }

    private sealed class CpuStatsProcessSource : IProcessSnapshotSource
    {
        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            RawProcessSample[] processes =
            [
                new(new ProcessKey(100, 1000), 0, "stats.exe", @"C:\stats.exe", 10_000_000, 12525, 213999, 8, 1, 64L * 1024 * 1024, 80L * 1024 * 1024, 90L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, true),
            ];
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 40,
                PhysicalCoreCount = 20,
                TotalPercent = MetricValue<double>.Valid(12.4, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(3530, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3200, MetricSource.Registry),
                UptimeSeconds = 130_000,
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                1)));
        }
    }

    private sealed class ManyProcessSource : IProcessSnapshotSource
    {
        private readonly int _count;

        public ManyProcessSource(int count = 24)
        {
            _count = Math.Max(1, count);
        }

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            var processes = new List<RawProcessSample>(_count);
            for (int i = 0; i < _count; i++)
            {
                int last = _count - 1;
                uint pid = (uint)(800 + i);
                string name = i == last ? "ZetaUnicorn.exe" : string.Create(CultureInfo.InvariantCulture, $"bulk{i:00}.exe");
                string path = i == last
                    ? @"C:\Program Files\ZetaLab\Unicorn\ZetaUnicorn.exe"
                    : string.Create(CultureInfo.InvariantCulture, $@"C:\Apps\Bulk\bulk{i:00}.exe");
                processes.Add(new RawProcessSample(
                    new ProcessKey(pid, 1000 + i),
                    0,
                    name,
                    path,
                    (i + 1) * 1_000_000L,
                    4,
                    100,
                    8,
                    1,
                    16L * 1024 * 1024,
                    20L * 1024 * 1024,
                    24L * 1024 * 1024,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    false,
                    false,
                    false,
                    i == last,
                    UserName: i == last ? "ZetaOwnerX" : null));
            }

            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes.ToArray(),
                CpuSystemMetrics.Unavailable,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                1)));
        }
    }

    private sealed class IdleProcessSource(HeadlessTimeProvider time) : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(ProcessKey key, string name, string? path, long cpuTicks, bool visible) =>
            new(
                key,
                0,
                name,
                path,
                cpuTicks,
                4,
                100,
                8,
                1,
                32L * 1024 * 1024,
                40L * 1024 * 1024,
                48L * 1024 * 1024,
                0,
                0,
                0,
                0,
                0,
                0,
                key.Pid == 0,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            long scale = _calls == 1 ? 0 : 1;
            RawProcessSample[] processes =
            [
                Sample(new ProcessKey(0, 0), "System Idle Process", null, 38_000_000L * scale, false),
                Sample(new ProcessKey(100, 1000), "ZCode.exe", @"C:\Apps\ZCode\ZCode.exe", 1_600_000L * scale, true),
                Sample(new ProcessKey(200, 2000), "worker.exe", @"C:\Apps\Worker\worker.exe", 400_000L * scale, false),
            ];
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(5, MetricSource.NtSnapshot),
                ProcessCount = 2,
                CurrentFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Registry),
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(8L * 1024 * 1024 * 1024, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid(5L * 1024 * 1024 * 1024, MetricSource.Win32),
                UsedBytes = MetricValue<long>.Valid(3L * 1024 * 1024 * 1024, MetricSource.Win32),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                cpu,
                memory,
                time.GetUtcNow().ToUnixTimeMilliseconds(),
                _calls)));
        }
    }

    private sealed class ExitingProcessSource : IProcessSnapshotSource
    {
        public bool IncludeDemo { get; set; } = true;

        public bool IncludePing { get; set; } = true;

        private long _cpu;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _cpu += 1_000_000;
            var processes = new List<RawProcessSample>(2);
            if (IncludeDemo)
            {
                processes.Add(new RawProcessSample(
                    new ProcessKey(100, 1000),
                    0,
                    "demo.exe",
                    @"C:\Tools\demo.exe",
                    _cpu,
                    4,
                    10,
                    8,
                    1,
                    64L * 1024 * 1024,
                    70L * 1024 * 1024,
                    80L * 1024 * 1024,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    false,
                    false,
                    false,
                    false));
            }

            if (IncludePing)
            {
                processes.Add(new RawProcessSample(
                    new ProcessKey(300, 3000),
                    0,
                    "ping.exe",
                    null,
                    _cpu / 2,
                    2,
                    5,
                    8,
                    1,
                    4L * 1024 * 1024,
                    5L * 1024 * 1024,
                    6L * 1024 * 1024,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    false,
                    false,
                    false,
                    false));
            }

            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(5, MetricSource.NtSnapshot),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes.ToArray(),
                cpu,
                MemorySystemMetrics.Unavailable,
                1_700_000_000_000 + _cpu,
                _cpu)));
        }
    }

    private sealed class SimpleProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            var processes = new List<RawProcessSample>
            {
                new(new ProcessKey(100, 1000), 0, "notepad.exe", @"C:\Windows\notepad.exe", _calls * 10_000_000L, 4, 100, 8, 1, 64L * 1024 * 1024, 70L * 1024 * 1024, 80L * 1024 * 1024, _calls * 1000, 0, 0, 0, 0, 0, false, false, false, true),
                new(new ProcessKey(200, 2000), 100, "dwm.exe", null, _calls * 5_000_000L, 8, 200, 13, 1, 32L * 1024 * 1024, 40L * 1024 * 1024, 50L * 1024 * 1024, 0, 0, 0, 0, 0, 0, true, false, false, true),
                new(new ProcessKey(300, 3000), 0, "ping.exe", null, _calls * 1_000_000L, 2, 50, 8, 1, 4L * 1024 * 1024, 5L * 1024 * 1024, 6L * 1024 * 1024, 0, 0, 0, 0, 0, 0, false, false, false, false),
            };
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = 4,
                PhysicalCoreCount = 4,
                TotalPercent = MetricValue<double>.Valid(12.5, MetricSource.NtSnapshot),
                CurrentFrequencyMhz = MetricValue<double>.Valid(4100, MetricSource.Win32),
                BaseFrequencyMhz = MetricValue<double>.Valid(3600, MetricSource.Registry),
                Cores = [new CpuCoreSample(0, 25, 4100), new CpuCoreSample(1, 75, 4050), new CpuCoreSample(2, 50, 3900), new CpuCoreSample(3, 0, 3850)],
                NumaNodes = [new CpuNumaNodeSample(0, 50)],
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(8L * 1024 * 1024 * 1024, MetricSource.Win32),
                AvailableBytes = MetricValue<long>.Valid(5L * 1024 * 1024 * 1024, MetricSource.Win32),
                UsedBytes = MetricValue<long>.Valid(3L * 1024 * 1024 * 1024, MetricSource.Win32),
                CompressedBytes = MetricValue<long>.Valid(512L * 1024 * 1024, MetricSource.Win32),
                ModifiedBytes = MetricValue<long>.Valid(256L * 1024 * 1024, MetricSource.Win32),
                StandbyBytes = MetricValue<long>.Valid(4L * 1024 * 1024 * 1024, MetricSource.Win32),
                FreeBytes = MetricValue<long>.Valid(1L * 1024 * 1024 * 1024, MetricSource.Win32),
                HardwareReservedBytes = MetricValue<long>.Valid(256L * 1024 * 1024, MetricSource.Win32),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes.ToArray(), cpu, memory, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _calls)));
        }
    }

    private sealed class SimpleActionService : IProcessActionService
    {
        public List<ProcessCommand> Commands { get; } = [];

        public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            return ValueTask.FromResult(CommandOutcome.Ok("done"));
        }
    }

    private sealed class SimplePrivilegeBroker : IPrivilegeBroker
    {
        public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(Result<bool>.Success(false));

        public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok("elevated"));
    }

    private sealed class SimpleMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessMetadata>.Success(new ProcessMetadata(key, @"C:\Windows\notepad.exe", "notepad.exe", "User", "S-1-5-21-1", "Microsoft", "有效", false, true)));
    }

    private sealed class SimpleHardwareSource : IHardwareInfoSource
    {
        public ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HardwareOverview>.Success(new HardwareOverview
            {
                CollectedAtUnixMs = 1,
                Cpu = new CpuHardwareInfo { Name = "Test CPU", Manufacturer = "Test", PhysicalCores = 4, LogicalProcessors = 8 },
                Memory = new MemoryHardwareInfo { TotalBytes = 8L * 1024 * 1024 * 1024 },
            }));
    }

    private sealed class MemorySettingsStore : ISettingsStore
    {
        private AppSettings _settings = new();

        public AppSettings Load() => _settings;

        public ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return ValueTask.FromResult(Result<AppSettings>.Success(settings));
        }
    }

    private sealed class DelayedSettingsStore : ISettingsStore
    {
        private readonly Lock _gate = new();

        public TaskCompletionSource? Gate { get; set; }

        public List<WinTask.Domain.AppTheme> SavedThemes { get; } = [];

        public AppSettings Load() => new();

        public async ValueTask<Result<AppSettings>> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            // Snapshot the theme synchronously, matching SettingsStore's immutable capture contract.
            WinTask.Domain.AppTheme captured = settings.Appearance.Theme;
            lock (_gate)
            {
                SavedThemes.Add(captured);
            }

            TaskCompletionSource? gate = Gate;
            if (gate is not null)
            {
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return Result<AppSettings>.Success(settings);
        }
    }

    private sealed class FakeServiceStore : IServiceStore
    {
        public List<ServiceInfo> Items { get; } = [];

        public List<string> Calls { get; } = [];

        public ValueTask<Result<IReadOnlyList<ServiceInfo>>> QueryAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ServiceInfo>>.Success(Items.ToArray()));

        public ValueTask<CommandOutcome> StartAsync(string name, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with { Status = ServiceState.Running, Pid = 4321 }, "start");

        public ValueTask<CommandOutcome> StopAsync(string name, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with { Status = ServiceState.Stopped, Pid = null }, "stop");

        public ValueTask<CommandOutcome> RestartAsync(string name, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with { Status = ServiceState.Running, Pid = 4321 }, "restart");

        public ValueTask<CommandOutcome> PauseAsync(string name, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with { Status = ServiceState.Paused }, "pause");

        public ValueTask<CommandOutcome> ResumeAsync(string name, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with { Status = ServiceState.Running }, "resume");

        public ValueTask<CommandOutcome> SetStartTypeAsync(string name, ServiceStartTypeOption option, CancellationToken cancellationToken = default) =>
            Mutate(name, item => item with
            {
                StartType = option switch
                {
                    ServiceStartTypeOption.Automatic or ServiceStartTypeOption.AutomaticDelayed => ServiceStartType.Automatic,
                    ServiceStartTypeOption.Disabled => ServiceStartType.Disabled,
                    _ => ServiceStartType.Manual,
                },
                DelayedAutoStart = option == ServiceStartTypeOption.AutomaticDelayed,
            }, "start-type");

        public ValueTask<CommandOutcome> DeleteAsync(string name, CancellationToken cancellationToken = default)
        {
            Calls.Add("delete");
            Items.RemoveAll(item => item.Name == name);
            return ValueTask.FromResult(CommandOutcome.Ok("服务已删除"));
        }

        private ValueTask<CommandOutcome> Mutate(string name, Func<ServiceInfo, ServiceInfo> update, string call)
        {
            Calls.Add(call);
            int index = Items.FindIndex(item => item.Name == name);
            if (index >= 0)
            {
                Items[index] = update(Items[index]);
            }

            return ValueTask.FromResult(CommandOutcome.Ok());
        }
    }

    private sealed class FakeStartupStore : IStartupStore
    {
        public List<StartupItem> Items { get; } = [];

        public List<string> Calls { get; } = [];

        public double? LastBiosSeconds => null;

        public ValueTask<Result<IReadOnlyList<StartupItem>>> QueryAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<StartupItem>>.Success(Items.ToArray()));

        public ValueTask<CommandOutcome> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default)
        {
            Calls.Add((enabled ? "enable:" : "disable:") + item.Id);
            int index = Items.FindIndex(candidate => candidate.Id == item.Id);
            if (index >= 0)
            {
                Items[index] = Items[index] with { IsEnabled = enabled };
            }

            return ValueTask.FromResult(CommandOutcome.Ok());
        }

        public ValueTask<CommandOutcome> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default)
        {
            Calls.Add("delete:" + item.Id);
            Items.RemoveAll(candidate => candidate.Id == item.Id);
            return ValueTask.FromResult(CommandOutcome.Ok("已删除启动项"));
        }
    }

    private sealed class FakeConnectionStore : IConnectionStore
    {
        public List<ConnectionInfo> Items { get; } = [];

        public List<string> Disconnected { get; } = [];

        public ValueTask<Result<IReadOnlyList<ConnectionInfo>>> QueryAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ConnectionInfo>>.Success(Items.ToArray()));

        public ValueTask<CommandOutcome> DisconnectAsync(ConnectionInfo connection, CancellationToken cancellationToken = default)
        {
            Disconnected.Add(connection.Id);
            Items.RemoveAll(item => item.Id == connection.Id);
            return ValueTask.FromResult(CommandOutcome.Ok("已断开连接"));
        }
    }

    private sealed class FakeOccupancyProbe : IFileOccupancyProbe
    {
        public FileOccupancyResult Result { get; set; } = new("C:\\temp\\a.txt", Array.Empty<FileOccupant>(), false, false, Array.Empty<string>(), null);

        public ValueTask<Result<FileOccupancyResult>> QueryAsync(string path, bool includeChildren, bool allowHandleScan, IProgress<FileOccupancyProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            progress?.Report(new FileOccupancyProgress("restart-manager", 20));
            progress?.Report(new FileOccupancyProgress("done", 100));
            return ValueTask.FromResult(Result<FileOccupancyResult>.Success(Result));
        }
    }

    private sealed class FakeWindowService : IWindowService
    {
        public List<WindowInfo> Windows { get; } = [];

        public WindowInfo? PickResult { get; set; }

        public List<WindowActionKind> Actions { get; } = [];

        public ValueTask<Result<IReadOnlyList<WindowInfo>>> QueryForProcessAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<WindowInfo>>.Success(Windows.FindAll(window => window.OwnerKey.Equals(key))));

        public ValueTask<Result<WindowInfo?>> PickWindowAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<WindowInfo?>.Success(PickResult));

        public ValueTask<CommandOutcome> ActAsync(WindowInfo window, WindowActionKind action, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return ValueTask.FromResult(CommandOutcome.Ok("窗口操作完成"));
        }
    }

    private sealed class FakeAdvancedService : IProcessAdvancedService
    {
        public ProcessAdvancedOptions Options { get; set; } = new(new ProcessKey(100, 1000), 0b1111, 4, IoPriorityLevel.Normal, 5, Array.Empty<int>(), Array.Empty<int>(), false);

        public List<string> Calls { get; } = [];

        public ulong? LastAffinity { get; private set; }

        public ValueTask<Result<ProcessAdvancedOptions>> QueryAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessAdvancedOptions>.Success(Options with { Key = key }));

        public ValueTask<CommandOutcome> SetAffinityAsync(ProcessKey key, ulong affinityMask, CancellationToken cancellationToken = default)
        {
            Calls.Add("affinity");
            LastAffinity = affinityMask;
            return ValueTask.FromResult(CommandOutcome.Ok());
        }

        public ValueTask<CommandOutcome> SetIoPriorityAsync(ProcessKey key, IoPriorityLevel level, CancellationToken cancellationToken = default)
        {
            Calls.Add("io");
            return ValueTask.FromResult(CommandOutcome.Ok());
        }

        public ValueTask<CommandOutcome> SetMemoryPriorityAsync(ProcessKey key, int memoryPriority, CancellationToken cancellationToken = default)
        {
            Calls.Add("memory");
            return ValueTask.FromResult(CommandOutcome.Ok());
        }

        public ValueTask<CommandOutcome> SetCpuSetsAsync(ProcessKey key, IReadOnlyList<int> cpuSets, CancellationToken cancellationToken = default)
        {
            Calls.Add("cpusets");
            return ValueTask.FromResult(CommandOutcome.Ok());
        }
    }

    [Test]
    public async Task ServicesPage_loads_filters_runs_actions_and_opens_detail()
    {
        var store = new FakeServiceStore();
        store.Items.Add(new ServiceInfo("Spooler", "Print Spooler", "打印后台处理服务", ServiceState.Running, ServiceStartType.Automatic, false, 120, "LocalSystem", @"C:\Windows\System32\spoolsv.exe", "打印", ["RpcSs"], ["TestSvc"], true, true));
        store.Items.Add(new ServiceInfo("TestSvc", "测试服务", "测试描述", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", @"C:\test.exe", "测试", [], [], true, false));
        AppRuntime runtime = CreateRuntime(services: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("Print Spooler").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("测试服务").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("运行中").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => e.GetAttribute("aria-label") == "服务").Count).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-svc-icon-fallback")).Count).IsEqualTo(2).Because("services without a resolved icon use the neutral server icon instead of a generated letter");

        model.SetServiceFilter(ServiceStatusFilter.Stopped);
        host.RunFrames();
        string filtered = host.Root.RootElement.TextContent;
        await Assert.That(filtered).Contains("测试服务").WithComparison(StringComparison.Ordinal);
        await Assert.That(filtered).DoesNotContain("Print Spooler").WithComparison(StringComparison.Ordinal);

        ServiceInfo stopped = store.Items[1];
        model.RequestServiceAction(stopped, ServiceActionKind.Start);
        for (int i = 0; i < 40 && !store.Calls.Contains("start"); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Calls).Contains("start");
        await Assert.That(store.Items[1].Status).IsEqualTo(ServiceState.Running);

        model.SetServiceFilter(ServiceStatusFilter.All);
        ServiceInfo spooler = store.Items[0];
        model.RequestServiceAction(spooler, ServiceActionKind.Stop);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        await Assert.That(model.Ui.Peek().ActionConfirm!.Message).Contains("受保护");
        model.ConfirmActionPending();
        for (int i = 0; i < 40 && !store.Calls.Contains("stop"); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Calls).Contains("stop");

        model.OpenServiceDetail(store.Items[1]);
        host.RunFrames(10);
        string sheet = host.Root.RootElement.TextContent;
        await Assert.That(sheet).Contains("依赖的服务").WithComparison(StringComparison.Ordinal);
        await Assert.That(sheet).Contains("登录身份").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task ServicesPage_virtualizes_large_lists_and_recycles_rows_on_scroll()
    {
        var store = new FakeServiceStore();
        for (int i = 0; i < 240; i++)
        {
            store.Items.Add(new ServiceInfo(
                string.Create(CultureInfo.InvariantCulture, $"Svc{i:000}"),
                string.Create(CultureInfo.InvariantCulture, $"Service {i:000}"),
                "desc",
                ServiceState.Running,
                ServiceStartType.Automatic,
                false,
                (uint)(1000 + i),
                "LocalSystem",
                @"C:\Windows\System32\svchost.exe",
                "Group",
                [],
                [],
                false,
                true));
        }

        AppRuntime runtime = CreateRuntime(services: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);

        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(rows.Count).IsBetween(1, 80).Because("only visible rows plus overscan are mounted");
        await Assert.That(rows.Count).IsLessThan(240);

        Element scroll = host.FindAll(e => HasClassToken(e, "wt-mt-scroll")).First();
        scroll.ScrollController.JumpTo(0, 32d * 200);
        host.RunFrames(20);
        string visible = host.Root.RootElement.TextContent;
        await Assert.That(visible).Contains("Service 200").WithComparison(StringComparison.Ordinal);
        await Assert.That(visible).DoesNotContain("Service 000").WithComparison(StringComparison.Ordinal);
        rows = host.FindAll(e => HasClassToken(e, "wt-mt-row"));
        await Assert.That(rows.Count).IsBetween(1, 80);

        model.SelectOnlyService("Svc239", ensureVisible: true);
        host.RunFrames(30);
        await Assert.That(host.Root.RootElement.TextContent).Contains("Service 239").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task StartupPage_header_resizer_resizes_live_and_persists_without_horizontal_scroll()
    {
        var store = new FakeStartupStore();
        store.Items.Add(new StartupItem("browser", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\browser.exe\"", @"C:\browser.exe", false, false, "HKCU\\Run"));
        store.Items.Add(new StartupItem("pkg", "Packaged App", null, null, true, StartupLocationKind.AppPackage, "pkg!task", null, false, false, "PFN"));
        AppRuntime runtime = CreateRuntime(startup: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 960, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);

        Element scroll = await Assert.That(host.FindAll(e => HasClass(e, "wt-mt-scroll"))).HasSingleItem();
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d);

        Element publisherHeader = host.FindAll(e => HasClass(e, "wt-mt-hcell")).First(e => e.TextContent.StartsWith("发布者", StringComparison.Ordinal));
        Element resizer = publisherHeader.Children.First(e => HasClass(e, "wt-mt-resizer"));
        Rect before = publisherHeader.GetBoundingClientRect();
        Rect handle = resizer.GetBoundingClientRect();
        double x = handle.Left + handle.Width / 2;
        double y = handle.Top + handle.Height / 2;
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x + 40, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(20);
        Rect during = host.FindAll(e => HasClass(e, "wt-mt-hcell")).First(e => e.TextContent.StartsWith("发布者", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That((double)during.Width).IsCloseTo(before.Width + 40f, 4f).Because("management column follows pointer width while the elastic column absorbs the change");
        await Assert.That(model.Settings.Tables.Startup.ContainsKey("publisher")).IsFalse().Because("width commits only on release");

        SendPointer(host, RawPointerEventType.Up, x + 40, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        Rect after = host.FindAll(e => HasClass(e, "wt-mt-hcell")).First(e => e.TextContent.StartsWith("发布者", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That(after.Width).IsGreaterThan(before.Width + 15f);
        await Assert.That(model.Settings.Tables.Startup.ContainsKey("publisher")).IsTrue();
        await Assert.That(scroll.ScrollController.MaxOffset.X).IsEqualTo(0d);

        // Rows share the same --wt-mcols template as the header.
        Element row = host.FindAll(e => HasClass(e, "wt-mt-row")).First(e => e.TextContent.Contains("Browser", StringComparison.Ordinal));
        Element publisherCell = row.Children[1];
        await Assert.That((double)publisherCell.GetBoundingClientRect().Width).IsCloseTo(after.Width, 1.5);
    }

    [Test]
    public async Task StartupPage_toggles_and_confirms_delete_rules()
    {
        var store = new FakeStartupStore();
        store.Items.Add(new StartupItem("browser", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\browser.exe\"", @"C:\browser.exe", false, false, "HKCU\\Run"));
        store.Items.Add(new StartupItem("pkg", "Packaged App", null, null, true, StartupLocationKind.AppPackage, "pkg!task", null, false, false, "PFN"));
        AppRuntime runtime = CreateRuntime(startup: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("Browser").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("启动影响").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("未评估").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("上次 BIOS 所用时间").WithComparison(StringComparison.Ordinal);

        model.RequestToggleStartup(store.Items[0]);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        model.ConfirmActionPending();
        for (int i = 0; i < 40 && !store.Calls.Contains("disable:browser"); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Calls).Contains("disable:browser");
        await Assert.That(store.Items[0].IsEnabled).IsFalse();

        model.RequestDeleteStartup(store.Items[1]);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNull();
        await Assert.That(model.Ui.Peek().Toast?.Message).Contains("只能禁用");

        model.RequestDeleteStartup(store.Items[0]);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        model.ConfirmActionPending();
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull(); // second confirmation
        model.ConfirmActionPending();
        for (int i = 0; i < 40 && !store.Calls.Contains("delete:browser"); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Calls).Contains("delete:browser");
    }

    [Test]
    public async Task ConnectionsPage_filters_groups_disconnects_and_navigates_to_process()
    {
        var store = new FakeConnectionStore();
        store.Items.Add(new ConnectionInfo("tcp", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 100, "notepad.exe", @"C:\Windows\notepad.exe", new ProcessKey(100, 1000)));
        store.Items.Add(new ConnectionInfo("udp", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv6, "::1", 5353, "*", 0, ConnectionState.Unknown, 0, "未知"));
        AppRuntime runtime = CreateRuntime(connections: store);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("127.0.0.1").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("监听 0").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("已建立 1").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("UDP 1").WithComparison(StringComparison.Ordinal);

        model.SetConnectionGrouped(true);
        host.RunFrames();
        await Assert.That(host.Root.RootElement.TextContent).Contains("notepad").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("未知/无所属").WithComparison(StringComparison.Ordinal);

        model.SetConnectionGrouped(false);
        model.RequestDisconnectConnections([store.Items[1]]);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNull();
        await Assert.That(model.Ui.Peek().Toast?.Message).Contains("IPv6/UDP");

        model.RequestDisconnectConnections([store.Items[0]]);
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        model.ConfirmActionPending();
        for (int i = 0; i < 40 && store.Disconnected.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(store.Disconnected).Contains("tcp");

        model.NavigateToProcess(new ProcessKey(100, 1000), 100, "notepad.exe");
        host.RunFrames();
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Processes);
        await Assert.That(model.Ui.Peek().Selected).Contains(new ProcessKey(100, 1000));
    }

    [Test]
    public async Task FileOccupancyDialog_shows_results_and_jumps_to_process()
    {
        var probe = new FakeOccupancyProbe
        {
            Result = new FileOccupancyResult("C:\\temp\\a.txt",
            [
                new FileOccupant(100, new ProcessKey(100, 1000), "notepad.exe", @"C:\Windows\notepad.exe", null, FileOccupancySource.RestartManager),
            ], false, false, Array.Empty<string>(), null),
        };
        AppRuntime runtime = CreateRuntime(occupancy: probe);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.OpenFileOccupancy("C:\\temp\\a.txt");
        for (int i = 0; i < 40 && (model.Ui.Peek().FileOccupancyBusy || model.Ui.Peek().FileOccupancyResult is null); i++)
        {
            await Task.Delay(10);
        }

        host.RunFrames(20);
        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("发现 1 个占用进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("notepad.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("Restart Manager").WithComparison(StringComparison.Ordinal);

        model.FileOccupancyGoToProcess(probe.Result.Occupants[0]);
        host.RunFrames();
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Processes);
        await Assert.That(model.Ui.Peek().Selected).Contains(new ProcessKey(100, 1000));
    }

    [Test]
    public async Task Process_table_auto_width_fits_content_and_restores_elastic_name_column()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        List<ProcessColumnKey> columns = model.VisibleColumns();
        Element TableRoot() => host.FindAll(e => HasClassToken(e, "wt-pt")).First();
        List<(ProcessColumnKey Key, double Width)> HeaderWidths()
        {
            List<Element> headers = host.FindAll(e => HasClassToken(e, "wt-pt-head-cell"));
            return headers.Select((h, i) => (columns[i], (double)h.GetBoundingClientRect().Width)).ToList();
        }

        double WidthOf(List<(ProcessColumnKey Key, double Width)> widths, ProcessColumnKey key) =>
            widths.First(p => p.Key == key).Width;
        double TotalOf(List<(ProcessColumnKey Key, double Width)> widths) => widths.Sum(p => p.Width);

        await Assert.That(HeaderWidths().Count).IsEqualTo(columns.Count);
        List<(ProcessColumnKey Key, double Width)> before = HeaderWidths();
        double tableWidth = TableRoot().GetBoundingClientRect().Width;
        await Assert.That(TotalOf(before)).IsCloseTo(tableWidth, 2.5d).Because("the initial elastic name column fills the table width");
        double nameBefore = WidthOf(before, ProcessColumnKey.Name);
        await Assert.That(nameBefore).IsGreaterThan(300d);

        // Updating a stored width must immediately refresh the rendered column tracks, even when
        // the root table already carries a --wt-cols style override from layout measurement.
        model.SetColumnWidth(ProcessColumnKey.Cpu, 160);
        host.RunFrames(20);
        List<(ProcessColumnKey Key, double Width)> afterSet = HeaderWidths();
        await Assert.That(WidthOf(afterSet, ProcessColumnKey.Cpu)).IsCloseTo(160d, 1d).Because("an explicit CPU width applies to the rendered grid without waiting for a resize gesture");
        await Assert.That(WidthOf(afterSet, ProcessColumnKey.Name)).IsCloseTo(nameBefore - (160d - WidthOf(before, ProcessColumnKey.Cpu)), 2.5d).Because("the elastic name column absorbs the explicit data-column width");
        await Assert.That(TotalOf(afterSet)).IsCloseTo(tableWidth, 2.5d);

        // Auto-fit all data columns to their content while leaving the name column elastic.
        model.AutoFitAllColumns();
        host.RunFrames(20);
        List<(ProcessColumnKey Key, double Width)> afterAll = HeaderWidths();
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Name)).IsFalse().Because("auto width returns the name column to elastic fill instead of locking it to a content estimate");
        await Assert.That(WidthOf(afterAll, ProcessColumnKey.Cpu)).IsLessThan(104d).Because("auto width shrinks CPU to its content instead of keeping the default width");
        await Assert.That(WidthOf(afterAll, ProcessColumnKey.Cpu)).IsGreaterThanOrEqualTo(ProcessColumnLayout.MinWidth(ProcessColumnKey.Cpu));
        await Assert.That(WidthOf(afterAll, ProcessColumnKey.Power)).IsGreaterThanOrEqualTo(140d).Because("wide CJK headers and values stay readable under the improved text width estimate");
        await Assert.That(WidthOf(afterAll, ProcessColumnKey.Name)).IsGreaterThan(nameBefore).Because("the fitted data columns release width back to the elastic name column");
        await Assert.That(TotalOf(afterAll)).IsCloseTo(tableWidth, 2.5d).Because("auto width keeps the table filled to the viewport with no blank right edge");
        foreach ((ProcessColumnKey key, double width) in afterAll)
        {
            if (key == ProcessColumnKey.Name)
            {
                await Assert.That(width).IsGreaterThanOrEqualTo(ProcessColumnLayout.MinNameWidth).Because("the elastic name column fills the remaining width and may exceed its manual cap");
            }
            else
            {
                await Assert.That(width).IsBetween(ProcessColumnLayout.MinWidth(key), ProcessColumnLayout.MaxWidth(key) + 0.05d);
            }
        }

        // Auto-fitting the name column clears its fixed override and restores flexible fill.
        model.SetColumnWidth(ProcessColumnKey.Name, 400);
        host.RunFrames(20);
        await Assert.That(WidthOf(HeaderWidths(), ProcessColumnKey.Name)).IsCloseTo(400d, 1d);
        model.AutoFitColumn(ProcessColumnKey.Name);
        host.RunFrames(20);
        List<(ProcessColumnKey Key, double Width)> afterNameFit = HeaderWidths();
        await Assert.That(model.Ui.Peek().ColumnWidths.ContainsKey(ProcessColumnKey.Name)).IsFalse();
        await Assert.That(WidthOf(afterNameFit, ProcessColumnKey.Name)).IsGreaterThan(400d).Because("auto-fitting the name column restores elastic fill");
        await Assert.That(TotalOf(afterNameFit)).IsCloseTo(tableWidth, 2.5d);

        // Double-clicking a data-column resizer auto-fits that column to its content.
        model.SetColumnWidth(ProcessColumnKey.Cpu, 160);
        host.RunFrames(20);
        Element cpuHeader = host.FindAll(e => HasClassToken(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element resizer = cpuHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect handle = resizer.GetBoundingClientRect();
        double x = handle.Left + (handle.Width / 2d);
        double y = handle.Top + (handle.Height / 2d);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        List<(ProcessColumnKey Key, double Width)> afterDoubleClick = HeaderWidths();
        await Assert.That(WidthOf(afterDoubleClick, ProcessColumnKey.Cpu)).IsLessThan(120d).Because("double-clicking the CPU divider fits it to its content");
        await Assert.That(TotalOf(afterDoubleClick)).IsCloseTo(tableWidth, 2.5d).Because("name remains elastic after a single-column auto-fit");

        // The column dialog's Auto width action uses the same fitting path and updates the visible table.
        host.Resize(960, 600);
        host.RunFrames(20);
        model.SetColumnWidth(ProcessColumnKey.Cpu, 160);
        host.RunFrames(20);
        model.OpenColumnDialog();
        host.RunFrames(20);
        Element autoWidthButton = host.FindAll(e => HasClassToken(e, "wt-btn") && e.TextContent.Contains("自动宽度", StringComparison.Ordinal)).First();
        ClickElementCenter(host, autoWidthButton);
        model.CloseColumnDialog();
        host.RunFrames(20);
        List<(ProcessColumnKey Key, double Width)> compact = HeaderWidths();
        double compactTableWidth = TableRoot().GetBoundingClientRect().Width;
        await Assert.That(WidthOf(compact, ProcessColumnKey.Cpu)).IsLessThan(120d).Because("the column dialog Auto width button updates the rendered columns");
        await Assert.That(TotalOf(compact)).IsCloseTo(compactTableWidth, 2.5d).Because("auto width fits the minimum window without blank horizontal space");
        foreach ((ProcessColumnKey key, double width) in compact)
        {
            if (key == ProcessColumnKey.Name)
            {
                await Assert.That(width).IsGreaterThanOrEqualTo(ProcessColumnLayout.MinNameWidth);
            }
            else
            {
                await Assert.That(width).IsBetween(ProcessColumnLayout.MinWidth(key), ProcessColumnLayout.MaxWidth(key) + 0.05d);
            }
        }
    }

    [Test]
    public async Task ColumnDialog_advanced_dialog_and_window_picker_work()
    {
        var windows = new FakeWindowService
        {
            PickResult = new WindowInfo(123, new ProcessKey(100, 1000), 100, "Notepad", true, false, false, true),
        };
        var advanced = new FakeAdvancedService();
        AppRuntime runtime = CreateRuntime(windows: windows, advanced: advanced);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.OpenColumnDialog();
        host.RunFrames();
        Element columnDialog = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-columns-dialog"))).HasSingleItem();
        string columnText = columnDialog.TextContent;
        await Assert.That(columnText).Contains("选择列").WithComparison(StringComparison.Ordinal);
        await Assert.That(columnText).Contains("已显示").WithComparison(StringComparison.Ordinal);
        await Assert.That(columnText).Contains("仅保留名称").WithComparison(StringComparison.Ordinal);
        await Assert.That(columnText).Contains("自动宽度").WithComparison(StringComparison.Ordinal);
        await Assert.That(columnText).Contains("恢复默认").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-col-category")).Count).IsEqualTo(7);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-dialog-header")).Count).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-dialog-footer")).Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-dialog-footer-left")).Count).IsEqualTo(1);
        model.SetColumnDialogSearch("基本信息");
        host.RunFrames(6);
        List<Element> basicRows = host.FindAll(e => HasClassToken(e, "wt-col-row"));
        await Assert.That(basicRows.Count).IsGreaterThan(0);
        await Assert.That(basicRows.Any(r => r.TextContent.Contains("PID", StringComparison.Ordinal))).IsTrue();
        await Assert.That(basicRows.Any(r => r.TextContent.Contains("GPU", StringComparison.Ordinal))).IsFalse();
        model.SetColumnDialogSearch(string.Empty);
        model.SetColumnDialogCategory("all");
        host.RunFrames(6);
        model.ToggleColumn(ProcessColumnKey.Pid);
        await Assert.That(model.VisibleColumns()).Contains(ProcessColumnKey.Pid);
        model.ClearOptionalColumns();
        await Assert.That(model.VisibleColumns().Count).IsEqualTo(1);
        await Assert.That(model.VisibleColumns()[0]).IsEqualTo(ProcessColumnKey.Name);
        model.ShowAllColumns();
        await Assert.That(model.VisibleColumns().Count).IsEqualTo(ProcessRow.AllColumns.Count);
        model.ResetColumns();
        model.CloseColumnDialog();

        model.SetResourceDisplayMode(ResourceDisplayMode.Percent);
        await Assert.That(model.Ui.Peek().ResourceMode).IsEqualTo(ResourceDisplayMode.Percent);
        await Assert.That(model.Settings.ProcessTable.ResourceDisplayMode).IsEqualTo(ResourceDisplayMode.Percent);
        model.SetDetailSheetWidth(999);
        await Assert.That(model.Ui.Peek().DetailSheetWidth).IsEqualTo(640);
        model.SetDetailSheetHeightPercent(10);
        await Assert.That(model.Ui.Peek().DetailSheetHeightPercent).IsEqualTo(30);

        ProcessRow row = model.Snapshot.Peek().Rows[0].ToRow();
        await model.OpenAdvancedDialogAsync(row);
        host.RunFrames(10);
        await Assert.That(host.Root.RootElement.TextContent).Contains("CPU 亲和性").WithComparison(StringComparison.Ordinal);
        model.ToggleAdvancedAffinity(0);
        await model.ApplyAdvancedOptionsAsync();
        await Assert.That(advanced.Calls).Contains("affinity");
        await Assert.That(advanced.LastAffinity).IsEqualTo((ulong)(0b1111 ^ 1));

        await model.StartWindowPickerAsync();
        host.RunFrames();
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Processes);
        await Assert.That(model.Ui.Peek().Selected).Contains(new ProcessKey(100, 1000));
    }

    [Test]
    public async Task Performance_stats_values_are_not_truncated_at_minimum_panel_width()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new CpuStatsProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        settings.Performance.StatsWidth = PerformanceSettings.MinStatsWidth;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);

        string statRowCss = ExtractCssBlock(ShellStyles.Css, ".wt-stat-row");
        string statValueCss = ExtractCssBlock(ShellStyles.Css, ".wt-sr-val");
        await Assert.That(statRowCss).Contains("display: grid");
        await Assert.That(statRowCss).Contains("grid-template-columns: minmax(0, 1fr) auto");
        await Assert.That(statValueCss).DoesNotContain("text-overflow: ellipsis");
        await Assert.That(statValueCss).DoesNotContain("max-width");

        foreach (string expected in new[] { "3.53 GHz", "12525", "213999" })
        {
            Element value = host.FindAll(e => HasClassToken(e, "wt-sr-val") && e.TextContent == expected).First();
            Rect valueRect = value.GetBoundingClientRect();
            Element row = host.FindAll(e => HasClassToken(e, "wt-stat-row"))
                .First(e => e.TextContent.Contains(expected, StringComparison.Ordinal));
            Rect rowRect = row.GetBoundingClientRect();
            await Assert.That(valueRect.Width).IsGreaterThan(20f).Because($"stats value '{expected}' must keep its natural width");
            await Assert.That(valueRect.Right).IsLessThanOrEqualTo(rowRect.Right + 1f).Because($"stats value '{expected}' must stay inside its row");
        }
    }

    [Test]
    public async Task ProcessTable_network_percent_uses_link_capacity_and_precise_header()
    {
        var row = new ProcessRow(new ProcessKey(1, 1000), "net.exe", "运行中", 0, 0, 0, 5.0, 0, ProcessPowerLevel.Low);
        ProcessViewRow[] view = ProcessViewLogic.BuildView([row], null, ProcessSort.Default, ProcessViewMode.List);
        ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Network];
        var table = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            ResourcePercentMode = true,
            TotalNetworkCapacityMbps = 1000,
            Summary = new TableSummary(0, 0, 0, 0.2, 0) { NetworkCapacityMbps = 1000 },
        };
        var host = new UiHost(table);
        Element networkHeader = host.FindAll(e => HasClassToken(e, "wt-pt-head-cell") && e.TextContent.StartsWith("网络", StringComparison.Ordinal)).First();
        await Assert.That(networkHeader.TextContent).Contains("0.2%").Because("small real network utilization keeps one decimal in the header");
        Element item = host.FindAll(e => e.GetAttribute("part") == "item").First();
        await Assert.That(item.GetAttribute("aria-label") ?? string.Empty).Contains("网络 0.5%").Because("5 Mbps of 1000 Mbps capacity is 0.5%, not 100%");

        var noCapacity = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            ResourcePercentMode = true,
            TotalNetworkCapacityMbps = 0,
            Summary = new TableSummary(0, 0, 0, null, 0),
        };
        var noCapacityHost = new UiHost(noCapacity);
        Element noCapacityItem = noCapacityHost.FindAll(e => e.GetAttribute("part") == "item").First();
        await Assert.That(noCapacityItem.GetAttribute("aria-label") ?? string.Empty).Contains("网络 —").Because("without link capacity the percent is N/A, never a fabricated value");
    }

    [Test]
    public async Task ProcessTable_supports_all_columns_and_resource_percent_mode()
    {
        var row = new ProcessRow(new ProcessKey(1, 1000), "net.exe", "运行中", 10, 256d * 1024 * 1024, 2d * 1024 * 1024, 5.0, 0, ProcessPowerLevel.Low);
        ProcessViewRow[] view = ProcessViewLogic.BuildView([row], null, ProcessSort.Default, ProcessViewMode.List);
        ProcessColumnKey[] columns = [ProcessColumnKey.Name, ProcessColumnKey.Memory, ProcessColumnKey.Disk, ProcessColumnKey.Network];
        var table = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            ResourcePercentMode = true,
            TotalMemoryBytes = 1024d * 1024 * 1024,
            TotalNetworkCapacityMbps = 1000,
            Summary = new TableSummary(0, 0, 0, 0, 0) { NetworkCapacityMbps = 1000 },
        };
        var host = new UiHost(table);
        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        await Assert.That(items).HasSingleItem();
        string aria = items[0].GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(aria).Contains("内存 25.0%").WithComparison(StringComparison.Ordinal).Because("memory keeps its system-capacity share");
        await Assert.That(aria).Contains("磁盘 2.0 MB/s").WithComparison(StringComparison.Ordinal).Because("disk has no stable capacity denominator and keeps actual read+write throughput in percent mode");
        await Assert.That(aria).Contains("磁盘列保持实际读写吞吐").WithComparison(StringComparison.Ordinal);
        await Assert.That(aria).Contains("网络 0.5%").WithComparison(StringComparison.Ordinal).Because("network keeps its link-capacity percentage");
        await Assert.That(aria).Contains("全双工可截断至100%").WithComparison(StringComparison.Ordinal);
        await Assert.That(aria).Contains("多适配器按容量合计").WithComparison(StringComparison.Ordinal);
        await Assert.That(ProcessCellFormatter.Text(ProcessColumnKey.Disk, view[0].Row, ResourceDisplayMode.Percent, 1024d * 1024 * 1024, 1000)).IsEqualTo("2.0 MB/s");

        string tips = string.Join('\n', host.FindAll(e => HasClassToken(e, "wt-head-tip")).Select(e => e.TextContent));
        await Assert.That(tips).Contains("百分比模式仍显示实际吞吐").WithComparison(StringComparison.Ordinal);
        await Assert.That(tips).Contains("全双工双向满载可能达到 100% 截断").WithComparison(StringComparison.Ordinal);
        await Assert.That(tips).Contains("多适配器按容量合计").WithComparison(StringComparison.Ordinal);

        var actualTable = new ProcessTable
        {
            Rows = view,
            Columns = columns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
            ResourcePercentMode = false,
            TotalMemoryBytes = 1024d * 1024 * 1024,
            TotalNetworkCapacityMbps = 1000,
            Summary = new TableSummary(0, 0, 0, 0, 0) { NetworkCapacityMbps = 1000 },
        };
        var actualHost = new UiHost(actualTable);
        string actualAria = actualHost.FindAll(e => e.GetAttribute("part") == "item").First().GetAttribute("aria-label") ?? string.Empty;
        await Assert.That(actualAria).Contains("内存 256.0 MB").WithComparison(StringComparison.Ordinal);
        await Assert.That(actualAria).Contains("磁盘 2.0 MB/s").WithComparison(StringComparison.Ordinal);
        await Assert.That(actualAria).Contains("网络 5.00 Mbps").WithComparison(StringComparison.Ordinal);
        await Assert.That(actualAria).DoesNotContain("磁盘列保持实际读写吞吐");
    }

    [Test]
    public async Task ProcessTable_header_drag_previews_column_and_content_order_live()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        ProcessColumnKey[] originalOrder = [.. model.Ui.Peek().ColumnOrder];

        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element memoryHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Rect cpuRect = cpuHeader.GetBoundingClientRect();
        Rect memoryRect = memoryHeader.GetBoundingClientRect();
        byte[] before = RenderFrame(host);

        double startX = cpuRect.Left + cpuRect.Width / 2;
        double startY = cpuRect.Top + cpuRect.Height / 2;
        double endX = memoryRect.Right + 12;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 8, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, endX, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(30);

        Rect movedCpu = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        Rect movedMemory = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That(movedCpu.Left).IsGreaterThan(cpuRect.Left + 20f).Because("dragged header follows the pointer");
        await Assert.That(movedMemory.Left).IsLessThan(memoryRect.Left - 20f).Because("sibling headers shift to preview slots");
        byte[] during = RenderFrame(host);
        await Assert.That(CountPixelDiffs(before, during)).IsGreaterThan(100).Because("row content columns reorder live while dragging");
        await Assert.That(model.Ui.Peek().ColumnOrder.SequenceEqual(originalOrder)).IsTrue().Because("column order is only committed on drop");

        SendPointer(host, RawPointerEventType.Up, endX, startY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Cpu)).IsGreaterThan(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory));
    }

    [Test]
    public async Task ProcessTable_header_drag_cancel_restores_order_and_visuals()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        ProcessColumnKey[] originalOrder = [.. model.Ui.Peek().ColumnOrder];

        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element memoryHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Rect cpuRect = cpuHeader.GetBoundingClientRect();
        Rect memoryRect = memoryHeader.GetBoundingClientRect();
        double startX = cpuRect.Left + cpuRect.Width / 2;
        double startY = cpuRect.Top + cpuRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 8, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, memoryRect.Right + 12, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(10);
        PressKey(host, PhysicalKey.Escape, "Escape", string.Empty);
        host.RunFrames(20);
        SendPointer(host, RawPointerEventType.Up, memoryRect.Right + 12, startY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(10);

        await Assert.That(model.Ui.Peek().ColumnOrder.SequenceEqual(originalOrder)).IsTrue();
        Rect restored = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        await Assert.That((double)restored.Left).IsCloseTo(cpuRect.Left, 1.5);
    }

    [Test]
    public async Task ProcessTable_header_drag_survives_snapshot_refresh_and_settles_without_leftover_styles()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element memoryHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Rect cpuRect = cpuHeader.GetBoundingClientRect();
        Rect memoryRect = memoryHeader.GetBoundingClientRect();
        double startX = cpuRect.Left + cpuRect.Width / 2;
        double startY = cpuRect.Top + cpuRect.Height / 2;
        double endX = memoryRect.Right + 12;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 10, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);

        // Simulate the periodic snapshot refresh while the header drag is active.
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        SendPointer(host, RawPointerEventType.Move, endX, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(20);

        Element duringCpu = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element duringMemory = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        await Assert.That(duringCpu.HasVisualOverride).IsTrue().Because("dragged header keeps its visual offset after a snapshot refresh");
        await Assert.That((double)duringCpu.GetBoundingClientRect().Left).IsGreaterThan(cpuRect.Left + 20d);
        await Assert.That((double)duringMemory.GetBoundingClientRect().Left).IsLessThan(memoryRect.Left - 20d);

        SendPointer(host, RawPointerEventType.Up, endX, startY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(40);
        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Cpu)).IsGreaterThan(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory));
        List<Element> cells = host.FindAll(e => HasClass(e, "wt-pt-head-cell"));
        foreach (Element cell in cells)
        {
            await Assert.That(cell.HasVisualOverride).IsFalse().Because("drag offset is cleared after settle");
            await Assert.That(cell.GetStyleOverride("transform")).IsNull();
            await Assert.That(cell.GetStyleOverride("background")).IsNull();
            await Assert.That(cell.GetStyleOverride("box-shadow")).IsNull();
        }
    }

    [Test]
    public async Task DetailSheet_separates_read_only_checks_and_confirmed_troubleshooting_tools()
    {
        var waitChain = new FakeWaitChainProbe();
        var signatures = new FakeSignatureService();
        var diagnostics = new FakeProcessDiagnosticsService();
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(waitChain: waitChain, signatures: signatures, processDiagnostics: diagnostics, history: history);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.RefreshFromSnapshot(force: true);
        ProcessRowView row = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(row);
        for (int i = 0; i < 80 && model.DetailSignature.Value is null; i++)
        {
            await Task.Delay(10);
        }

        host.RunFrames(20);
        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("文件签名与校验").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("已签名 · 有效").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("Microsoft Windows").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("0123456789abcdef").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("诊断与排障").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("等待链分析（WCT）").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("不会结束、暂停或修改进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("排障工具").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("创建进程转储（.dmp）").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("历史观察").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("开始观察").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("UAC 文件虚拟化").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("启用虚拟化").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("诊断与高级").WithComparison(StringComparison.Ordinal);
        await Assert.That(diagnostics.QueryVirtualizationCalls).IsEqualTo(0).Because("legacy UAC virtualization is no longer auto-queried from process details");
        Element sheetBody = host.FindAll(e => HasClassToken(e, "wt-sheet-body")).Single();
        Element diagCard = host.FindAll(e => HasClassToken(e, "wt-diag-detail-card")).Single();
        Rect bodyRect = sheetBody.GetBoundingClientRect();
        await Assert.That(diagCard.GetBoundingClientRect().Right).IsLessThanOrEqualTo(bodyRect.Right + 1f).Because("diagnostics card stays inside the sheet width");
        foreach (Element desc in host.FindAll(e => HasClassToken(e, "wt-detail-tool-desc")))
        {
            await Assert.That(desc.GetBoundingClientRect().Right).IsLessThanOrEqualTo(bodyRect.Right + 1f).Because("tool descriptions wrap instead of overflowing the detail sheet");
        }

        async Task ClickDetailButtonAsync(string label)
        {
            Element button = host.FindAll(e => HasClassToken(e, "wt-btn") && string.Equals(e.TextContent.Trim(), label, StringComparison.Ordinal)).First();
            Element sheetBody = host.FindAll(e => HasClassToken(e, "wt-sheet-body")).Single();
            Rect bodyRect = sheetBody.GetBoundingClientRect();
            Rect rect = button.GetBoundingClientRect();
            if (rect.Top < bodyRect.Top + 12d || rect.Bottom > bodyRect.Bottom - 12d)
            {
                double target = sheetBody.ScrollController.OffsetY + (rect.Top - bodyRect.Top) - 80d;
                sheetBody.ScrollController.JumpTo(0, Math.Max(0d, target));
                host.RunFrames(20);
            }

            await ClickButtonAsync(host, label);
        }

        string? copied = null;
        model.CopyTextAsync = value =>
        {
            copied = value;
            return Task.CompletedTask;
        };
        await ClickDetailButtonAsync("复制 SHA-256");
        await Assert.That(copied).IsEqualTo("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
        await Assert.That(model.Ui.Peek().Toast?.Message).Contains("已复制 SHA-256").WithComparison(StringComparison.Ordinal);

        await ClickDetailButtonAsync("分析等待链");
        for (int i = 0; i < 80 && model.DetailWaitChain.Value is null; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(model.DetailWaitChain.Value).IsNotNull().Because(model.DetailWaitChainError.Value ?? "no error");
        host.RunFrames(20);
        string chainText = host.Root.RootElement.TextContent;
        await Assert.That(chainText).Contains("互斥体").WithComparison(StringComparison.Ordinal);
        await Assert.That(chainText).Contains("demo").WithComparison(StringComparison.Ordinal);
        await Assert.That(chainText).Contains("死锁").WithComparison(StringComparison.Ordinal);

        await ClickDetailButtonAsync("开始观察");
        for (int i = 0; i < 80 && history.Watched.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        host.RunFrames(20);
        await Assert.That(history.Watched.Count).IsEqualTo(1);
        await Assert.That(host.Root.RootElement.TextContent).Contains("停止观察").WithComparison(StringComparison.Ordinal);
        await ClickDetailButtonAsync("停止观察");
        for (int i = 0; i < 80 && history.Watched.Count != 0; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(history.Watched.Count).IsEqualTo(0);

        await ClickDetailButtonAsync("创建转储…");
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        await Assert.That(model.Ui.Peek().ActionConfirm!.Message).Contains("不会自动上传").WithComparison(StringComparison.Ordinal);
        model.ConfirmActionPending();
        for (int i = 0; i < 80 && diagnostics.DumpCalls == 0; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(diagnostics.DumpCalls).IsEqualTo(1);
    }

    [Test]
    public async Task ShellPage_toast_renders_long_banner_with_warning_tone_and_icon()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.ShowToast("无法创建进程转储：权限不足或目标进程已退出，请检查保存位置后重试。", NoticeKind.Warning);
        host.RunFrames(20);

        Element toast = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toast"))).HasSingleItem();
        await Assert.That(HasClass(toast, "warning")).IsTrue();
        await Assert.That(toast.TextContent).Contains("权限不足").WithComparison(StringComparison.Ordinal);
        await Assert.That(toast.Children.Any(c => HasClass(c, "wt-ico"))).IsTrue().Because("banner includes a leading status icon");
        await Assert.That((double)toast.GetBoundingClientRect().Width).IsGreaterThan(600f).Because("warning toast is a wide banner rather than a small box");
    }

    [Test]
    public async Task HeadlessPlatform_creates_window_with_contract_size()
    {
        var platform = new HeadlessPlatform();
        WindowImpl window = platform.CreateWindow(new WindowOptions { Title = "WinTask", Size = new Size(1240, 800), MinWidth = 800, MinHeight = 520 });

        await Assert.That(platform.Name).IsEqualTo("Headless");
        await Assert.That(window).IsNotNull();
        await Assert.That(platform.Windows).HasSingleItem();
        await Assert.That((double)window.ClientSize.Width).IsEqualTo(1240d);
        await Assert.That((double)window.ClientSize.Height).IsEqualTo(800d);
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(10000)).IsEqualTo(ResizeConstraints.WindowDefaultWidth);
        await Assert.That(ResizeConstraints.WindowHeightOrDefault(1)).IsEqualTo(ResizeConstraints.WindowDefaultHeight);
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(800)).IsEqualTo(800d);
        await Assert.That(ResizeConstraints.WindowHeightOrDefault(520)).IsEqualTo(520d);
        await Assert.That(ResizeConstraints.WindowWidthOrDefault(double.NaN)).IsEqualTo(ResizeConstraints.WindowDefaultWidth);
    }

    private sealed class FakeHistoryService : IHistoryService
    {
        public bool IsEnabled => true;

        public IHistoryStore? Store => null;

        public List<HistoryFramePoint> Frames { get; } = [];

        public List<HistoryProcessAggregate> Processes { get; } = [];

        public List<HistoryEvent> Events { get; } = [];

        public List<HistoryWatchEntry> Watched { get; } = [];

        public int QueryDelayMs { get; set; }

        public Func<HistoryFrameQuery, IReadOnlyList<HistoryFramePoint>>? FrameFactory { get; set; }

        private int _frameQueries;

        public int FrameQueries => Volatile.Read(ref _frameQueries);

        private void Delay()
        {
            if (QueryDelayMs > 0)
            {
                Thread.Sleep(QueryDelayMs);
            }
        }

        public int ExportCalls { get; private set; }

        public int ImportCalls { get; private set; }

        public string? ExportPathOverride { get; set; }

        public string? ImportPathOverride { get; set; }

        public int DeleteAllCalls { get; private set; }

        public ProcessKey? DeletedProcess { get; private set; }

        public HistoryStatus Status { get; set; } = new(true, @"C:\fake\history.sqlite", 2048, 1_700_000_000_000, 1_700_000_100_000, 7, 2L * 1024 * 1024 * 1024, 2, 2, 1, 1, 0, null, false, true);

        public IReadOnlyList<HistoryWatchEntry> WatchedProcesses => Watched;

        public ValueTask<HistoryStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            Delay();
            return ValueTask.FromResult(Status);
        }

        public ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _frameQueries);
            Delay();
            IReadOnlyList<HistoryFramePoint> frames = FrameFactory is { } factory ? factory(query) : Frames;
            return ValueTask.FromResult(Result<IReadOnlyList<HistoryFramePoint>>.Success(frames));
        }

        public ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default)
        {
            Delay();
            return ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessAggregate>>.Success(Processes));
        }

        public ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessSample>>.Success(
            [
                new HistoryProcessSample(query.FromUnixMs, query.Key, "demo.exe", 10, 1000, 0, 0, 0, null),
                new HistoryProcessSample(query.ToUnixMs - 1000, query.Key, "demo.exe", 30, 1200, 0, 0, 0, null),
            ]));

        public ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessLifecycle>>.Success(Array.Empty<HistoryProcessLifecycle>()));

        public ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default)
        {
            Delay();
            return ValueTask.FromResult(Result<IReadOnlyList<HistoryEvent>>.Success(Events));
        }

        public IReadOnlyList<HistoryFramePoint> QueryHotFrames(long fromUnixMs, long toUnixMs) => Frames;

        public IReadOnlyList<HistoryProcessAggregate> QueryHotProcesses(long fromUnixMs, long toUnixMs, int limit) => Processes;

        public ValueTask<Result<bool>> WatchProcessAsync(ProcessKey key, string name, CancellationToken cancellationToken = default)
        {
            if (!Watched.Any(w => w.Key == key))
            {
                Watched.Add(new HistoryWatchEntry(key, name, 1_700_000_000_000));
            }

            return ValueTask.FromResult(Result<bool>.Success(true));
        }

        public ValueTask<bool> UnwatchProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
        {
            int removed = Watched.RemoveAll(w => w.Key == key);
            return ValueTask.FromResult(removed > 0);
        }

        public ValueTask<Result<HistoryRetentionResult>> RunRetentionAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HistoryRetentionResult>.Success(new HistoryRetentionResult(0, 0, 0, 0, 0, 0, 1024, 1_700_000_000_000)));

        public ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default)
        {
            DeleteAllCalls++;
            return ValueTask.FromResult(Result<HistoryDeleteResult>.Success(new HistoryDeleteResult(2, 2, 1, 1)));
        }

        public ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
        {
            DeletedProcess = key;
            return ValueTask.FromResult(Result<int>.Success(3));
        }

        public ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default)
        {
            ExportCalls++;
            return ValueTask.FromResult(Result<HistoryExportResult>.Success(new HistoryExportResult(true, ExportPathOverride ?? request.OutputPath, 1024, "abc", null)));
        }

        public ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default)
        {
            ImportCalls++;
            return ValueTask.FromResult(Result<HistoryImportResult>.Success(new HistoryImportResult(true, ImportPathOverride ?? @"C:\fake\imports\imported.db", 2, 3, 1, "1", null)));
        }
    }

    private sealed class FakeDiagnosisService : IDiagnosisService
    {
        public int ExtraCount { get; set; }

        public ValueTask<DiagnosisReport> AnalyzeAsync(ProcessKey? focusProcess = null, CancellationToken cancellationToken = default)
        {
            var leak = new Diagnosis(
                "leak.handles",
                "1.0",
                "疑似资源泄漏：句柄持续增长",
                "demo.exe 在样本窗口内持续增长，超过阈值；正常高峰也可能触发提示，可忽略或观察。",
                DiagnosisSeverity.Critical,
                0.65,
                DiagnosisStatus.Available,
                [
                    new DiagnosisEvidence("句柄数", "在 30 个采样内增长 2722，当前 3319", DiagnosisEvidenceKind.Metric),
                    new DiagnosisEvidence("增长 / 阈值", "2721.6 / 500", DiagnosisEvidenceKind.Metric),
                ],
                [new SuggestedAction("查看 demo.exe", DiagnosisActionKind.OpenProcess, RequiresConfirmation: false)],
                "泄漏提示基于有界样本窗口的相对增长，不是结论；可在提醒设置中关闭。");
            var diagnosis = new Diagnosis(
                "cpu.saturation",
                "1.0",
                "CPU 高负载",
                "CPU 持续处于高负载（96.0%）",
                DiagnosisSeverity.Warning,
                0.85,
                DiagnosisStatus.Available,
                [
                    new DiagnosisEvidence("总 CPU 利用率", "96.0%", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu),
                    new DiagnosisEvidence("Top CPU 进程", "demo.exe · 75.0%", DiagnosisEvidenceKind.Process, new ProcessKey(1, 1), "demo.exe"),
                ],
                [new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, RequiresConfirmation: false)],
                "demo.exe 占当前进程 CPU 合计的 75%，是主要贡献者。");
            var all = new List<Diagnosis> { leak, diagnosis };
            for (int i = 0; i < ExtraCount; i++)
            {
                all.Add(new Diagnosis(
                    "extra." + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "1.0",
                    "额外提醒 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "额外提醒摘要 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    i % 2 == 0 ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning,
                    0.7,
                    DiagnosisStatus.Available,
                    [new DiagnosisEvidence("总 CPU 利用率", "90.0%", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu)],
                    [new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, RequiresConfirmation: false)]));
            }

            return ValueTask.FromResult(new DiagnosisReport(all, false, 1.2, 1_700_000_000_000));
        }
    }

    private static FakeHistoryService PopulatedHistory()
    {
        var history = new FakeHistoryService();
        long ts = 1_700_000_000_000;
        history.Frames.Add(new HistoryFramePoint(ts, 20, 40, 8000, 16000, 10, 2, 0, 1000, 500, 15, 80));
        history.Frames.Add(new HistoryFramePoint(ts + 60_000, 80, 55, 7000, 16000, 30, 8, 1, 2000, 1500, 45, 79));
        history.Processes.Add(new HistoryProcessAggregate(new ProcessKey(321, 1000), "demo.exe", 25, 60, 4096, 8192, 100, 5_000_000, 12, 10, ts, ts + 60_000, 10, 40));
        history.Events.Add(new HistoryEvent(ts + 60_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "CPU 持续偏高", "CPU 连续 5 秒高于 85%", 88, new ProcessKey(321, 1000), "demo.exe", 1));
        return history;
    }

    [Test]
    public async Task History_load_generation_discards_stale_range_results_when_range_changes_mid_flight()
    {
        FakeHistoryService history = PopulatedHistory();
        history.QueryDelayMs = 60;
        var observed = new List<long>();
        history.FrameFactory = query =>
        {
            lock (observed)
            {
                observed.Add(query.FromUnixMs);
            }

            return [new HistoryFramePoint(query.FromUnixMs, 10, 20, 30, 40, 0, 0, 0, 0, 0, 0, 0)];
        };
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        model.SetPage(AppPage.History);
        await Task.Delay(25);
        model.SetHistoryRange(HistoryRangePreset.Hour1);
        for (int i = 0; i < 300 && (model.HistoryLoading.Value || model.HistoryFrames.Value.Count == 0); i++)
        {
            await Task.Delay(10);
            host.RunFrames(2);
        }

        host.RunFrames(10);
        long[] observedSnapshot;
        lock (observed)
        {
            observedSnapshot = observed.ToArray();
        }

        await Assert.That(observedSnapshot.Length).IsGreaterThanOrEqualTo(2);
        long expectedFrom = observedSnapshot[^1];
        await Assert.That(model.HistoryFrames.Value.Count).IsGreaterThan(0);
        await Assert.That(model.HistoryFrames.Value[0].TimestampUnixMs).IsEqualTo(expectedFrom);
        long hour1Cutoff = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeMilliseconds();
        await Assert.That(model.HistoryFrames.Value[0].TimestampUnixMs).IsGreaterThan(hour1Cutoff)
            .Because("a stale 24h response from the superseded request must not overwrite the 1h range");
    }

    [Test]
    public async Task History_page_switch_runs_queries_off_ui_thread_releases_page_payload_and_reloads_on_return()
    {
        FakeHistoryService history = PopulatedHistory();
        // Negative control: 350 ms slow queries exceed the 100 ms switch budget, so a synchronous
        // wait (which the old 80 ms delay could slip under) now fails this timing boundary.
        history.QueryDelayMs = 350;
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        long started = Stopwatch.GetTimestamp();
        model.SetPage(AppPage.History);
        double switchMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        await Assert.That(switchMs).IsLessThan(100d).Because("switching to History must return before slow 350 ms background SQLite queries finish");
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.History);
        host.RunFrames(2);
        await Assert.That(host.Root.RootElement.TextContent).Contains("历史").WithComparison(StringComparison.Ordinal);

        for (int i = 0; i < 250 && model.HistoryTopProcesses.Value.Count == 0; i++)
        {
            await Task.Delay(10);
            host.RunFrames(2);
        }

        host.RunFrames(20);
        await Assert.That(model.HistoryTopProcesses.Value.Count).IsGreaterThan(0);
        await Assert.That(host.Root.RootElement.TextContent).Contains("demo.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("事件时间线").WithComparison(StringComparison.Ordinal);

        int frameQueries = history.FrameQueries;
        model.SetPage(AppPage.Processes);
        host.RunFrames(2);
        await Assert.That(model.HistoryFrames.Value.Count).IsEqualTo(0).Because("page-exclusive chart buffers are released after leaving History");
        await Assert.That(model.HistoryCompareFrames.Value.Count).IsEqualTo(0);
        await Assert.That(model.HistoryReplayFrame.Value).IsNull();
        await Assert.That(model.HistoryTopProcesses.Value.Count).IsGreaterThan(0).Because("the small palette projection stays cached for space/process search");
        model.SetPage(AppPage.History);
        host.RunFrames(2);
        for (int i = 0; i < 250 && (model.HistoryLoading.Value || model.HistoryFrames.Value.Count == 0); i++)
        {
            await Task.Delay(10);
            host.RunFrames(2);
        }

        await Assert.That(history.FrameQueries).IsGreaterThan(frameQueries).Because("re-entering History reloads the released page payload");
        await Assert.That(model.HistoryFrames.Value.Count).IsGreaterThan(0);

        // Manual refresh/range switch still reloads and supports concurrent updates cleanly.
        model.SetHistoryRange(HistoryRangePreset.Hour1);
        for (int i = 0; i < 150 && model.HistoryLoading.Value; i++)
        {
            await Task.Delay(10);
            host.RunFrames(2);
        }

        await Task.Delay(50);
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().HistoryRange).IsEqualTo(HistoryRangePreset.Hour1);
        await Assert.That(model.HistoryTopProcesses.Value.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task HistoryPage_renders_kpis_timeline_top_processes_compare_and_replay()
    {
        FakeHistoryService history = PopulatedHistory();
        long replayNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        history.Frames.Add(new HistoryFramePoint(replayNow, 10, 20, 30, 40, 1, 1, 0, 100, 100, 1, 0));
        history.Events.Add(new HistoryEvent(replayNow, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "回放测试事件", "回放测试", 90, null, null, 1));
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);

        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("事件时间线").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("CPU 持续偏高").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("demo.exe").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("平均 CPU").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("页面不可用").WithComparison(StringComparison.Ordinal);
        List<Element> kpiCards = host.FindAll(e => HasClassToken(e, "wt-kpi-card"));
        await Assert.That(kpiCards.Count).IsEqualTo(5);
        Rect firstKpi = kpiCards[0].GetBoundingClientRect();
        foreach (Element kpi in kpiCards)
        {
            Rect kpiRect = kpi.GetBoundingClientRect();
            await Assert.That((double)kpiRect.Height).IsCloseTo(firstKpi.Height, 1.5).Because("KPI cards share one row height");
        }

        Element chartCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-chart-card"))).HasSingleItem();
        Element timelineCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-timeline-card"))).HasSingleItem();
        Element topCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-top-card"))).HasSingleItem();
        Element diagCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-diag-stack"))).HasSingleItem();
        Rect chartRect = chartCard.GetBoundingClientRect();
        Rect timelineRect = timelineCard.GetBoundingClientRect();
        Rect topRect = topCard.GetBoundingClientRect();
        Rect diagRect = diagCard.GetBoundingClientRect();
        await Assert.That((double)timelineRect.Width).IsCloseTo(diagRect.Width, 1.5).Because("right-side cards share one column width");
        await Assert.That((double)chartRect.Right).IsCloseTo(topRect.Right, 1.5).Because("left card edges align across rows");
        await Assert.That((double)timelineRect.Left).IsCloseTo(diagRect.Left, 1.5);
        await Assert.That((double)chartRect.Bottom).IsCloseTo(timelineRect.Bottom, 1.5).Because("chart and timeline card bottoms align");
        await Assert.That((double)topRect.Bottom).IsCloseTo(diagRect.Bottom, 1.5).Because("top-process and warning card bottoms align");
        await Assert.That((double)topRect.Height).IsGreaterThan(420d).Because("bottom cards are taller to hold more rows and warnings");

        model.SetHistoryMetric(HistoryMetricKind.Memory);
        host.RunFrames(10);
        await Assert.That(host.Root.RootElement.TextContent).Contains("内存 · 平均").WithComparison(StringComparison.Ordinal);

        int before = history.FrameQueries;
        model.ToggleHistoryCompare();
        for (int i = 0; i < 50 && history.FrameQueries < before + 2; i++)
        {
            await Task.Delay(10);
        }

        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().HistoryCompare).IsTrue();
        await Assert.That(host.Root.RootElement.TextContent).Contains("对比：开").WithComparison(StringComparison.Ordinal);

        await Assert.That(host.Root.RootElement.TextContent).Contains("历史警告").WithComparison(StringComparison.Ordinal);
        await model.ReplayHistoryAsync(replayNow);
        host.RunFrames(20);
        string replayText = host.Root.RootElement.TextContent;
        await Assert.That(replayText).Contains("回放 · ").WithComparison(StringComparison.Ordinal);
        await Assert.That(replayText).Contains("该时刻附近最忙进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(replayText).Contains("Top 进程 · 回放时刻附近").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-replay-marker")).Count).IsEqualTo(1).Because("chart marks the replay timestamp");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-tl-item") && HasClassToken(e, "active")).Count).IsEqualTo(1).Because("timeline highlights the replayed event");
        model.CloseHistoryReplay();
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().HistoryReplayAtUnixMs).IsNull();
    }

    [Test]
    public async Task HistoryPage_watch_export_import_and_delete_actions_use_confirmation()
    {
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);

        var key = new ProcessKey(321, 1000);
        await model.ToggleWatchProcessAsync(key, "demo.exe");
        await Assert.That(history.Watched.Count).IsEqualTo(1);
        await model.ToggleWatchProcessAsync(key, "demo.exe");
        await Assert.That(history.Watched.Count).IsEqualTo(0);

        await model.ExportHistoryAsync(0, 1);
        await Assert.That(history.ExportCalls).IsEqualTo(1);

        model.PickPathAsync = _ => Task.FromResult<string?>(@"C:\fake\export.wtrace");
        await model.ImportHistoryAsync();
        await Assert.That(history.ImportCalls).IsEqualTo(1);

        model.RequestDeleteProcessHistory(key, "demo.exe");
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        model.ConfirmActionPending();
        for (int i = 0; i < 50 && history.DeletedProcess is null; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(history.DeletedProcess).IsEqualTo(key);

        model.RequestClearHistory();
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNotNull();
        model.ConfirmActionPending();
        for (int i = 0; i < 50 && history.DeleteAllCalls == 0; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(history.DeleteAllCalls).IsEqualTo(1);
    }

    [Test]
    public async Task History_export_and_import_toasts_offer_open_folder_action()
    {
        string exportFile = Path.Combine(Path.GetTempPath(), "wintask-export-" + Guid.NewGuid().ToString("N") + ".wtrace");
        string importFile = Path.Combine(Path.GetTempPath(), "wintask-import-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllText(exportFile, "wtrace");
        File.WriteAllText(importFile, "db");
        try
        {
            FakeHistoryService history = PopulatedHistory();
            history.ExportPathOverride = exportFile;
            history.ImportPathOverride = importFile;
            var actions = new SimpleActionService();
            AppRuntime runtime = CreateRuntime(history: history, actions: actions);
            await runtime.Sampler.SampleOnceAsync();
            var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
            var host = new UiHost(page, 1240, 800);
            page.RefreshNow();
            host.RunFrames(20);
            AppModel model = page.Model!;

            await model.ExportHistoryAsync(0, 1);
            host.RunFrames(20);
            Element exportAction = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toast-action"))).HasSingleItem();
            await Assert.That(exportAction.TextContent).Contains("打开所在文件夹").WithComparison(StringComparison.Ordinal);
            Rect exportRect = exportAction.GetBoundingClientRect();
            double ex = exportRect.Left + exportRect.Width / 2;
            double ey = exportRect.Top + exportRect.Height / 2;
            SendPointer(host, RawPointerEventType.Down, ex, ey, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, ex, ey, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(20);
            await Assert.That(actions.Commands.Count).IsEqualTo(1);
            await Assert.That(actions.Commands[0].Kind).IsEqualTo(ProcessCommandKind.OpenFileLocation);
            await Assert.That(actions.Commands[0].ExecutablePath).IsEqualTo(exportFile);
            await Assert.That(model.Ui.Peek().Toast).IsNull();

            model.PickPathAsync = _ => Task.FromResult<string?>(importFile);
            await model.ImportHistoryAsync();
            host.RunFrames(20);
            Element importAction = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toast-action"))).HasSingleItem();
            Rect importRect = importAction.GetBoundingClientRect();
            double ix = importRect.Left + importRect.Width / 2;
            double iy = importRect.Top + importRect.Height / 2;
            SendPointer(host, RawPointerEventType.Down, ix, iy, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, ix, iy, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(20);
            await Assert.That(actions.Commands.Count).IsEqualTo(2);
            await Assert.That(actions.Commands[1].Kind).IsEqualTo(ProcessCommandKind.OpenFileLocation);
            await Assert.That(actions.Commands[1].ExecutablePath).IsEqualTo(importFile);
            await Assert.That(model.Ui.Peek().Toast).IsNull();
        }
        finally
        {
            File.Delete(exportFile);
            File.Delete(importFile);
        }
    }

    [Test]
    public async Task Diagnosis_strip_shows_cards_and_dismisses()
    {
        var diagnosis = new FakeDiagnosisService();
        AppRuntime runtime = CreateRuntime(history: PopulatedHistory(), diagnosis: diagnosis);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        await model.LoadDiagnosisAsync(force: true);
        host.RunFrames(20);
        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("CPU 高负载").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("疑似资源泄漏").WithComparison(StringComparison.Ordinal);
        List<Element> banners = host.FindAll(e => HasClassToken(e, "wt-diag-banner"));
        await Assert.That(banners.Count).IsEqualTo(2);
        Rect first = banners[0].GetBoundingClientRect();
        Rect second = banners[1].GetBoundingClientRect();
        await Assert.That((double)first.Width).IsGreaterThan(1000d).Because("diagnosis alerts render as full-width banners");
        await Assert.That((double)second.Width).IsGreaterThan(1000d);
        await Assert.That((double)first.Height).IsLessThan(110d).Because("banner is compact rather than a tall card");
        await Assert.That(second.Top).IsGreaterThan(first.Bottom - 1f).Because("multiple alerts stack vertically instead of sitting side by side");

        model.DismissDiagnosis("cpu.saturation");
        host.RunFrames(10);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("CPU 高负载").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("疑似资源泄漏").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task History_import_switches_to_imported_copy_and_can_return_to_live()
    {
        FakeHistoryService local = PopulatedHistory();
        local.ImportPathOverride = @"C:\fake\imports\imported-copy.db";
        long oldTs = 1_700_000_000_000;
        var imported = new FakeHistoryService
        {
            Status = new HistoryStatus(true, @"C:\fake\imports\imported-copy.db", 4096, oldTs, oldTs + 100_000, 7, 2L * 1024 * 1024 * 1024, 2, 2, 1, 0, 0, null, false, true),
        };
        imported.Frames.Add(new HistoryFramePoint(oldTs, 88, 66, 8000, 16000, 10, 2, 0, 1000, 500, 15, 80));
        imported.Frames.Add(new HistoryFramePoint(oldTs + 60_000, 12, 44, 8000, 16000, 20, 3, 0, 1000, 500, 10, 80));
        imported.Events.Add(new HistoryEvent(oldTs + 60_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "导入事件", "导入副本中的事件", 88, null, null, 1));
        imported.Processes.Add(new HistoryProcessAggregate(new ProcessKey(777, 1234), "imported.exe", 45, 66, 4096, 8192, 0, null, 0, 4, oldTs, oldTs + 60_000, 20, 60));
        AppRuntime runtime = CreateRuntime(
            history: local,
            historyCopy: _ => ValueTask.FromResult(Result<IHistoryService>.Success(imported)));
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);
        model.PickPathAsync = _ => Task.FromResult<string?>(@"C:\fake\export.wtrace");
        await model.ImportHistoryAsync();
        host.RunFrames(30);

        await Assert.That(model.HistorySourceState.Value.IsImported).IsTrue();
        await Assert.That(model.HistorySourceState.Value.FileName).IsEqualTo("imported-copy.db");
        await Assert.That(model.HistorySourceState.Value.LatestUnixMs).IsEqualTo(oldTs + 100_000);
        await Assert.That(model.HistoryFrames.Value.Any(frame => frame.CpuPercent == 88d)).IsTrue();
        await Assert.That(model.HistoryTopProcesses.Value.Any(process => process.Name == "imported.exe")).IsTrue();
        string importedText = host.Root.RootElement.TextContent;
        await Assert.That(importedText).Contains("导入副本").WithComparison(StringComparison.Ordinal);
        await Assert.That(importedText).Contains("imported-copy.db").WithComparison(StringComparison.Ordinal);
        await Assert.That(importedText).Contains("返回实时历史").WithComparison(StringComparison.Ordinal);
        await Assert.That(importedText).Contains("导入事件").WithComparison(StringComparison.Ordinal);

        model.RequestClearHistory();
        await Assert.That(model.Ui.Peek().ActionConfirm).IsNull().Because("imported copy is read-only; destructive local actions are blocked");

        await model.ReturnToLiveHistoryAsync();
        host.RunFrames(30);
        await Assert.That(model.HistorySourceState.Value.IsImported).IsFalse();
        await Assert.That(model.HistoryFrames.Value.Any(frame => frame.CpuPercent == 80d)).IsTrue();
        string liveText = host.Root.RootElement.TextContent;
        await Assert.That(liveText).Contains("本机历史 · 实时").WithComparison(StringComparison.Ordinal);
        await Assert.That(liveText).Contains("追踪最新").WithComparison(StringComparison.Ordinal);
        await Assert.That(liveText).Contains("CPU 持续偏高").WithComparison(StringComparison.Ordinal);
        await Assert.That(liveText).DoesNotContain("imported-copy.db").WithComparison(StringComparison.Ordinal);
        await Assert.That(liveText).DoesNotContain("导入事件").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Diagnosis_over_three_switches_to_compact_blocks_and_more_opens_center()
    {
        var diagnosis = new FakeDiagnosisService { ExtraCount = 10 };
        AppRuntime runtime = CreateRuntime(history: PopulatedHistory(), diagnosis: diagnosis);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        await model.LoadDiagnosisAsync(force: true);
        host.RunFrames(20);

        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-banner")).Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-compact")).Count).IsEqualTo(10);
        Element more = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-compact-more"))).HasSingleItem();
        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(12);
        Rect rect = more.GetBoundingClientRect();
        double x = rect.Left + rect.Width / 2;
        double y = rect.Top + rect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SettingsOpen).IsTrue();
        await Assert.That(model.Ui.Peek().SettingsCategory).IsEqualTo("alerts");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0).Because("the warning history starts collapsed");
        Element disclosure = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-disclosure"))).HasSingleItem();
        await Assert.That(disclosure.GetAttribute("aria-expanded")).IsEqualTo("false");
        ClickElementCenter(host, disclosure);
        await Assert.That(model.Ui.Peek().SettingsWarningHistoryExpanded).IsTrue();
        List<Element> warningRows = host.FindAll(e => HasClassToken(e, "wt-warn-history-row"));
        await Assert.That(warningRows.Count).IsEqualTo(12);
        await Assert.That(warningRows[0].GetAttribute("title")).Contains("疑似资源泄漏").WithComparison(StringComparison.Ordinal).Because("hover tooltip exposes the full warning content");
        ClickElementCenter(host, host.FindAll(e => HasClassToken(e, "wt-warn-disclosure")).Single());
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0).Because("collapsing hides the loaded rows again");
    }

    [Test]
    public async Task Diagnosis_banner_toggle_and_warning_history_center_work()
    {
        var diagnosis = new FakeDiagnosisService();
        AppRuntime runtime = CreateRuntime(history: PopulatedHistory(), diagnosis: diagnosis);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        await model.LoadDiagnosisAsync(force: true);
        host.RunFrames(20);

        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(2);
        Element stripHead = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-strip-head"))).HasSingleItem();
        await Assert.That(stripHead.TextContent).Contains("诊断提醒").WithComparison(StringComparison.Ordinal);
        Element toggle = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-switch"))).HasSingleItem();
        Rect toggleRect = toggle.GetBoundingClientRect();
        double tx = toggleRect.Left + toggleRect.Width / 2;
        double ty = toggleRect.Top + toggleRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, tx, ty, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, tx, ty, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.Diagnosis.ShowBanners).IsFalse().Because("the inline switch turns diagnosis banners off");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-banner")).Count).IsEqualTo(0);
        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(2).Because("history survives hiding the banners");

        model.OpenWarningCenter();
        host.RunFrames(20);
        string centerText = host.Root.RootElement.TextContent;
        await Assert.That(centerText).Contains("历史警告").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0).Because("opening the warning center shows the collapsed warning history first");
        Element disclosure = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-disclosure"))).HasSingleItem();
        ClickElementCenter(host, disclosure);
        centerText = host.Root.RootElement.TextContent;
        await Assert.That(centerText).Contains("疑似资源泄漏").WithComparison(StringComparison.Ordinal);
        List<Element> historyRows = host.FindAll(e => HasClassToken(e, "wt-warn-history-row"));
        await Assert.That(historyRows.Count).IsEqualTo(2);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-scroll")).Count).IsEqualTo(1);
        WarningHistoryEntry cpuEntry = model.WarningHistory.Value.First(e => e.Title == "CPU 高负载");
        await Assert.That(cpuEntry.ProcessKey).IsNotNull().Because("diagnosis evidence captures a jump target");
        model.OpenWarningHistoryEntry(new WarningHistoryEntry(
            1_700_000_000_000,
            "diagnosis",
            "warning",
            "CPU 指标跳转",
            "CPU 指标",
            Metric: HistoryMetricKind.Cpu));
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SettingsOpen).IsFalse();
        await Assert.That(model.Ui.Peek().Page).IsEqualTo(AppPage.Performance).Because("history entry jumps to its evidence target");

        model.SetDiagnosisBannersEnabled(true);
        model.SetPage(AppPage.Processes);
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-banner")).Count).IsEqualTo(2);
        Element bannerClose = host.FindAll(e => HasClassToken(e, "wt-icon-btn") && (e.GetAttribute("aria-label") ?? string.Empty).Contains("关闭全部诊断提醒", StringComparison.Ordinal)).First();
        Rect closeRect = bannerClose.GetBoundingClientRect();
        double cx = closeRect.Left + closeRect.Width / 2;
        double cy = closeRect.Top + closeRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, cx, cy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, cx, cy, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.Diagnosis.ShowBanners).IsFalse().Because("closing a banner disables diagnosis banners globally and stays in sync with Settings");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-diag-banner")).Count).IsEqualTo(0);
        model.SetDiagnosisBannersEnabled(true);
        host.RunFrames(10);

        int beforeToast = model.WarningHistory.Value.Count;
        model.ShowToast("测试警告提示", NoticeKind.Warning);
        host.RunFrames(10);
        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(beforeToast + 1);
        await Assert.That(model.WarningHistory.Value[0].Source).IsEqualTo("toast");
        Element toast = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-toast"))).HasSingleItem();
        Element toastClose = toast.Children.First(child => HasClassToken(child, "wt-icon-btn"));
        Rect toastCloseRect = toastClose.GetBoundingClientRect();
        double tx2 = toastCloseRect.Left + toastCloseRect.Width / 2;
        double ty2 = toastCloseRect.Top + toastCloseRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, tx2, ty2, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, tx2, ty2, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().Toast).IsNull();
        await Assert.That(model.Settings.Diagnosis.ShowToastWarnings).IsFalse().Because("closing a warning/error toast turns off the matching Settings switch");

        model.ShowToast("静默记录警告", NoticeKind.Warning);
        host.RunFrames(10);
        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(beforeToast + 2).Because("hidden warning toasts still enter history");
        await Assert.That(model.Ui.Peek().Toast).IsNull().Because("warning/error toast display can be switched off");

        model.UpdateSettings(s => s.Diagnosis.ShowToastWarnings = true);
        model.ShowToast("恢复显示警告", NoticeKind.Warning);
        host.RunFrames(10);
        await Assert.That(model.Ui.Peek().Toast).IsNotNull().Because("turning the Settings switch back on restores warning/error toast banners");
    }

    [Test]
    public async Task Settings_warning_history_loading_is_lazy_bounded_and_collapsible()
    {
        AppSettings settings = ChineseSettings();
        settings.Diagnosis.History = Enumerable.Range(0, DiagnosisSettings.MaxHistoryEntries)
            .Select(i => new WarningHistoryEntry(1_700_000_000_000 + i, "diagnosis", "warning", $"旧警告 {i}", $"旧摘要 {i}"))
            .ToList();
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.OpenSettings("alerts");
        host.RunFrames(20);

        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0).Because("history warnings are collapsed by default");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-scroll")).Count).IsEqualTo(0);
        Element disclosure = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-disclosure"))).HasSingleItem();
        await Assert.That(disclosure.GetAttribute("aria-expanded")).IsEqualTo("false");

        // A newer warning arrives in persisted storage while the list is collapsed; expanding reloads the latest 50.
        model.Settings.Diagnosis.History.Insert(0, new WarningHistoryEntry(1_800_000_000_000, "diagnosis", "warning", "最新动态警告", "最新摘要"));
        ClickElementCenter(host, disclosure);
        await Assert.That(model.Ui.Peek().SettingsWarningHistoryExpanded).IsTrue();
        await Assert.That(model.WarningHistory.Value.Count).IsEqualTo(DiagnosisSettings.MaxHistoryEntries);
        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-warn-history-row"));
        await Assert.That(rows.Count).IsEqualTo(DiagnosisSettings.MaxHistoryEntries);
        await Assert.That(rows[0].TextContent).Contains("最新动态警告").WithComparison(StringComparison.Ordinal);
        Element scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-scroll"))).HasSingleItem();
        await Assert.That(scroll.GetBoundingClientRect().Height).IsLessThanOrEqualTo(302f).Because("the expanded list is internally bounded so it does not consume the whole settings page");
        await Assert.That(ShellStyles.Css).Contains(".wt-warn-history-scroll { max-height: 300px; overflow-y: auto; overflow-x: hidden; padding-right: 2px; }");

        Element expandedDisclosure = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-disclosure"))).HasSingleItem();
        await Assert.That(expandedDisclosure.GetAttribute("aria-expanded")).IsEqualTo("true");
        ClickElementCenter(host, expandedDisclosure);
        await Assert.That(model.Ui.Peek().SettingsWarningHistoryExpanded).IsFalse();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-scroll")).Count).IsEqualTo(0);

        ClickElementCenter(host, host.FindAll(e => HasClassToken(e, "wt-warn-disclosure")).Single());
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(DiagnosisSettings.MaxHistoryEntries);
        model.CloseSettings();
        host.RunFrames(10);
        model.OpenSettings("alerts");
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-warn-history-row")).Count).IsEqualTo(0).Because("reopening settings resets warning history to collapsed");
    }

    [Test]
    public async Task Management_pages_share_clickable_column_sorting_with_aria_state()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("GammaSvc", "Gamma Service", "Gamma", ServiceState.Stopped, ServiceStartType.Disabled, false, null, "LocalSystem", @"C:\gamma.exe", "Zeta", [], [], true, false));
        services.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha", ServiceState.Running, ServiceStartType.Manual, false, 10, "LocalSystem", @"C:\alpha.exe", "Alpha", [], [], true, false));
        services.Items.Add(new ServiceInfo("BetaSvc", "Beta Service", "Beta", ServiceState.Paused, ServiceStartType.Automatic, false, 30, "LocalSystem", @"C:\beta.exe", "Beta", [], [], true, true));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("alpha", "Alpha Startup", "Zeta", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\alpha.exe\"", @"C:\alpha.exe", false, false, "HKCU\\Run"));
        startup.Items.Add(new StartupItem("beta", "Beta Startup", null, null, true, StartupLocationKind.AppPackage, "pkg!task", null, false, false, "PFN"));
        startup.Items.Add(new StartupItem("gamma", "Gamma Startup", "Alpha Publisher", "有效", true, StartupLocationKind.StartupFolderUser, "\"C:\\gamma.exe\"", @"C:\gamma.exe", false, false, "Startup"));
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("c1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "9.9.9.9", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\alpha.exe", new ProcessKey(100, 1000)));
        connections.Items.Add(new ConnectionInfo("c2", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv6, "::1", 5353, "*", 0, ConnectionState.Unknown, 0, "未知"));
        connections.Items.Add(new ConnectionInfo("c3", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "0.0.0.0", 8080, "*", 0, ConnectionState.Listen, 200, "beta.exe", @"C:\beta.exe", new ProcessKey(200, 1000)));

        AppRuntime runtime = CreateRuntime(services: services, startup: startup, connections: connections);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;

        Element FindHeader(string label) => host.FindAll(e =>
            HasClassToken(e, "wt-mt-hcell")
            && (e.GetAttribute("class") ?? string.Empty).Contains("sortable", StringComparison.Ordinal)
            && e.TextContent.StartsWith(label, StringComparison.Ordinal)).First();

        void ClickHeader(string label)
        {
            Element header = FindHeader(label);
            Rect rect = header.GetBoundingClientRect();
            double x = rect.Left + (rect.Width * 0.35);
            double y = rect.Top + (rect.Height / 2);
            SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(12);
        }

        string[] RowTitles() => host.FindAll(e => HasClassToken(e, "wt-mt-row") && e.GetAttribute("aria-label") is not null)
            .Select(e => e.GetAttribute("aria-label")!.Split(',', '，')[0])
            .ToArray();

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-mt-hcell") && HasClassToken(e, "sortable")).Count).IsEqualTo(7);
        ClickHeader("PID");
        await Assert.That(model.Ui.Peek().ServiceSortKey).IsEqualTo(ServiceSortKey.Pid);
        await Assert.That(model.Ui.Peek().ServiceSortDescending).IsFalse();
        Element pidHeader = FindHeader("PID");
        await Assert.That(pidHeader.GetAttribute("aria-sort")).IsEqualTo("ascending");
        await Assert.That(pidHeader.Children.Any(c => HasClassToken(c, "wt-sort-arrow") && !HasClassToken(c, "wt-sort-idle"))).IsTrue();
        await Assert.That(RowTitles()).IsEquivalentTo(["Alpha Service", "Beta Service", "Gamma Service"], CollectionOrdering.Matching);
        ClickHeader("PID");
        await Assert.That(model.Ui.Peek().ServiceSortDescending).IsTrue();
        await Assert.That(FindHeader("PID").GetAttribute("aria-sort")).IsEqualTo("descending");
        await Assert.That(RowTitles()).IsEquivalentTo(["Beta Service", "Alpha Service", "Gamma Service"], CollectionOrdering.Matching);
        ClickHeader("状态");
        await Assert.That(model.Ui.Peek().ServiceSortKey).IsEqualTo(ServiceSortKey.Status);
        await Assert.That(model.Ui.Peek().ServiceSortDescending).IsFalse();
        await Assert.That(RowTitles()[0]).IsEqualTo("Gamma Service");

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-mt-hcell") && HasClassToken(e, "sortable")).Count).IsEqualTo(6);
        ClickHeader("发布者");
        await Assert.That(model.Ui.Peek().StartupSortKey).IsEqualTo(StartupSortKey.Publisher);
        await Assert.That(FindHeader("发布者").GetAttribute("aria-sort")).IsEqualTo("ascending");
        await Assert.That(RowTitles()).IsEquivalentTo(["Gamma Startup", "Alpha Startup", "Beta Startup"], CollectionOrdering.Matching);
        ClickHeader("发布者");
        await Assert.That(model.Ui.Peek().StartupSortDescending).IsTrue();
        await Assert.That(FindHeader("发布者").GetAttribute("aria-sort")).IsEqualTo("descending");
        await Assert.That(RowTitles()).IsEquivalentTo(["Alpha Startup", "Gamma Startup", "Beta Startup"], CollectionOrdering.Matching);
        ClickHeader("启动影响");
        await Assert.That(model.Ui.Peek().StartupSortKey).IsEqualTo(StartupSortKey.Impact);
        await Assert.That(FindHeader("启动影响").GetAttribute("aria-sort")).IsEqualTo("ascending");

        model.SetPage(AppPage.Connections);
        model.SetConnectionGrouped(false);
        model.SetConnectionHideSystem(false);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-mt-hcell") && HasClassToken(e, "sortable")).Count).IsEqualTo(8);
        ClickHeader("协议");
        await Assert.That(model.Ui.Peek().ConnectionSortKey).IsEqualTo(ConnectionSortKey.Protocol);
        await Assert.That(FindHeader("协议").GetAttribute("aria-sort")).IsEqualTo("ascending");
        string connectedLabels = string.Join('\n', host.FindAll(e => HasClassToken(e, "wt-mt-row") && e.GetAttribute("aria-label") is not null).Select(e => e.GetAttribute("aria-label")!));
        await Assert.That(connectedLabels.IndexOf("PID 100", StringComparison.Ordinal)).IsLessThan(connectedLabels.IndexOf("PID 200", StringComparison.Ordinal));
        await Assert.That(connectedLabels.IndexOf("PID 200", StringComparison.Ordinal)).IsLessThan(connectedLabels.IndexOf("PID 0", StringComparison.Ordinal));
        ClickHeader("协议");
        await Assert.That(model.Ui.Peek().ConnectionSortDescending).IsTrue();
        await Assert.That(FindHeader("协议").GetAttribute("aria-sort")).IsEqualTo("descending");
        connectedLabels = string.Join('\n', host.FindAll(e => HasClassToken(e, "wt-mt-row") && e.GetAttribute("aria-label") is not null).Select(e => e.GetAttribute("aria-label")!));
        await Assert.That(connectedLabels.IndexOf("PID 0", StringComparison.Ordinal)).IsLessThan(connectedLabels.IndexOf("PID 100", StringComparison.Ordinal));
    }

    [Test]
    public async Task Settings_privacy_toggle_masks_sensitive_fields_and_reveals_when_enabled()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha description", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Program Files\Alpha\Alpha.exe", "Net", [], [], false, false));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("alpha", "Alpha Startup", "Alpha Publisher", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Alpha\\alpha.exe\" --token secret", @"C:\Program Files\Alpha\alpha.exe", false, false, "HKCU\\Run"));
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("tcp", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "192.168.1.20", 50500, "10.0.0.5", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\Program Files\Alpha\alpha.exe", new ProcessKey(100, 1000)));
        AppRuntime runtime = CreateRuntime(services: services, startup: startup, connections: connections);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        model.OpenSettings("permission");
        host.RunFrames(20);
        Element privacySwitch = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-switch") && e.GetAttribute("aria-label") == "显示敏感信息")).HasSingleItem();
        await Assert.That(HasClassToken(privacySwitch, "on")).IsTrue().Because("sensitive info is visible by default");
        Rect switchRect = privacySwitch.GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Down, switchRect.Left + switchRect.Width / 2, switchRect.Top + switchRect.Height / 2, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, switchRect.Left + switchRect.Width / 2, switchRect.Top + switchRect.Height / 2, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.Privacy.ShowSensitiveInfo).IsFalse();
        await Assert.That(page.Model!.Settings.Privacy.ShowSensitiveInfo).IsFalse();
        model.CloseSettings();

        // Process table hover card and process detail hide paths and accounts when masking is on.
        string path = @"C:\Windows\notepad.exe";
        ProcessRow[] data = ProcessRowFactory.CreateSynthetic(4);
        ProcessViewRow[] view = ProcessViewLogic.BuildView(data, null, ProcessSort.Default, ProcessViewMode.List);
        var table = new ProcessTable
        {
            Model = model,
            Rows = view,
            Columns = ProcessRow.DefaultColumns,
            Selected = new HashSet<ProcessKey>(),
            RowHeight = 32,
        };
        var tableHost = new UiHost(new TableHost(table), 1240, 800, manualClock: true);
        Element scroll = await Assert.That(tableHost.FindAll(e => HasClass(e, "wt-pt-scroll"))).HasSingleItem();
        Rect scrollRect = scroll.GetBoundingClientRect();
        SendPointer(tableHost, RawPointerEventType.Move, scrollRect.Left + 160, scrollRect.Top + 16, PointerButtons.None, PointerButtons.None);
        tableHost.RunFrames(4);
        tableHost.AdvanceHover(320);
        string hoverCard = table.LastHoverTooltipText;
        await Assert.That(hoverCard).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(hoverCard).DoesNotContain(path).Because("hover card path is redacted");

        model.SetPage(AppPage.Processes);
        host.RunFrames(20);
        ProcessRowView firstDetail = model.Snapshot.Peek().Rows[0];
        string firstPath = firstDetail.Path ?? string.Empty;
        model.OpenDetail(firstDetail.ToRow());
        host.RunFrames(20);
        Element sheet = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
        string processDetail = sheet.TextContent;
        await Assert.That(processDetail).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        if (firstPath.Length > 0)
        {
            await Assert.That(processDetail).DoesNotContain(firstPath).Because("process detail path is redacted");
        }
        List<Element> headerBadges = host.FindAll(e => HasClassToken(e, "wt-sheet-badges"));
        await Assert.That(headerBadges.Count).IsGreaterThan(0);
        model.CloseDetail();
        host.RunFrames(10);

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(10);
        model.OpenServiceDetail(services.Items[0]);
        host.RunFrames(20);
        string serviceText = host.Root.RootElement.TextContent;
        await Assert.That(serviceText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(serviceText).DoesNotContain(@"C:\Program Files\Alpha\Alpha.exe").Because("service detail path is redacted");
        await Assert.That(serviceText).DoesNotContain("LocalSystem").Because("service detail account is redacted");

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(10);
        model.OpenStartupDetail(startup.Items[0]);
        host.RunFrames(20);
        string startupText = host.Root.RootElement.TextContent;
        await Assert.That(startupText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupText).DoesNotContain("--token secret").Because("startup command is redacted");
        await Assert.That(startupText).DoesNotContain(@"C:\Program Files\Alpha\alpha.exe").Because("startup target path is redacted");
        await Assert.That(host.FindAll(e => (e.GetAttribute("title") ?? string.Empty).Contains("HKCU\\Run", StringComparison.Ordinal)).Count).IsEqualTo(0).Because("startup scope tooltip path is redacted");
        await Assert.That(host.FindAll(e => (e.GetAttribute("title") ?? string.Empty).Contains("已脱敏", StringComparison.Ordinal)).Count).IsGreaterThan(0);

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(10);
        string connectionListText = host.Root.RootElement.TextContent;
        await Assert.That(connectionListText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionListText).DoesNotContain(@"C:\Program Files\Alpha\alpha.exe").Because("connection list subtitle process path is redacted");
        model.OpenConnectionDetail(connections.Items[0]);
        host.RunFrames(20);
        string connectionText = host.Root.RootElement.TextContent;
        await Assert.That(connectionText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionText).DoesNotContain("192.168.1.20").Because("local address is redacted");
        await Assert.That(connectionText).DoesNotContain("10.0.0.5").Because("remote address is redacted");

        // Re-enabling the switch restores the real values.
        model.UpdateSettings(s => s.Privacy.ShowSensitiveInfo = true);
        host.RunFrames(20);
        string revealedConnectionText = host.Root.RootElement.TextContent;
        await Assert.That(revealedConnectionText).Contains("192.168.1.20").WithComparison(StringComparison.Ordinal);
        await Assert.That(revealedConnectionText).Contains("10.0.0.5").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Performance_details_show_hardware_sensitive_values_only_when_enabled()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Startup.DefaultPage = AppPage.Performance;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        InjectPeripheralMetrics(model);
        model.Hardware.Value = new HardwareOverview
        {
            CollectedAtUnixMs = 1,
            Memory = new MemoryHardwareInfo
            {
                TotalSlots = 2,
                UsedSlots = 1,
                Modules =
                [
                    new MemoryModuleInfo
                    {
                        Slot = "DIMM_A1",
                        CapacityBytes = 16L * 1024 * 1024 * 1024,
                        Manufacturer = "TestRAM",
                        PartNumber = "PN-TEST",
                        SerialNumber = "MEM-SN-1234",
                    },
                ],
            },
            Disks =
            [
                new DiskHardwareInfo
                {
                    Index = 0,
                    Model = "Test SSD",
                    SerialNumber = "DISK-SN-5678",
                    Volumes = ["C:"],
                },
            ],
            NetworkAdapters =
            [
                new AdapterHardwareInfo
                {
                    Name = "以太网",
                    Description = "Realtek USB 2.5GbE Family Controller",
                    Ipv4 = "192.168.1.20",
                    Ipv6 = "fe80::1b21:5a7c:3e",
                    MacAddress = "00-1B-21-5A-7C-3E",
                },
            ],
            Battery = new BatteryHardwareInfo
            {
                IsPresent = true,
                SerialNumber = "BATT-SN-9012",
                DevicePath = @"\Device\Battery\0001",
            },
        };
        model.UpdateUi(s => s with { SettingsRevision = s.SettingsRevision + 1 });
        host.RunFrames(20);
        model.SetPerformanceDetail(true);
        host.RunFrames(20);

        List<PerformanceResource> resources = PerformancePage.BuildResources(model, model.Snapshot.Peek());
        string DetailText(PerformanceResourceKind kind)
        {
            int index = resources.FindIndex(resource => resource.Kind == kind);
            if (index < 0)
            {
                return string.Empty;
            }

            model.SelectResource(index);
            host.RunFrames(20);
            return host.Root.RootElement.TextContent;
        }

        string memoryText = DetailText(PerformanceResourceKind.Memory);
        await Assert.That(memoryText).Contains("MEM-SN-1234").WithComparison(StringComparison.Ordinal).Because("memory serial is visible by default");
        string diskText = DetailText(PerformanceResourceKind.Disk);
        await Assert.That(diskText).Contains("DISK-SN-5678").WithComparison(StringComparison.Ordinal);
        string networkText = DetailText(PerformanceResourceKind.Network);
        await Assert.That(networkText).Contains("192.168.1.20").WithComparison(StringComparison.Ordinal);
        await Assert.That(networkText).Contains("fe80::1b21:5a7c:3e").WithComparison(StringComparison.Ordinal);
        await Assert.That(networkText).Contains("00-1B-21-5A-7C-3E").WithComparison(StringComparison.Ordinal);
        string batteryText = DetailText(PerformanceResourceKind.Battery);
        await Assert.That(batteryText).Contains("BATT-SN-9012").WithComparison(StringComparison.Ordinal);
        await Assert.That(batteryText).Contains(@"\Device\Battery\0001").WithComparison(StringComparison.Ordinal);

        model.UpdateSettings(s => s.Privacy.ShowSensitiveInfo = false);
        host.RunFrames(20);
        memoryText = DetailText(PerformanceResourceKind.Memory);
        await Assert.That(memoryText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(memoryText).DoesNotContain("MEM-SN-1234").Because("memory serial masks with the privacy switch");
        await Assert.That(memoryText).DoesNotContain("（脱敏）").Because("the field label no longer claims a hard-coded redaction");
        diskText = DetailText(PerformanceResourceKind.Disk);
        await Assert.That(diskText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(diskText).DoesNotContain("DISK-SN-5678");
        networkText = DetailText(PerformanceResourceKind.Network);
        await Assert.That(networkText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(networkText).DoesNotContain("192.168.1.20");
        await Assert.That(networkText).DoesNotContain("fe80::1b21:5a7c:3e");
        await Assert.That(networkText).DoesNotContain("00-1B-21-5A-7C-3E");
        batteryText = DetailText(PerformanceResourceKind.Battery);
        await Assert.That(batteryText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(batteryText).DoesNotContain("BATT-SN-9012");
        await Assert.That(batteryText).DoesNotContain(@"\Device\Battery\0001");

        // The network overview hardware facts hide IPv4/IPv6 as well.
        model.SetPerformanceDetail(false);
        networkText = DetailText(PerformanceResourceKind.Network);
        await Assert.That(networkText).Contains("已脱敏").WithComparison(StringComparison.Ordinal);
        await Assert.That(networkText).DoesNotContain("192.168.1.20");
        await Assert.That(networkText).DoesNotContain("fe80::1b21:5a7c:3e");

        model.UpdateSettings(s => s.Privacy.ShowSensitiveInfo = true);
        host.RunFrames(20);
        networkText = DetailText(PerformanceResourceKind.Network);
        await Assert.That(networkText).Contains("192.168.1.20").WithComparison(StringComparison.Ordinal);
        await Assert.That(networkText).Contains("fe80::1b21:5a7c:3e").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Process_detail_refresh_updates_bound_values_without_rebuilding_tree()
    {
        var time = new HeadlessTimeProvider();
        AppRuntime runtime = CreateRuntime(snapshotSource: new SimpleProcessSource(), timeProvider: time);
        await runtime.Sampler.SampleOnceAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        ProcessRowView first = model.Snapshot.Peek().Rows.First(r => r.Pid == 100);
        model.OpenDetail(first);
        host.RunFrames(20);
        int builds = model.DetailBuildCount;
        string before = host.Root.RootElement.TextContent;

        time.Advance(TimeSpan.FromSeconds(1));
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);

        ProcessRowView live = model.Snapshot.Peek().Rows.First(r => r.Pid == 100);
        string after = host.Root.RootElement.TextContent;
        await Assert.That(model.DetailBuildCount).IsEqualTo(builds).Because("a metrics-only snapshot refresh updates bound detail values without rebuilding the detail tree");
        await Assert.That(after).IsNotEqualTo(before);
        await Assert.That(after).Contains(MetricFormatter.FormatPercent(live.CpuPercent)).WithComparison(StringComparison.Ordinal);
        await Assert.That(after).Contains(MetricFormatter.FormatBytes(live.WorkingSetBytes)).WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel")).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Process_detail_rebuilds_on_structural_exit_and_shows_exited_state()
    {
        var source = new ExitingProcessSource();
        AppRuntime runtime = CreateRuntime(snapshotSource: source);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        ProcessRowView row = model.Snapshot.Peek().Rows.First(r => r.Pid == 100);
        model.OpenDetail(row);
        host.RunFrames(20);
        int builds = model.DetailBuildCount;
        await Assert.That(host.Root.RootElement.TextContent).Contains("demo.exe").WithComparison(StringComparison.Ordinal);

        source.IncludeDemo = false;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        host.RunFrames(20);
        await Assert.That(model.DetailBuildCount).IsGreaterThan(builds).Because("process exit is a structural detail change");
        string text = host.Root.RootElement.TextContent;
        await Assert.That(text).Contains("进程已退出").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("该进程已不在当前快照中").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Detail_sheet_uses_shared_slide_animation_and_header()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800, manualClock: true);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        ProcessRowView first = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(first.ToRow());
        host.RunFrames(20);

        Element content = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-content"))).HasSingleItem();
        Element panel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
        Rect contentRect = content.GetBoundingClientRect();
        Rect panelRect = panel.GetBoundingClientRect();
        await Assert.That(Math.Abs(panelRect.Right - contentRect.Right)).IsLessThanOrEqualTo(1f).Because("the detail drawer is anchored to the window's right edge, not the left");
        await Assert.That(panelRect.Left).IsGreaterThan(contentRect.Left + (contentRect.Width * 0.25f));
        await Assert.That(HasClassToken(panel, "wt-sheet-enter")).IsFalse().Because("offscreen screenshots and non-animated hosts render the final sheet state");
        await Assert.That(panel.Children.Any(e => HasClassToken(e, "wt-sheet-header"))).IsTrue();
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-icon")).Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-header")).Count).IsEqualTo(1);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-body")).Count).IsEqualTo(1);
        List<Element> badges = host.FindAll(e => HasClassToken(e, "wt-sheet-badges"));
        await Assert.That(badges.Count).IsEqualTo(1);
        await Assert.That(badges[0].Children.Count).IsGreaterThan(0).Because("shared sheet header preserves status badges");

        model.CloseDetail();
        host.RunFrames(4);
        page.AutoRefresh = true;
        model.OpenDetail(first.ToRow());
        host.RunFrames(1);
        Element animatedPanel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
        await Assert.That(HasClassToken(animatedPanel, "wt-sheet-enter")).IsTrue().Because("opening the detail sheet in the live shell plays the right-edge slide-in animation");
        Rect animatedRect = animatedPanel.GetBoundingClientRect();
        await Assert.That(animatedRect.Right).IsGreaterThanOrEqualTo(contentRect.Right - 1f).Because("the slide-in animation starts from the right edge and never enters from the left");

        model.CloseDetail();
        host.RunFrames(6);
        Element leavingPanel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
        await Assert.That(HasClassToken(leavingPanel, "wt-sheet-leave")).IsTrue().Because("closing the detail drawer slides it back out toward the right edge");
        await Assert.That(HasClassToken(leavingPanel, "wt-sheet-enter")).IsFalse();
        host.AdvanceHover(260);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel")).Count).IsEqualTo(0).Because("the leaving drawer unmounts after its slide-out animation completes");

        string css = ShellStyles.Css;
        await Assert.That(css).Contains("--wt-motion-sheet-in: 260ms;");
        await Assert.That(css).Contains("--wt-motion-sheet-out: 200ms;");
        await Assert.That(css).Contains(".wt-sheet-panel.wt-sheet-enter { animation: wt-sheet-in-right var(--wt-motion-sheet-in) var(--wt-ease-out) both; }");
        await Assert.That(css).Contains(".wt-sheet-panel.wt-sheet-leave { animation: wt-sheet-out-right var(--wt-motion-sheet-out) var(--wt-ease-standard) both; pointer-events: none; }");
        await Assert.That(css).Contains("@keyframes wt-sheet-in-right {");
        await Assert.That(css).Contains("from { transform: translate3d(100%, 0, 0); }");
        await Assert.That(css).Contains("@keyframes wt-sheet-out-right {");
        await Assert.That(css).Contains("to { transform: translate3d(100%, 0, 0); }");
        await Assert.That(css).Contains("@keyframes wt-sheet-in-up {");
        await Assert.That(css).Contains("@keyframes wt-sheet-out-down {");
        await Assert.That(css).Contains(".wt-sheet-panel.wt-sheet-enter { animation-name: wt-sheet-in-up; }");
        await Assert.That(css).Contains(".wt-sheet-panel.wt-sheet-leave { animation-name: wt-sheet-out-down; }");
        await Assert.That(css).Contains(".wt-sheet-card, .wt-sheet-body > .wt-info-card { padding: 13px 15px; border-radius: 10px; border: 1px solid var(--wt-border-subtle); background: var(--wt-surface);");
        await Assert.That(css).Contains("position: absolute; top: 0; right: 0; bottom: 0; left: auto;");
    }

    [Test]
    public async Task Minimum_window_list_details_stay_right_side_with_compact_two_column_cards()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha description", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Program Files\Alpha\Alpha.exe", "Net", [], [], false, false));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("alpha", "Alpha Startup", "Alpha Publisher", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Alpha\\alpha.exe\" --token secret", @"C:\Program Files\Alpha\alpha.exe", false, false, "HKCU\\Run"));
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("tcp", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "192.168.1.20", 50500, "10.0.0.5", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\Program Files\Alpha\alpha.exe", new ProcessKey(100, 1000), 2048, 4096, TimeSpan.FromSeconds(90)));
        AppRuntime runtime = CreateRuntime(services: services, startup: startup, connections: connections);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, (float)ResizeConstraints.WindowMinWidth, (float)ResizeConstraints.WindowMinHeight);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        Element Content() => host.FindAll(e => HasClassToken(e, "wt-content")).Single();
        Element StatusBar() => host.FindAll(e => HasClassToken(e, "wt-statusbar")).Single();
        Element Panel() => host.FindAll(e => HasClassToken(e, "wt-sheet-panel")).Single();
        Element WidthHandle() => host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-v")).Single();
        Element HeightHandle() => host.FindAll(e => HasClassToken(e, "wt-sheet-resizer-h")).Single();

        async Task VerifyMinimumSheetAsync(string name)
        {
            Rect contentRect = Content().GetBoundingClientRect();
            Rect panelRect = Panel().GetBoundingClientRect();
            await Assert.That(panelRect.Right).IsLessThanOrEqualTo(contentRect.Right + 1f).Because($"{name} sheet stays anchored to the right edge");
            await Assert.That((double)panelRect.Width).IsCloseTo(ResizeConstraints.SheetDefaultWidth, 3d).Because($"{name} sheet keeps its default desktop width");
            await Assert.That(panelRect.Left).IsGreaterThanOrEqualTo(contentRect.Left + (float)ResizeConstraints.SheetMainMinWidth).Because($"{name} keeps the main list area at least 300 px visible");
            await Assert.That(panelRect.Top).IsGreaterThanOrEqualTo(contentRect.Top - 1f);
            await Assert.That(panelRect.Bottom).IsLessThanOrEqualTo(StatusBar().GetBoundingClientRect().Top + 1f);
            await Assert.That(HeightHandle().GetBoundingClientRect().Width).IsLessThanOrEqualTo(0.1f).Because($"{name} sheet does not collapse into a bottom drawer at 800 px");
            await Assert.That((double)WidthHandle().GetBoundingClientRect().Width).IsGreaterThanOrEqualTo(6d).Because($"{name} sheet keeps its width resize handle");

            List<Element> stats = host.FindAll(e => HasClassToken(e, "wt-detail-stat"));
            await Assert.That(stats.Count).IsGreaterThanOrEqualTo(2);
            Rect first = stats[0].GetBoundingClientRect();
            Rect second = stats[1].GetBoundingClientRect();
            await Assert.That(Math.Abs(first.Top - second.Top)).IsLessThan(1.5f).Because($"{name} overview stats keep two columns");
            await Assert.That(second.Left).IsGreaterThan(first.Right);
            await Assert.That((double)first.Width).IsLessThan((double)panelRect.Width * 0.5d).Because($"{name} stat cards are not stretched full width");
            Element body = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-body"))).HasSingleItem();
            Rect bodyRect = body.GetBoundingClientRect();
            await Assert.That(bodyRect.Right).IsLessThanOrEqualTo(panelRect.Right + 1f);
            await Assert.That(bodyRect.Left).IsGreaterThanOrEqualTo(panelRect.Left - 1f);
        }

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        model.OpenServiceDetail(services.Items[0]);
        host.RunFrames(20);
        await VerifyMinimumSheetAsync("service");
        model.CloseServiceDetail();
        host.RunFrames(20);

        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        model.OpenStartupDetail(startup.Items[0]);
        host.RunFrames(20);
        await VerifyMinimumSheetAsync("startup");
        model.CloseStartupDetail();
        host.RunFrames(20);

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        model.OpenConnectionDetail(connections.Items[0]);
        host.RunFrames(20);
        await VerifyMinimumSheetAsync("connection");
        model.CloseConnectionDetail();
        host.RunFrames(20);

        model.SetPage(AppPage.Processes);
        model.OpenDetail(model.Snapshot.Peek().Rows[0]);
        host.RunFrames(20);
        await VerifyMinimumSheetAsync("process");
    }

    [Test]
    public async Task Detail_drawers_share_right_edge_layout_and_targeted_sections_across_pages()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("AlphaSvc", "Alpha Service", "Alpha description", ServiceState.Running, ServiceStartType.Automatic, false, 100, "LocalSystem", @"C:\Program Files\Alpha\Alpha.exe", "Net", [], [], false, false));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("alpha", "Alpha Startup", "Alpha Publisher", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Alpha\\alpha.exe\" --token secret", @"C:\Program Files\Alpha\alpha.exe", false, false, "HKCU\\Run"));
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("tcp", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "192.168.1.20", 50500, "10.0.0.5", 443, ConnectionState.Established, 100, "alpha.exe", @"C:\Program Files\Alpha\alpha.exe", new ProcessKey(100, 1000), 2048, 4096, TimeSpan.FromSeconds(90)));
        connections.Items.Add(new ConnectionInfo("udp", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, "0.0.0.0", 5353, "*", 0, ConnectionState.Unknown, 0, "System", null, null));
        AppRuntime runtime = CreateRuntime(services: services, startup: startup, connections: connections);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        async Task VerifyRightSheetAsync(string name)
        {
            Element content = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-content"))).HasSingleItem();
            Element panel = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-panel"))).HasSingleItem();
            Rect contentRect = content.GetBoundingClientRect();
            Rect panelRect = panel.GetBoundingClientRect();
            await Assert.That(Math.Abs(panelRect.Right - contentRect.Right)).IsLessThanOrEqualTo(1f).Because($"{name} detail drawer is anchored to the right edge");
            await Assert.That(panelRect.Left).IsGreaterThan(contentRect.Left + (contentRect.Width * 0.25f)).Because($"{name} detail drawer does not cover the left side");
            await Assert.That(panelRect.Width).IsBetween(360f, 640f);
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-icon")).Count).IsEqualTo(1).Because($"{name} detail uses the unified header icon tile");
            List<Element> cards = host.FindAll(e => HasClassToken(e, "wt-sheet-card") || HasClassToken(e, "wt-info-card"));
            await Assert.That(cards.Count).IsGreaterThanOrEqualTo(2).Because($"{name} detail groups content into unified cards");
        }

        // Process
        model.OpenDetail(model.Snapshot.Peek().Rows[0].ToRow());
        host.RunFrames(20);
        await VerifyRightSheetAsync("process");
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-stat")).Count).IsGreaterThanOrEqualTo(6);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-card")).Count).IsGreaterThanOrEqualTo(3);
        model.CloseDetail();
        host.RunFrames(4);

        // Service
        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(20);
        model.OpenServiceDetail(services.Items[0]);
        host.RunFrames(20);
        await VerifyRightSheetAsync("service");
        string serviceSheet = host.Root.RootElement.TextContent;
        await Assert.That(serviceSheet).Contains("概况").WithComparison(StringComparison.Ordinal);
        await Assert.That(serviceSheet).Contains("服务配置与运行状态").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-stat")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-card")).Count).IsEqualTo(3);
        Element selectedStartType = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-btn") && HasClassToken(e, "active"))).HasSingleItem();
        await Assert.That(selectedStartType.TextContent).Contains("自动").WithComparison(StringComparison.Ordinal);
        model.CloseServiceDetail();
        host.RunFrames(4);

        // Startup
        model.SetPage(AppPage.Startup);
        await model.LoadStartupAsync();
        host.RunFrames(20);
        model.OpenStartupDetail(startup.Items[0]);
        host.RunFrames(20);
        await VerifyRightSheetAsync("startup");
        string startupSheet = host.Root.RootElement.TextContent;
        await Assert.That(startupSheet).Contains("概况").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupSheet).Contains("配置与状态").WithComparison(StringComparison.Ordinal);
        await Assert.That(startupSheet).Contains("启动来源与命令").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-stat")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-card")).Count).IsEqualTo(2);
        model.CloseStartupDetail();
        host.RunFrames(4);

        // Connections
        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(20);
        model.OpenConnectionDetail(connections.Items[0]);
        host.RunFrames(20);
        await VerifyRightSheetAsync("connection");
        string connectionSheet = host.Root.RootElement.TextContent;
        await Assert.That(connectionSheet).Contains("概况").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionSheet).Contains("本地与远端地址").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionSheet).Contains("流量").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionSheet).Contains("时长").WithComparison(StringComparison.Ordinal);
        await Assert.That(connectionSheet).Contains("00:01:30").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-detail-stat")).Count).IsEqualTo(4);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-sheet-card")).Count).IsEqualTo(2);
        model.CloseConnectionDetail();
        host.RunFrames(4);
        model.OpenConnectionDetail(connections.Items[1]);
        host.RunFrames(20);
        await VerifyRightSheetAsync("connection-missing-metrics");
        string missingConnectionSheet = host.Root.RootElement.TextContent;
        await Assert.That(missingConnectionSheet).Contains("需要每连接 ETW 观测").WithComparison(StringComparison.Ordinal);
        await Assert.That(missingConnectionSheet).Contains("需要连接建立观测").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Danger_buttons_use_muted_clay_palette_and_status_badge_blends_with_the_status_bar()
    {
        string css = ShellStyles.Css;
        await Assert.That(css).Contains("--wt-destructive: #b3544c;");
        await Assert.That(css).Contains("--wt-destructive-hover: #9c4740;");
        await Assert.That(css).Contains("--wt-danger: #9f4a43;");
        await Assert.That(css).Contains("--wt-danger-soft: rgba(159, 74, 67, 0.10);");
        await Assert.That(css).Contains("--wt-danger-border: rgba(159, 74, 67, 0.24);");
        await Assert.That(css).Contains("--wt-destructive: #a65e57;");
        await Assert.That(css).Contains("--wt-destructive-hover: #b56b64;");
        await Assert.That(css).Contains("--wt-danger: #d99a93;");
        await Assert.That(css).Contains("--wt-danger-soft: rgba(217, 154, 147, 0.12);");
        await Assert.That(css).Contains("--wt-danger-border: rgba(217, 154, 147, 0.26);");
        await Assert.That(css).Contains(".wt-btn.danger-soft { color: var(--wt-danger); background: var(--wt-surface); border-color: transparent; }");
        await Assert.That(css).Contains(".wt-btn.danger-soft:hover { background: var(--wt-danger-soft); border-color: transparent; box-shadow: inset 0 0 0 1px var(--wt-danger-border); }");
        await Assert.That(css).Contains(".wt-btn.danger:hover { background: var(--wt-destructive-hover); }");
        await Assert.That(css).Contains(".wt-menu-item.destructive { color: var(--wt-danger); }");
        await Assert.That(css).Contains(".wt-win-btn.close:hover { background: var(--wt-destructive); color: #ffffff; }");
        await Assert.That(css).Contains(".wt-toast.error { background: var(--wt-destructive); color: #ffffff; }");
        await Assert.That(css).Contains(".wt-app[data-wt-dark=\"true\"] .wt-sheet-panel { background: var(--wt-card); }");
        await Assert.That(css).Contains(".wt-statusbar .wt-status-badge { flex: none; white-space: nowrap; background: var(--wt-status-bg); border-color: transparent; color: var(--wt-fg2); }");

        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        async Task<(int DR, int DG, int DB)> BadgeDiffAgainstBarAsync()
        {
            Element statusbar = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-statusbar"))).HasSingleItem();
            Element badge = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-status-badge") && e.TextContent.Contains("标准权限", StringComparison.Ordinal))).HasSingleItem();
            Rect barRect = statusbar.GetBoundingClientRect();
            Rect badgeRect = badge.GetBoundingClientRect();
            byte[] pixels = RenderFrame(host);
            (byte R, byte G, byte B) Sample(double x, double y)
            {
                int ix = (int)MathF.Round((float)x);
                int iy = (int)MathF.Round((float)y);
                int offset = ((iy * 1240) + ix) * 4;
                return (pixels[offset], pixels[offset + 1], pixels[offset + 2]);
            }

            (byte R, byte G, byte B) bar = Sample(barRect.Left + (barRect.Width * 0.5f), barRect.Top + 4f);
            (byte R, byte G, byte B) badgeBg = Sample(badgeRect.Left + 3f, badgeRect.Top + (badgeRect.Height * 0.5f));
            return (Math.Abs((int)badgeBg.R - bar.R), Math.Abs((int)badgeBg.G - bar.G), Math.Abs((int)badgeBg.B - bar.B));
        }

        (int DR, int DG, int DB) lightDiff = await BadgeDiffAgainstBarAsync();
        await Assert.That(lightDiff.DR).IsLessThanOrEqualTo(8).Because("light privilege badge background blends into the status bar");
        await Assert.That(lightDiff.DG).IsLessThanOrEqualTo(8);
        await Assert.That(lightDiff.DB).IsLessThanOrEqualTo(8);

        model.UpdateSettings(s => s.Appearance.Theme = WinTask.Domain.AppTheme.Dark);
        host.RunFrames(20);
        (int DR, int DG, int DB) darkDiff = await BadgeDiffAgainstBarAsync();
        await Assert.That(darkDiff.DR).IsLessThanOrEqualTo(8).Because("dark privilege badge background blends into the status bar");
        await Assert.That(darkDiff.DG).IsLessThanOrEqualTo(8);
        await Assert.That(darkDiff.DB).IsLessThanOrEqualTo(8);
    }

    [Test]
    public async Task Process_page_omits_diagnostic_and_warning_icons()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        await Assert.That(host.FindAll(e => e.GetAttribute("aria-label") == "诊断提醒与历史警告").Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-btn") && e.TextContent.Contains("诊断", StringComparison.Ordinal)).Count).IsEqualTo(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-icon-btn") && (e.GetAttribute("aria-label") ?? string.Empty).Contains("诊断提醒", StringComparison.Ordinal)).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Settings_content_fits_narrow_viewports_without_horizontal_overflow()
    {
        foreach ((float width, float height) in new[] { (1024f, 768f), (960f, 600f) })
        {
            AppRuntime runtime = CreateRuntime();
            await runtime.Sampler.SampleOnceAsync();
            var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
            var host = new UiHost(page, width, height);
            page.RefreshNow();
            host.RunFrames(10);
            AppModel model = page.Model!;
            model.OpenSettings("appearance");
            host.RunFrames(20);
            Element scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings-scroll"))).HasSingleItem();
            Rect scrollRect = scroll.GetBoundingClientRect();
            await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings-section-icon")).Count).IsEqualTo(0).Because("settings content headers omit decorative icons");
            await Assert.That(ShellStyles.Css).DoesNotContain(".wt-settings-section-icon");
            List<Element> bodies = host.FindAll(e => HasClassToken(e, "wt-settings-section-body"));
            await Assert.That(bodies.Count).IsEqualTo(13);
            foreach (Element sectionBody in bodies)
            {
                foreach (Element child in sectionBody.Children)
                {
                    Rect rect = child.GetBoundingClientRect();
                    await Assert.That(rect.Left).IsGreaterThanOrEqualTo(scrollRect.Left - 1f).Because($"settings content stays inside the viewport at {width}x{height}");
                    await Assert.That(rect.Right).IsLessThanOrEqualTo(scrollRect.Right + 1f).Because($"settings content does not overflow horizontally at {width}x{height}");
                }
            }

            static bool IsInside(Element element, Element ancestor)
            {
                Element? current = element;
                while (current is not null)
                {
                    if (ReferenceEquals(current, ancestor))
                    {
                        return true;
                    }

                    current = current.Parent;
                }

                return false;
            }

            foreach (Element control in host.FindAll(e => HasClassToken(e, "wt-choice-row") || HasClassToken(e, "wt-field-text") || HasClassToken(e, "wt-btn") || HasClassToken(e, "wt-notice-box")))
            {
                if (!IsInside(control, scroll))
                {
                    continue;
                }

                Rect rect = control.GetBoundingClientRect();
                await Assert.That(rect.Left).IsGreaterThanOrEqualTo(scrollRect.Left - 1f).Because($"settings controls stay inside the viewport at {width}x{height}");
                await Assert.That(rect.Right).IsLessThanOrEqualTo(scrollRect.Right + 1f).Because($"settings controls do not overflow at {width}x{height}");
                if (HasClassToken(control, "wt-notice-box"))
                {
                    foreach (Element textNode in control.Children)
                    {
                        Rect textRect = textNode.GetBoundingClientRect();
                        await Assert.That(textRect.Left).IsGreaterThanOrEqualTo(rect.Left - 0.5f).Because($"notice text starts inside its box at {width}x{height}");
                        await Assert.That(textRect.Right).IsLessThanOrEqualTo(rect.Right + 0.5f).Because($"notice text wraps inside its box instead of overflowing at {width}x{height}");
                    }
                }
            }
        }
    }

    [Test]
    public async Task Settings_update_section_renders_one_compact_informational_box()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;
        model.OpenSettings("update");
        host.RunFrames(20);

        Element title = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings-section-title") && e.TextContent == "更新")).HasSingleItem();
        Element? section = title;
        while (section is not null && !HasClassToken(section, "wt-settings-section"))
        {
            section = section.Parent;
        }

        await Assert.That(section).IsNotNull();
        Element body = await Assert.That(section!.Children.Where(e => HasClassToken(e, "wt-settings-section-body"))).HasSingleItem();
        List<Element> notices = body.Children.Where(e => HasClassToken(e, "wt-notice-box")).ToList();
        await Assert.That(notices.Count).IsEqualTo(1).Because("the update notes share one informational box instead of one card per line");
        string text = notices[0].TextContent;
        Rect noticeRect = notices[0].GetBoundingClientRect();
        List<Element> noticeTextNodes = notices[0].Children.ToList();
        await Assert.That(noticeTextNodes.Count).IsGreaterThan(0);
        foreach (Element textNode in noticeTextNodes)
        {
            Rect textRect = textNode.GetBoundingClientRect();
            await Assert.That((double)textRect.Left).IsGreaterThanOrEqualTo(noticeRect.Left - 0.5);
            await Assert.That((double)textRect.Right).IsLessThanOrEqualTo(noticeRect.Right + 0.5).Because("long update notes wrap inside the notice box instead of overflowing past its right edge");
            await Assert.That((double)textRect.Height).IsGreaterThan(26d).Because("the merged update note wraps to multiple lines at the settings width");
        }

        await Assert.That(text).Contains("仅从 GitHub Releases 检查更新").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("不发送使用数据或设备标识").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).Contains("自动回滚当前版本").WithComparison(StringComparison.Ordinal);
        await Assert.That(text).DoesNotContain("发现更新后，标题栏版本号会显示下载与重启更新入口").WithComparison(StringComparison.Ordinal).Because("the previous three-line notice copy is replaced by one concise explanation");
    }

    [Test]
    public async Task Settings_page_scroll_spy_and_nav_clicks_track_continuous_sections()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        model.OpenSettings("appearance");
        host.RunFrames(20);
        Element scroll = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-settings-scroll"))).HasSingleItem();
        await Assert.That(scroll.ScrollController.MaxOffset.Y).IsGreaterThan(400);
        ScrollController controller = scroll.ScrollController;

        string[] Active()
        {
            return host.FindAll(e => HasClassToken(e, "wt-settings-nav-item") && e.GetStyleOverride("background") is not null)
                .Select(e => e.GetAttribute("aria-label") ?? string.Empty)
                .ToArray();
        }

        await Assert.That(Active()).IsEquivalentTo(["外观"], CollectionOrdering.Matching);

        controller.JumpTo(0, controller.MaxOffset.Y);
        host.RunFrames(12);
        await Assert.That(Active()).IsEquivalentTo(["关于"], CollectionOrdering.Matching);

        Element rulesNav = host.FindAll(e => HasClassToken(e, "wt-settings-nav-item") && e.GetAttribute("aria-label") == "规则").First();
        Rect navRect = rulesNav.GetBoundingClientRect();
        double navX = navRect.Left + (navRect.Width / 2);
        double navY = navRect.Top + (navRect.Height / 2);
        SendPointer(host, RawPointerEventType.Down, navX, navY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, navX, navY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().SettingsCategory).IsEqualTo("rules");
        Element rulesSection = host.FindAll(e => HasClassToken(e, "wt-settings-section") && e.TextContent.StartsWith("规则", StringComparison.Ordinal)).First();
        Rect scrollRect = host.FindAll(e => HasClassToken(e, "wt-settings-scroll")).First().GetBoundingClientRect();
        Rect rulesRect = rulesSection.GetBoundingClientRect();
        await Assert.That((double)(rulesRect.Top - scrollRect.Top)).IsBetween(-40f, 40f);
        await Assert.That(Active()).IsEquivalentTo(["规则"], CollectionOrdering.Matching);

        controller.JumpTo(0, controller.MaxOffset.Y);
        host.RunFrames(12);
        await Assert.That(Active()).IsEquivalentTo(["关于"], CollectionOrdering.Matching);
        rulesNav = host.FindAll(e => HasClassToken(e, "wt-settings-nav-item") && e.GetAttribute("aria-label") == "规则").First();
        navRect = rulesNav.GetBoundingClientRect();
        navX = navRect.Left + (navRect.Width / 2);
        navY = navRect.Top + (navRect.Height / 2);
        SendPointer(host, RawPointerEventType.Down, navX, navY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, navX, navY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(Active()).IsEquivalentTo(["规则"], CollectionOrdering.Matching);
        await Assert.That(controller.OffsetY).IsLessThan(controller.MaxOffset.Y - 100);
    }

    [Test]
    public async Task Settings_history_and_rules_categories_render_controls()
    {
        var rules = new FakeRuleService();
        AppRuntime runtime = CreateRuntime(history: PopulatedHistory(), rules: rules);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        await model.LoadHistoryAsync();
        model.OpenSettings("history");
        host.RunFrames(20);
        string historyText = host.Root.RootElement.TextContent;
        await Assert.That(historyText).Contains("清除历史").WithComparison(StringComparison.Ordinal);
        await Assert.That(historyText).Contains("导出 .wtrace").WithComparison(StringComparison.Ordinal);
        await Assert.That(historyText).Contains("保留时间").WithComparison(StringComparison.Ordinal);
        await Assert.That(historyText).Contains("MCP 只读接口").WithComparison(StringComparison.Ordinal);

        model.OpenSettings("rules");
        host.RunFrames(10);
        string rulesText = host.Root.RootElement.TextContent;
        await Assert.That(rulesText).Contains("新建规则").WithComparison(StringComparison.Ordinal);
        await Assert.That(rulesText).Contains("立即应用").WithComparison(StringComparison.Ordinal);

        model.OpenRuleEditor();
        host.RunFrames(10);
        string editorText = host.Root.RootElement.TextContent;
        await Assert.That(editorText).Contains("匹配方式").WithComparison(StringComparison.Ordinal);
        await Assert.That(editorText).Contains("保存规则").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task Settings_process_grouping_and_partition_choices_update_apps_view_and_reasons()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSectionsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        string zcodeKey = Grouping.PathKeyFor(@"C:\Apps\ZCode.exe", 1);
        string conhostKey = Grouping.PathKeyFor(@"C:\Windows\System32\conhost.exe", 1);
        string childappKey = Grouping.PathKeyFor(@"C:\Apps\childapp.exe", 1);
        string startupappKey = Grouping.PathKeyFor(@"C:\Apps\startupapp.exe", 1);
        ProcessViewRow[] treeRows = model.BuildViewRows();
        await Assert.That(treeRows.Any(r => r.IsSection)).IsTrue().Because("default partition mode keeps Apps/Background/Windows sections");
        foreach (string groupKey in treeRows.Where(r => r.IsGroup).Select(r => r.GroupKey).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            model.ToggleGroupCollapsed(groupKey);
        }

        host.RunFrames(20);
        treeRows = model.BuildViewRows();
        ProcessViewRow zcode = treeRows.First(r => r.IsGroup && r.GroupKey == zcodeKey);
        await Assert.That(zcode.ChildCount).IsEqualTo(2);
        await Assert.That(treeRows.Any(r => r.IsProcess && r.Row.Pid == 101 && r.GroupReason == ProcessGroupReason.ChildProcess)).IsTrue();
        await Assert.That(treeRows.Any(r => r.IsProcess && r.Row.Pid == 102 && r.GroupKey == conhostKey)).IsTrue().Because("system hosts stay outside app groups");
        await Assert.That(treeRows.Any(r => r.IsProcess && r.Row.Pid == 301 && r.GroupKey == childappKey)).IsTrue().Because("a windowed child app is not swallowed by explorer or ZCode");
        await Assert.That(treeRows.Any(r => r.IsProcess && r.Row.Pid == 302 && r.GroupKey == startupappKey)).IsTrue();

        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        Element nodeItem = items.First(e => (e.GetAttribute("aria-label") ?? string.Empty).Contains("node.exe", StringComparison.Ordinal));
        await Assert.That(nodeItem.GetAttribute("aria-label") ?? string.Empty).Contains("归属原因 子进程树").WithComparison(StringComparison.Ordinal);

        model.OpenSettings("process");
        host.RunFrames(20);
        string settingsText = host.Root.RootElement.TextContent;
        await Assert.That(settingsText).Contains("分组方式").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("统一分组（推荐）").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("列表分区").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("统一列表").WithComparison(StringComparison.Ordinal);
        await Assert.That(settingsText).Contains("统一分组优先采用 Work Unit 归属与应用包/AUMID").WithComparison(StringComparison.Ordinal);

        Element unifiedChoice = host.FindAll(e => HasClass(e, "wt-choice") && e.GetAttribute("aria-label") == "列表分区：统一列表").First();
        Rect choiceRect = unifiedChoice.GetBoundingClientRect();
        double cx = choiceRect.Left + choiceRect.Width / 2;
        double cy = choiceRect.Top + choiceRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, cx, cy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, cx, cy, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);

        ProcessViewRow[] unifiedRows = model.BuildViewRows();
        await Assert.That(unifiedRows.Any(r => r.IsSection)).IsFalse().Because("unified mode removes section headers");
        await Assert.That(unifiedRows.Any(r => r.IsGroup && r.GroupKey == zcodeKey && r.ChildCount == 2)).IsTrue();
        await Assert.That(unifiedRows.Count(r => r.IsProcess)).IsEqualTo(10);

        Element legacyChoice = host.FindAll(e => HasClass(e, "wt-choice") && e.GetAttribute("aria-label") == "分组方式：可执行文件名").First();
        Rect legacyRect = legacyChoice.GetBoundingClientRect();
        double lx = legacyRect.Left + legacyRect.Width / 2;
        double ly = legacyRect.Top + legacyRect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, lx, ly, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, lx, ly, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);
        await Assert.That(model.Settings.ProcessTable.GroupingMode).IsEqualTo(ProcessGroupingMode.ExecutableName);

        ProcessViewRow[] legacyRows = model.BuildViewRows();
        await Assert.That(legacyRows.Any(r => r.IsGroup)).IsFalse().Because("legacy grouping by executable name does not aggregate process trees");
        await Assert.That(legacyRows.Any(r => r.IsSection)).IsFalse().Because("unified partition setting stays active");
        await Assert.That(legacyRows.Count(r => r.IsProcess)).IsEqualTo(10);
    }

    [Test]
    public async Task Stale_snapshot_marks_status_bar_only_and_clears_on_recovery()
    {
        var source = new StaleProcessSource();
        var time = new HeadlessTimeProvider();
        AppRuntime runtime = CreateRuntime(snapshotSource: source, timeProvider: time);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        await Assert.That(model.Ui.Peek().DataStale).IsFalse();

        // Sampling stops publishing; after max(2 x interval, 2.5 s) only the status bar marks the snapshot stale.
        time.Advance(TimeSpan.FromSeconds(6));
        model.TickFreshness();
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().DataStale).IsTrue();
        Element live = await Assert.That(host.FindAll(e => HasClass(e, "wt-live-ind") && HasClass(e, "stale"))).HasSingleItem();
        await Assert.That(live.TextContent).Contains("数据过期").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.Root.RootElement.TextContent).Contains("最后更新").WithComparison(StringComparison.Ordinal);
        await Assert.That(host.FindAll(e => HasClass(e, "wt-stale-banner"))).IsEmpty().Because("process page stale banner was removed by request");
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("数据已过期 · 显示上次成功采样").WithComparison(StringComparison.Ordinal);

        await runtime.Sampler.SampleOnceAsync();
        page.RefreshNow();
        host.RunFrames(20);
        await Assert.That(model.Ui.Peek().DataStale).IsFalse();
        Element liveNow = await Assert.That(host.FindAll(e => HasClass(e, "wt-live-ind"))).HasSingleItem();
        await Assert.That(liveNow.TextContent).Contains("实时").WithComparison(StringComparison.Ordinal);
    }

    private sealed class HeadlessTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        private long _timestamp = 1_000_000;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => _now;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan delta)
        {
            _now += delta;
            _timestamp += delta.Ticks;
        }
    }

    [Test]
    public async Task Appearance_settings_apply_accent_motion_and_classic_menu_layer()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Appearance.Accent = AccentColor.Indigo;
        settings.Appearance.ReduceMotion = true;
        settings.Appearance.ShowClassicMenuBar = true;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames();
        AppModel model = page.Model!;

        Element app = await Assert.That(host.FindAll(e => HasClass(e, "wt-app"))).HasSingleItem();
        await Assert.That(app.GetAttribute("data-wt-accent")).IsEqualTo("violet");
        await Assert.That(app.GetAttribute("data-wt-reduce-motion")).IsEqualTo("true");

        model.OpenClassicMenu("file");
        host.RunFrames(6);
        app = await Assert.That(host.FindAll(e => HasClass(e, "wt-app"))).HasSingleItem();
        await Assert.That(app.GetAttribute("data-wt-classic-open")).IsEqualTo("true");
        Element menu = await Assert.That(host.FindAll(e => HasClass(e, "wt-classic-menu"))).HasSingleItem();
        await Assert.That(menu.GetBoundingClientRect().Height).IsGreaterThan(80f);
        await Assert.That(host.Root.RootElement.TextContent).Contains("运行新任务").WithComparison(StringComparison.Ordinal);
        model.OpenClassicMenu("view");
        host.RunFrames(6);
        List<Element> menuChecks = host.FindAll(e => HasClassToken(e, "wt-menu-check") && HasClassToken(e, "wt-ico"));
        await Assert.That(menuChecks.Count).IsGreaterThanOrEqualTo(3).Because("checked classic menu items use the vector check icon");
        await Assert.That(menuChecks.All(e => string.IsNullOrEmpty(e.TextContent))).IsTrue();
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain("✓").WithComparison(StringComparison.Ordinal);

        model.UpdateSettings(s =>
        {
            s.Appearance.Accent = AccentColor.Rose;
            s.Appearance.ReduceMotion = false;
        });
        host.RunFrames(6);
        app = await Assert.That(host.FindAll(e => HasClass(e, "wt-app"))).HasSingleItem();
        await Assert.That(app.GetAttribute("data-wt-accent")).IsEqualTo("rose");
        await Assert.That(app.GetAttribute("data-wt-reduce-motion")).IsNull();
        await Assert.That(ShellStyles.Css).Contains("data-wt-reduce-motion=\"true\"").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-classic-menu { position: absolute; top: 30px; left: 8px; width: 240px; max-height: calc(100vh - 48px); }").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-settings-nav { width: 224px; flex: none; padding: 14px 10px; display: flex; flex-direction: column; gap: 2px; border-right: 1px solid var(--wt-line); background: var(--wt-card); overflow-y: auto; overflow-x: hidden; }").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-settings-scroll { flex: 1; min-width: 0; min-height: 0; overflow-y: auto; overflow-x: hidden; padding: 26px 28px 44px; scroll-behavior: smooth; }").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-pt-head-clip { position: relative; z-index: 5; flex: none; height: 55px; overflow: visible; display: flex; background: var(--wt-table-head); border-bottom: 1px solid var(--wt-border-subtle); }").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains(".wt-app[data-wt-reduce-motion=\"true\"] {").WithComparison(StringComparison.Ordinal);
        await Assert.That(ShellStyles.Css).Contains("--wt-motion-layout: 0ms;").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task HistoryPage_default_bottom_fits_twenty_top_processes_and_matches_warning_height()
    {
        FakeHistoryService history = PopulatedHistory();
        long ts = 1_700_000_000_000;
        for (int i = 1; i < 20; i++)
        {
            history.Processes.Add(new HistoryProcessAggregate(
                new ProcessKey((uint)(1000 + i), 2000 + i),
                "proc" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".exe",
                20 - i,
                40 - i,
                4096,
                8192,
                0,
                5_000_000,
                1,
                10,
                ts,
                ts + 60_000,
                10,
                20));
        }

        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        AppModel model = page.Model!;
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);

        Element topCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-top-card"))).HasSingleItem();
        Element warningCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-diag-stack"))).HasSingleItem();
        Rect topRect = topCard.GetBoundingClientRect();
        Rect warningRect = warningCard.GetBoundingClientRect();
        await Assert.That((double)topRect.Height).IsGreaterThanOrEqualTo(800d).Because("default bottom height is raised for 20 rows");
        await Assert.That((double)warningRect.Height).IsCloseTo(topRect.Height, 1.5).Because("right warning module matches top processes height");
        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-hist-row") && !HasClassToken(e, "head"));
        await Assert.That(rows.Count).IsEqualTo(20);
        Element table = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-table"))).HasSingleItem();
        Rect tableRect = table.GetBoundingClientRect();
        Rect lastRow = rows[^1].GetBoundingClientRect();
        await Assert.That(lastRow.Bottom).IsLessThanOrEqualTo(tableRect.Bottom + 1.5f).Because("all 20 top-process rows are visible by default");
    }

    [Test]
    public async Task HistoryPage_warning_row_hover_shows_floating_text_tip_without_actions()
    {
        var diagnosis = new FakeDiagnosisService();
        AppRuntime runtime = CreateRuntime(history: PopulatedHistory(), diagnosis: diagnosis);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        await model.LoadDiagnosisAsync(force: true);
        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);

        List<Element> rows = host.FindAll(e => HasClassToken(e, "wt-warn-history-row"));
        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0].GetAttribute("title")).IsNull().Because("history rows use the floating tip instead of the native title tooltip");
        Rect rowRect = rows[0].GetBoundingClientRect();
        SendPointer(host, RawPointerEventType.Move, rowRect.Left + rowRect.Width / 2, rowRect.Top + rowRect.Height / 2, PointerButtons.None, PointerButtons.None);
        host.RunFrames(12);
        List<Element> tips = host.FindAll(e => HasClassToken(e, "wt-warn-history-tip"));
        Element visibleTip = await Assert.That(tips.Where(e => e.GetStyleOverride("display") == "block")).HasSingleItem();
        string tipText = visibleTip.TextContent;
        await Assert.That(tipText).Contains("疑似资源泄漏").WithComparison(StringComparison.Ordinal);
        await Assert.That(tipText).Contains("demo.exe 在样本窗口内持续增长").WithComparison(StringComparison.Ordinal);
        await Assert.That(tipText).DoesNotContain("查看").WithComparison(StringComparison.Ordinal);
        await Assert.That(tipText).DoesNotContain("跳转").WithComparison(StringComparison.Ordinal);
        await Assert.That(visibleTip.GetStyleOverride("top")).IsNotNull();
        Element warningCard = await Assert.That(host.FindAll(e => HasClassToken(e, "wt-hist-diag-stack"))).HasSingleItem();
        Rect tipRect = visibleTip.GetBoundingClientRect();
        Rect warningRect = warningCard.GetBoundingClientRect();
        await Assert.That(tipRect.Right).IsLessThanOrEqualTo(warningRect.Left).Because("warning bubble floats to the left of the warning list instead of covering rows");
        await Assert.That(ShellStyles.Css).Contains(".wt-app .wt-warn-history-tip .wt-warn-history-tip-summary { display: block; width: 100%; font-size: 11.5px; color: var(--wt-fg2); line-height: 1.55; white-space: normal; overflow-wrap: anywhere; word-break: break-word; }").WithComparison(StringComparison.Ordinal);
        SendPointer(host, RawPointerEventType.Move, warningRect.Left - 120, warningRect.Top + 10, PointerButtons.None, PointerButtons.None);
        host.RunFrames(6);
        await Assert.That(tips.Where(e => e.GetStyleOverride("display") == "block").Count).IsEqualTo(0).Because("moving the pointer away hides the hover bubble");
    }

    [Test]
    public async Task ProcessTable_column_resize_follows_drag_direction_without_collapsing_name()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        Element nameHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First();
        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element statusHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("状态", StringComparison.Ordinal));
        double nameBefore = nameHeader.GetBoundingClientRect().Width;
        double cpuBefore = cpuHeader.GetBoundingClientRect().Width;
        double statusBefore = statusHeader.GetBoundingClientRect().Width;
        await Assert.That(nameBefore).IsGreaterThan(260d).Because("viewport has spare name width before resizing");

        Element cpuResizer = cpuHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect cpuHandle = cpuResizer.GetBoundingClientRect();
        double y = cpuHandle.Top + cpuHandle.Height / 2;
        double x = cpuHandle.Left + cpuHandle.Width / 2;
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, x + 40, y, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(8);
        Rect cpuDuringRect = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        Rect nameDuringRect = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First().GetBoundingClientRect();
        await Assert.That((double)cpuDuringRect.Width).IsCloseTo(cpuBefore + 40d, 5d).Because("dragging the right boundary right widens the column");
        await Assert.That((double)cpuDuringRect.Left).IsCloseTo(cpuHeader.GetBoundingClientRect().Left, 2d).Because("the column left edge stays fixed while the right boundary follows the pointer");
        await Assert.That((double)nameDuringRect.Width).IsCloseTo(nameBefore, 2d).Because("columns to the left of the dragged boundary keep their widths");
        SendPointer(host, RawPointerEventType.Up, x + 40, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(12);
        Rect cpuAfterRightRect = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        double cpuAfterRight = cpuAfterRightRect.Width;
        await Assert.That(cpuAfterRight).IsCloseTo(cpuBefore + 40d, 5d);
        await Assert.That(model.Ui.Peek().ColumnWidths[ProcessColumnKey.Cpu]).IsCloseTo(cpuAfterRight, 5d);

        cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        cpuResizer = cpuHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect leftHandle = cpuResizer.GetBoundingClientRect();
        double lx = leftHandle.Left + leftHandle.Width / 2;
        double ly = leftHandle.Top + leftHandle.Height / 2;
        SendPointer(host, RawPointerEventType.Down, lx, ly, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, lx - 30, ly, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(8);
        SendPointer(host, RawPointerEventType.Up, lx - 30, ly, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(12);
        Rect cpuAfterLeftRect = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal)).GetBoundingClientRect();
        double cpuAfterLeft = cpuAfterLeftRect.Width;
        double nameAfterLeft = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First().GetBoundingClientRect().Width;
        await Assert.That(cpuAfterLeft).IsCloseTo(cpuAfterRight - 30d, 6d).Because("dragging the boundary left narrows the column");
        await Assert.That((double)cpuAfterLeftRect.Left).IsCloseTo((double)cpuAfterRightRect.Left, 2d).Because("the left edge remains anchored while dragging left");
        await Assert.That(nameAfterLeft).IsCloseTo(nameBefore, 2d).Because("the name column stays unchanged");

        statusHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("状态", StringComparison.Ordinal));
        Element statusResizer = statusHeader.Children.First(e => HasClass(e, "wt-col-resizer"));
        Rect statusHandle = statusResizer.GetBoundingClientRect();
        double sx = statusHandle.Left + statusHandle.Width / 2;
        double sy = statusHandle.Top + statusHandle.Height / 2;
        SendPointer(host, RawPointerEventType.Down, sx, sy, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, sx - 16, sy, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(6);
        SendPointer(host, RawPointerEventType.Up, sx - 16, sy, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(12);
        double statusAfter = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("状态", StringComparison.Ordinal)).GetBoundingClientRect().Width;
        await Assert.That(statusAfter).IsCloseTo(statusBefore - 16d, 6d).Because("every data column boundary resizes in the pointer direction");
    }

    [Test]
    public async Task ProcessTable_header_drag_tracks_pointer_outside_header_and_commits_on_release()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Element memoryHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("内存", StringComparison.Ordinal));
        Rect cpuRect = cpuHeader.GetBoundingClientRect();
        Rect memoryRect = memoryHeader.GetBoundingClientRect();
        double startX = cpuRect.Left + cpuRect.Width / 2;
        double startY = cpuRect.Top + cpuRect.Height / 2;
        double endX = memoryRect.Right + 12;
        double bodyY = memoryRect.Top + memoryRect.Height + 60;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 8, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, endX, bodyY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(12);
        SendPointer(host, RawPointerEventType.Up, endX, bodyY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);

        await Assert.That(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Cpu)).IsGreaterThan(model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Memory));
    }

    [Test]
    public async Task ProcessTable_all_columns_sort_resize_and_reorder_including_name()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;

        IReadOnlyList<ProcessColumnKey> visible = model.VisibleColumns();
        for (int i = 0; i < visible.Count; i++)
        {
            List<Element> headers = host.FindAll(e => HasClass(e, "wt-pt-head-cell"));
            await Assert.That(headers.Count).IsEqualTo(visible.Count);
            Rect rect = headers[i].GetBoundingClientRect();
            double x = rect.Left + 12;
            double y = rect.Top + rect.Height / 2;
            SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
            host.RunFrames(2);
            SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
            host.RunFrames(4);
            await Assert.That(model.Ui.Peek().Sort.Key).IsEqualTo(visible[i]).Because($"clicking header {visible[i]} sorts by that column");
        }

        Element nameHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First();
        Element cpuHeader = host.FindAll(e => HasClass(e, "wt-pt-head-cell")).First(e => e.TextContent.StartsWith("CPU", StringComparison.Ordinal));
        Rect nameRect = nameHeader.GetBoundingClientRect();
        Rect cpuRect = cpuHeader.GetBoundingClientRect();
        double startX = nameRect.Left + nameRect.Width / 2;
        double startY = nameRect.Top + nameRect.Height / 2;
        double endX = cpuRect.Right + 12;
        SendPointer(host, RawPointerEventType.Down, startX, startY, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, startX + 8, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(4);
        SendPointer(host, RawPointerEventType.Move, endX, startY, PointerButtons.None, PointerButtons.Left);
        host.RunFrames(12);
        SendPointer(host, RawPointerEventType.Up, endX, startY, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(20);

        int nameIndex = model.Ui.Peek().ColumnOrder.IndexOf(ProcessColumnKey.Name);
        await Assert.That(nameIndex).IsGreaterThan(0).Because("Name column can be reordered like every other column");
        Element movedNameCell = host.FindAll(e => HasClass(e, "wt-pt-head-cell") && HasClass(e, "name")).First();
        await Assert.That((double)movedNameCell.GetBoundingClientRect().Left).IsGreaterThan((double)nameRect.Left + 20d);
        await Assert.That(host.Root.RootElement.TextContent).Contains("WinTask").WithComparison(StringComparison.Ordinal);
    }

    [Test]
    public async Task English_mode_localizes_clipboard_exports_and_context_labels()
    {
        var services = new FakeServiceStore();
        services.Items.Add(new ServiceInfo("Spooler", "Print Spooler", "Print queue", ServiceState.Running, ServiceStartType.Automatic, false, 120, "LocalSystem", @"C:\Windows\System32\spoolsv.exe", "Print", ["RpcSs"], ["Fax"], true, true));
        services.Items.Add(new ServiceInfo("TestSvc", "Test Service", "Test description", ServiceState.Paused, ServiceStartType.Disabled, false, null, "LocalSystem", @"C:\test.exe", "Test", [], [], true, false));
        var startup = new FakeStartupStore();
        startup.Items.Add(new StartupItem("browser", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\browser.exe\"", @"C:\browser.exe", false, false, "HKCU\\Run"));
        var connections = new FakeConnectionStore();
        connections.Items.Add(new ConnectionInfo("tcp", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 100, "notepad.exe", @"C:\Windows\notepad.exe", new ProcessKey(100, 1000)));
        var occupancy = new FakeOccupancyProbe
        {
            Result = new FileOccupancyResult(
                @"C:\temp\a.txt",
                [
                    new FileOccupant(100, new ProcessKey(100, 1000), "notepad.exe", @"C:\Windows\notepad.exe", null, FileOccupancySource.RestartManager),
                    new FileOccupant(101, new ProcessKey(101, 1000), "code.exe", @"C:\code.exe", null, FileOccupancySource.HandleScan),
                ],
                true,
                true,
                ["C:\\temp\\locked.txt"],
                "Restart Manager 查询失败，已改用句柄扫描；句柄扫描不可用"),
        };
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(services: services, startup: startup, connections: connections, occupancy: occupancy, history: history);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var settings = ChineseSettings();
        settings.Language.Preference = LanguagePreference.English;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        string? copied = null;
        model.CopyTextAsync = text =>
        {
            copied = text;
            return Task.CompletedTask;
        };

        await Assert.That(Loc.T("启动", "nav")).IsEqualTo("Startup");
        await Assert.That(Loc.T("启动")).IsEqualTo("Start");
        await Assert.That(Loc.T("应用", "action")).IsEqualTo("Apply");
        await Assert.That(Loc.T("进程", "col")).IsEqualTo("Process");
        await Assert.That(Loc.T("禁用", "starttype")).IsEqualTo("Disabled");
        await Assert.That(Loc.TranslateFor(LanguagePreference.English, "桌面监控")).IsEqualTo("Desktop monitor");
        await Assert.That(Loc.TranslateFor(LanguagePreference.English, "高 · 登录后 0–120 秒：平均 CPU 24.0%，峰值 55.0%，内存峰值 620.0 MB，18 个样本"))
            .IsEqualTo("High · 0–120 s after sign-in: avg CPU 24.0%, peak 55.0%, peak memory 620.0 MB, 18 samples");
        await Assert.That(Loc.TranslateFor(LanguagePreference.English, "Headphones，音频，11:22:33:44:55:66，已连接，电量 —"))
            .IsEqualTo("Headphones, Audio, 11:22:33:44:55:66, Connected, Battery —");
        await Assert.That(Loc.TranslateFor(LanguagePreference.English, "发现新版本 " + Loc.Data("启动")))
            .IsEqualTo("New version 启动 available").Because("Loc.Data marks template holes as data and must stay verbatim");
        await Assert.That(Loc.TranslateFor(LanguagePreference.SimplifiedChinese, "发现新版本 " + Loc.Data("启动")))
            .IsEqualTo("发现新版本 启动");

        ProcessViewRow[] viewRows = ProcessViewLogic.BuildView(model.Snapshot.Peek().Rows, string.Empty, ProcessSort.Default, ProcessViewMode.List);
        model.SelectAllVisible(viewRows);
        await model.CopySelectedAsync(viewRows);
        AssertEnglishText(copied, "Name\tStatus\tCPU\tMemory\tDisk\tNetwork\tGPU\tPower");
        await Assert.That(copied).Contains("Running");

        ProcessRowView first = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(first);
        host.RunFrames(10);
        await ClickButtonAsync(host, "Copy details");
        AssertEnglishText(copied, "Memory:");
        await Assert.That(copied).Contains("Working set");
        await Assert.That(copied).Contains("Power:");
        await Assert.That(copied).Contains("Publisher / signature:");
        model.CloseDetail();

        model.SetPage(AppPage.Services);
        await model.LoadServicesAsync();
        host.RunFrames(10);
        ContextMenuModel serviceMenu = ServicesPage.BuildRowMenu(model, services.Items[0], 0, 0);
        serviceMenu.Items.First(item => item.Label == "复制服务信息").Invoke!.Invoke();
        await Task.Delay(30);
        AssertEnglishText(copied, "Running");
        await Assert.That(copied).Contains("Automatic");
        model.SelectOnlyService("TestSvc");
        model.OpenServiceDetail(services.Items[1]);
        host.RunFrames(10);
        await ClickButtonAsync(host, "Copy details");
        AssertEnglishText(copied, "Service name: TestSvc");
        await Assert.That(copied).Contains("Startup type: Disabled");

        model.SetPage(AppPage.Connections);
        await model.LoadConnectionsAsync();
        host.RunFrames(10);
        ContextMenuModel connectionMenu = ConnectionsPage.BuildRowMenu(model, connections.Items[0], 0, 0);
        connectionMenu.Items.First(item => item.Label == "复制连接信息").Invoke!.Invoke();
        await Task.Delay(30);
        AssertEnglishText(copied, "Established");
        model.OpenConnectionDetail(connections.Items[0]);
        host.RunFrames(10);
        await ClickButtonAsync(host, "Copy details");
        AssertEnglishText(copied, "Process: notepad.exe");
        await Assert.That(copied).Contains("Protocol: TCP");
        await Assert.That(copied).Contains("Status: Established");

        model.OpenFileOccupancy(@"C:\temp\a.txt");
        await model.QueryFileOccupancyAsync(@"C:\temp\a.txt");
        host.RunFrames(10);
        string occupancyUi = host.Root.RootElement.TextContent;
        AssertNoCjk(occupancyUi);
        await Assert.That(occupancyUi).Contains("Found 2 occupying processes");
        await Assert.That(occupancyUi).Contains("Handle scan");
        await ClickButtonAsync(host, "Copy results");
        AssertEnglishText(copied, "Path: C:\\temp\\a.txt");
        await Assert.That(copied).Contains("Occupying processes: 2 (partial results)");
        await Assert.That(copied).Contains("Handle scan");
    }

    private static void AssertEnglishText(string? text, string expected)
    {
        AssertNoCjk(text);
        if (string.IsNullOrEmpty(text) || !text.Contains(expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Expected English text containing '{expected}' but got: {text}");
        }
    }

    private static void AssertNoCjk(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= '㐀' and <= '鿿' or >= '豈' and <= '﫿')
            {
                throw new InvalidOperationException($"English UI and clipboard text must not contain CJK characters: {text}");
            }
        }
    }

    private static async Task ClickButtonAsync(UiHost host, string label)
    {
        List<Element> buttons = host.FindAll(e => HasClassToken(e, "wt-btn") && string.Equals(e.TextContent.Trim(), label, StringComparison.Ordinal));
        if (buttons.Count != 1)
        {
            throw new InvalidOperationException($"Expected one button '{label}' but found {buttons.Count}");
        }

        Element button = buttons[0];
        Rect rect = button.GetBoundingClientRect();
        double x = rect.Left + rect.Width / 2;
        double y = rect.Top + rect.Height / 2;
        SendPointer(host, RawPointerEventType.Down, x, y, PointerButtons.Left, PointerButtons.Left);
        host.RunFrames(2);
        SendPointer(host, RawPointerEventType.Up, x, y, PointerButtons.Left, PointerButtons.None);
        host.RunFrames(6);
        await Task.Delay(30);
    }

    private sealed class FakeWaitChainProbe : IWaitChainProbe
    {
        public ValueTask<Result<WaitChainResult>> QueryAsync(ProcessKey key, uint threadId = 0, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<WaitChainResult>.Success(new WaitChainResult(
                key,
                threadId == 0 ? 77u : threadId,
                [
                    new WaitChainNode(0, WaitChainNodeKind.Thread, key.Pid, 77, "notepad.exe · 线程 77", null, false, true, "阻塞"),
                    new WaitChainNode(1, WaitChainNodeKind.Mutex, 0, 0, "互斥体", "\\BaseNamedObjects\\demo", true, true, "阻塞"),
                ],
                IsComplete: true,
                TimedOut: false)));
    }

    private sealed class FakeSignatureService : ISignatureService
    {
        public ValueTask<Result<SignatureInfo>> GetAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<SignatureInfo>.Success(new SignatureInfo(
                key,
                @"C:\Windows\notepad.exe",
                IsSigned: true,
                IsValid: true,
                Signer: "Microsoft Windows",
                HashSha256: "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                HashComputed: true)));
    }

    private sealed class FakeProcessDiagnosticsService : IProcessDiagnosticsService
    {
        public int DumpCalls { get; private set; }

        public int QueryVirtualizationCalls { get; private set; }

        public int SetVirtualizationCalls { get; private set; }

        public bool LastVirtualizationEnabled { get; private set; }

        public ValueTask<Result<ProcessDumpResult>> CreateDumpAsync(ProcessDumpRequest request, CancellationToken cancellationToken = default)
        {
            DumpCalls++;
            return ValueTask.FromResult(Result<ProcessDumpResult>.Success(new ProcessDumpResult(true, request.OutputPath, 4096, null, null)));
        }

        public ValueTask<Result<UacVirtualizationInfo>> QueryVirtualizationAsync(ProcessKey key, CancellationToken cancellationToken = default)
        {
            QueryVirtualizationCalls++;
            return ValueTask.FromResult(Result<UacVirtualizationInfo>.Success(new UacVirtualizationInfo(key, Supported: true, Enabled: false)));
        }

        public ValueTask<CommandOutcome> SetVirtualizationAsync(ProcessKey key, bool enabled, CancellationToken cancellationToken = default)
        {
            SetVirtualizationCalls++;
            LastVirtualizationEnabled = enabled;
            return ValueTask.FromResult(CommandOutcome.Ok("已更新"));
        }
    }

    private sealed class FakeRuleService : IRuleService
    {
        private readonly List<ProcessRule> _rules = [];

        public IReadOnlyList<ProcessRule> Rules => _rules;

        public ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ProcessRule>>.Success(_rules));

        public ValueTask<Result<ProcessRule>> UpsertAsync(ProcessRule rule, CancellationToken cancellationToken = default)
        {
            ProcessRule normalized = string.IsNullOrWhiteSpace(rule.Id) ? rule with { Id = Guid.NewGuid().ToString("N") } : rule;
            _rules.RemoveAll(r => r.Id == normalized.Id);
            _rules.Add(normalized);
            return ValueTask.FromResult(Result<ProcessRule>.Success(normalized));
        }

        public ValueTask<bool> DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_rules.RemoveAll(r => r.Id == id) > 0);

        public ValueTask<Result<bool>> SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default)
        {
            int index = _rules.FindIndex(r => r.Id == id);
            if (index >= 0)
            {
                _rules[index] = _rules[index] with { Enabled = enabled };
            }

            return ValueTask.FromResult(Result<bool>.Success(index >= 0));
        }

        public ValueTask<Result<bool>> SaveAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<bool>.Success(true));

        public ValueTask<Result<string>> ExportAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<string>.Success("[]"));

        public ValueTask<Result<IReadOnlyList<ProcessRule>>> ImportAsync(string json, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ProcessRule>>.Success(Array.Empty<ProcessRule>()));

        public ValueTask<RuleRunSummary> ApplyToCurrentAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(RuleRunSummary.Empty(1_700_000_000_000));

        public ValueTask<RuleRunSummary> ApplyAtStartupAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(RuleRunSummary.Empty(1_700_000_000_000));

        public ValueTask<Result<int>> RollbackLastAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<int>.Success(0));
    }

    [Test]
    public async Task Grouping_model_is_reused_across_search_sort_fold_partition_and_language()
    {
        AppRuntime runtime = CreateRuntime(snapshotSource: new TreeProcessSource());
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(10);
        AppModel model = page.Model!;
        model.AutoSave = false;
        string zcodeKey = Grouping.PathKeyFor(@"C:\Apps\ZCode.exe", 1);

        _ = model.BuildViewRows();
        int builds = model.GroupingModelBuildCount;
        await Assert.That(builds).IsGreaterThan(0);

        model.ToggleGroupCollapsed(zcodeKey);
        _ = model.BuildViewRows();
        model.SetSearch("node");
        _ = model.BuildViewRows();
        model.SetSearch(string.Empty);
        model.SetSort(new ProcessSort(ProcessColumnKey.Memory, Descending: true));
        _ = model.BuildViewRows();
        model.UpdateSettings(s => s.ProcessTable.PartitionMode = ProcessPartitionMode.Unified);
        _ = model.BuildViewRows();
        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.English);
        _ = model.BuildViewRows();
        await Assert.That(model.GroupingModelBuildCount).IsEqualTo(builds).Because("search/sort/fold/partition/language projections reuse the per-snapshot grouping model");
        model.UpdateSettings(s => s.Language.Preference = LanguagePreference.SimplifiedChinese);

        int reusesBeforeSnapshot = model.GroupingModelReuseCount;
        await runtime.Sampler.SampleOnceAsync();
        model.RefreshFromSnapshot(force: true);
        ProcessViewRow[] refreshed = model.BuildViewRows();
        await Assert.That(model.GroupingModelBuildCount).IsEqualTo(builds).Because("a metrics-only snapshot reuses the grouping structure");
        await Assert.That(model.GroupingModelReuseCount).IsGreaterThan(reusesBeforeSnapshot).Because("the live row views rebind to the new snapshot");
        ProcessViewRow[] expected = ProcessViewLogic.BuildView(
            model.Snapshot.Peek().Rows,
            string.Empty,
            new ProcessSort(ProcessColumnKey.Memory, Descending: true),
            ProcessViewMode.Apps,
            model.Ui.Peek().CollapsedGroups,
            null,
            ProcessGroupingMode.AppIdentityTree,
            ProcessPartitionMode.Unified,
            model.Ui.Peek().ExpandedGroups,
            model.Ui.Peek().ExpandedProcesses,
            ProcessViewLogic.BuildGroupingModel(model.Snapshot.Peek().Rows));
        static string ViewSignature(ProcessViewRow[] rows) =>
            string.Join('|', rows.Select(row => $"{row.Kind}:{(row.IsGroup ? row.GroupKey : row.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture))}:{row.Row.CpuPercent}:{row.Row.MemoryBytes}:{row.ChildCount}:{row.Row.DisplayName}"));
        await Assert.That(ViewSignature(refreshed)).IsEqualTo(ViewSignature(expected)).Because("reused grouping structure projects the fresh snapshot metrics and labels identically");
    }

    [Test]
    public async Task Work_unit_ui_groups_hosts_into_owner_app_with_explainable_reason()
    {
        var ownership = new FixedWorkUnitSource(new Dictionary<uint, uint>
        {
            [901] = 900,
            [902] = 900,
        });
        AppRuntime runtime = CreateRuntime(snapshotSource: new WorkUnitUiProcessSource(), workUnitSource: ownership);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        string ownerKey = Grouping.PathKeyFor(@"C:\Apps\OwnerApp.exe", 1);
        ProcessViewRow[] view = model.BuildViewRows();
        ProcessViewRow group = view.First(r => r.IsGroup && r.GroupKey == ownerKey);
        await Assert.That(group.ChildCount).IsEqualTo(3);
        await Assert.That(group.Row.DisplayName).IsEqualTo("OwnerApp");

        model.ToggleGroupCollapsed(ownerKey);
        host.RunFrames(20);
        view = model.BuildViewRows();
        await Assert.That(view.Any(r => r.IsProcess && r.Row.Pid == 901 && r.GroupReason == ProcessGroupReason.WorkUnitOwner)).IsTrue();
        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(labels).Contains("OwnerApp (OwnerApp.exe) 分组，3 个进程").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).Contains("归属原因 Work Unit 应用归属").WithComparison(StringComparison.Ordinal);
        await Assert.That(labels).DoesNotContain(ownerKey);
        await Assert.That(host.Root.RootElement.TextContent).DoesNotContain(ownerKey);

        ProcessRowView ownerRow = model.Snapshot.Peek().Rows.First(r => r.Pid == 900);
        model.OpenDetail(ownerRow);
        host.RunFrames(20);
        string detail = host.Root.RootElement.TextContent;
        await Assert.That(detail).Contains("分组").WithComparison(StringComparison.Ordinal);
        await Assert.That(detail).Contains("OwnerApp").WithComparison(StringComparison.Ordinal);
        await Assert.That(detail).DoesNotContain(ownerKey);
        await Assert.That(detail).DoesNotContain("exe:");
    }

    [Test]
    public async Task Package_group_labels_and_detail_never_expose_internal_keys()
    {
        var metadataResolver = new GatedPackageMetadataResolver();
        AppRuntime runtime = CreateRuntime(snapshotSource: new PackagedProcessSource(), metadataResolver: metadataResolver);
        await runtime.Sampler.SampleOnceAsync();
        await runtime.Sampler.SampleOnceAsync();
        metadataResolver.Release();
        for (int i = 0; i < 200 && runtime.Metadata.Count < 2; i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(runtime.Metadata.Count).IsEqualTo(2);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseAppsSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        const string PackageKey = "pkg:Contoso.Calc_8wekyb3d8bbwe";
        ProcessViewRow[] view = model.BuildViewRows();
        ProcessViewRow group = view.First(r => r.IsGroup && r.GroupKey == PackageKey);
        await Assert.That(group.Row.DisplayName).IsEqualTo("计算器");
        string text = host.Root.RootElement.TextContent;
        List<Element> items = host.FindAll(e => e.GetAttribute("part") == "item");
        string labels = string.Join('\n', items.Select(e => e.GetAttribute("aria-label") ?? string.Empty));
        await Assert.That(text).DoesNotContain("pkg:");
        await Assert.That(labels).DoesNotContain("pkg:");
        await Assert.That(text).DoesNotContain("exe:");

        ProcessRowView rootRow = model.Snapshot.Peek().Rows.First(r => r.Pid == 100);
        model.OpenDetail(rootRow);
        host.RunFrames(20);
        string detail = host.Root.RootElement.TextContent;
        await Assert.That(detail).Contains("计算器").WithComparison(StringComparison.Ordinal);
        await Assert.That(detail).DoesNotContain("pkg:");
        await Assert.That(detail).DoesNotContain("exe:");
    }

    [Test]
    public async Task ShellPage_releases_performance_and_management_pages_on_leave_and_keeps_process_page_cached()
    {
        AppRuntime runtime = CreateRuntime();
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        await Assert.That(page.ProcessPageCached).IsTrue();
        await Assert.That(page.PerformancePageCached).IsFalse();
        await Assert.That(page.ServicesPageCached).IsFalse();
        await Assert.That(page.StartupPageCached).IsFalse();
        await Assert.That(page.ConnectionsPageCached).IsFalse();
        await Assert.That(page.HistoryPageCached).IsFalse();

        foreach (AppPage appPage in new[] { AppPage.Performance, AppPage.Services, AppPage.Startup, AppPage.Connections, AppPage.History })
        {
            model.SetPage(appPage);
            host.RunFrames(20);
            await Assert.That(page.PerformancePageCached).IsEqualTo(appPage == AppPage.Performance).Because($"only the current {appPage} page stays cached");
            await Assert.That(page.ServicesPageCached).IsEqualTo(appPage == AppPage.Services);
            await Assert.That(page.StartupPageCached).IsEqualTo(appPage == AppPage.Startup);
            await Assert.That(page.ConnectionsPageCached).IsEqualTo(appPage == AppPage.Connections);
            await Assert.That(page.HistoryPageCached).IsEqualTo(appPage == AppPage.History);
            await Assert.That(page.ProcessPageCached).IsTrue().Because("ProcessPage stays warm across page switches");
        }

        model.SetPage(AppPage.Performance);
        host.RunFrames(20);
        PerformancePage? performance = page.CachedPerformancePage;
        await Assert.That(performance).IsNotNull();
        await runtime.Sampler.SampleOnceAsync();
        host.RunFrames(10);
        await Assert.That(performance!.HasLiveCurrent).IsTrue();
        await Assert.That(performance.HasSubscribedModel).IsTrue();
        await Assert.That(performance.LiveUpdaterCount).IsGreaterThan(0);

        model.SetPage(AppPage.Processes);
        host.RunFrames(20);
        await Assert.That(page.PerformancePageCached).IsFalse();
        await Assert.That(page.CachedPerformancePage).IsNull();
        await Assert.That(performance.LiveResourceCount).IsEqualTo(0);
        await Assert.That(performance.LiveUpdaterCount).IsEqualTo(0);
        await Assert.That(performance.ResourceCacheEntryCount).IsEqualTo(0);
        await Assert.That(performance.ResourceItemRefCount).IsEqualTo(0);
        await Assert.That(performance.LiveResourcesByIdCount).IsEqualTo(0);
        await Assert.That(performance.HasLiveCurrent).IsFalse();
        await Assert.That(performance.HasSubscribedModel).IsFalse();
        await Assert.That(performance.HasLiveStructureKey).IsFalse();

        model.SetPage(AppPage.Performance);
        host.RunFrames(20);
        PerformancePage? rebuilt = page.CachedPerformancePage;
        await Assert.That(rebuilt).IsNotNull();
        await Assert.That(ReferenceEquals(rebuilt, performance)).IsFalse().Because("leaving Performance drops the component so re-entry builds a fresh instance");
        await runtime.Sampler.SampleOnceAsync();
        host.RunFrames(10);
        await Assert.That(rebuilt!.ResourceBuildCount).IsGreaterThan(0);
        await Assert.That(rebuilt.HasSubscribedModel).IsTrue();
        await Assert.That(host.Root.RootElement.TextContent).Contains("性能").WithComparison(StringComparison.Ordinal);
        model.SetPage(AppPage.Processes);
        host.RunFrames(10);
    }

    [Test]
    public async Task ShellPage_releases_history_page_component_and_payload_on_leave_and_rebuilds_on_return()
    {
        FakeHistoryService history = PopulatedHistory();
        AppRuntime runtime = CreateRuntime(history: history);
        await runtime.Sampler.SampleOnceAsync();
        var page = new ShellPage { Runtime = runtime, Settings = ChineseSettings(), AutoRefresh = false };
        var host = new UiHost(page, 1240, 800);
        page.RefreshNow();
        host.RunFrames(20);
        AppModel model = page.Model!;
        model.AutoSave = false;

        model.SetPage(AppPage.History);
        await model.LoadHistoryAsync();
        host.RunFrames(20);
        await Assert.That(page.HistoryPageCached).IsTrue();
        await Assert.That(model.HistoryFrames.Value.Count).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-kpi-card")).Count).IsEqualTo(5);

        model.SetPage(AppPage.Processes);
        host.RunFrames(20);
        await Assert.That(page.HistoryPageCached).IsFalse();
        await Assert.That(model.HistoryFrames.Value.Count).IsEqualTo(0).Because("HistoryPage is dropped together with its page-exclusive payload");

        model.SetPage(AppPage.History);
        host.RunFrames(4);
        await Assert.That(page.HistoryPageCached).IsTrue();
        await model.LoadHistoryAsync();
        host.RunFrames(20);
        await Assert.That(model.HistoryFrames.Value.Count).IsGreaterThan(0);
        await Assert.That(host.FindAll(e => HasClassToken(e, "wt-kpi-card")).Count).IsEqualTo(5);
        await Assert.That(host.Root.RootElement.TextContent).Contains("历史").WithComparison(StringComparison.Ordinal);
        model.SetPage(AppPage.Processes);
        host.RunFrames(10);
    }

    private sealed class FixedWorkUnitSource : IWorkUnitOwnershipSource
    {
        private readonly WorkUnitOwnershipBatch _batch;

        public FixedWorkUnitSource(IReadOnlyDictionary<uint, uint> owners) => _batch = new WorkUnitOwnershipBatch(owners);

        public ValueTask<Result<WorkUnitOwnershipBatch>> ReadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<WorkUnitOwnershipBatch>.Success(_batch));
    }

    private sealed class WorkUnitUiProcessSource : IProcessSnapshotSource
    {
        private int _calls;

        private static RawProcessSample Sample(uint pid, string name, string path, bool visible) =>
            new(
                new ProcessKey(pid, 80_000 + pid),
                0,
                name,
                path,
                0,
                4,
                10,
                8,
                1,
                1024,
                2048,
                4096,
                0,
                0,
                0,
                0,
                0,
                0,
                false,
                false,
                false,
                visible);

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _calls++;
            RawProcessSample[] processes =
            [
                Sample(900, "OwnerApp.exe", @"C:\Apps\OwnerApp.exe", true),
                Sample(901, "host.exe", @"C:\Apps\host.exe", false),
                Sample(902, "host.exe", @"C:\Apps\host.exe", false),
            ];
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(
                processes,
                CpuSystemMetrics.Unavailable,
                MemorySystemMetrics.Unavailable,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                _calls)));
        }
    }
}
