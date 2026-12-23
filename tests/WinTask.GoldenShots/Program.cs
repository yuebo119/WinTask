using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;
using WinTask.UI;
using AppTheme = WinTask.Domain.AppTheme;

namespace WinTask.GoldenShots;

/// <summary>
/// Renders deterministic golden screenshots of the WinTask shell with synthetic data.
/// Uses the real text engine and software renderer without opening a window.
/// </summary>
internal static class Program
{
    private static LanguagePreference s_defaultLanguage = LanguagePreference.SimplifiedChinese;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--check-english", StringComparison.Ordinal))
        {
            return CheckEnglish();
        }

        bool checkMode = args.Length > 0 && string.Equals(args[0], "--check", StringComparison.Ordinal);
        string outDir;
        string? baselineDir = null;
        int maxDiffPixels = 0;
        if (checkMode)
        {
            baselineDir = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)
                ? args[1]
                : Path.Combine("docs", "screenshots");
            for (int i = 1; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], "--max-diff-pixels", StringComparison.Ordinal)
                    && int.TryParse(args[i + 1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed)
                    && parsed >= 0)
                {
                    maxDiffPixels = parsed;
                }
            }

            outDir = Path.Combine(Path.GetTempPath(), "wintask-golden-check-" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            outDir = args.Length > 0 ? args[0] : Path.Combine("docs", "screenshots");
        }

        Directory.CreateDirectory(outDir);
        s_defaultLanguage = string.Equals(Environment.GetEnvironmentVariable("WINTASK_GOLDEN_LANG"), "en", StringComparison.OrdinalIgnoreCase)
            ? LanguagePreference.English
            : LanguagePreference.SimplifiedChinese;

        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.FromHours(8)));
        AppRuntime runtime = CreateRuntime(time);
        TextEngine textEngine = TextEngineFactory.Create();

        // Warm page: fills performance history with 45 deterministic samples.
        var perfSettings = new AppSettings();
        perfSettings.Language.Preference = s_defaultLanguage;
        perfSettings.Startup.DefaultPage = AppPage.Performance;
        var perfPage = new ShellPage { Runtime = runtime, Settings = perfSettings, AutoRefresh = false };
        var perfHost = new OffscreenHost(perfPage, textEngine, 1240, 800, 1f);
        for (int i = 0; i < 45; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            runtime.Sampler.SampleOnceAsync().GetAwaiter().GetResult();
            perfPage.RefreshNow();
            perfHost.RunStable();
        }

        AppModel perfModel = perfPage.Model!;
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-1240x800.png"));
        perfModel.SetCpuChartMode(CpuChartMode.Logical);
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-logical-1240x800.png"));
        perfModel.SetCpuChartMode(CpuChartMode.Numa);
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-numa-1240x800.png"));
        perfModel.SetCpuChartMode(CpuChartMode.Overall);
        perfModel.SelectResource(1);
        perfHost.Capture(Path.Combine(outDir, "performance-memory-1240x800.png"));
        perfHost.HoverClass("wt-chart-overlay", 0.72, 0.55);
        perfHost.Capture(Path.Combine(outDir, "performance-memory-hover-1240x800.png"));
        perfHost.MoveAway();
        perfHost.RunStable();
        perfModel.SelectResource(2);
        perfHost.Capture(Path.Combine(outDir, "performance-disk-1240x800.png"));
        perfModel.SelectResource(3);
        perfHost.Capture(Path.Combine(outDir, "performance-network-1240x800.png"));
        perfModel.SelectResource(4);
        perfHost.Capture(Path.Combine(outDir, "performance-gpu-1240x800.png"));
        perfModel.SelectResource(5);
        perfHost.Capture(Path.Combine(outDir, "performance-battery-1240x800.png"));
        perfModel.SelectResource(0);
        perfModel.OpenHardwareSheetAsync().GetAwaiter().GetResult();
        perfHost.Capture(Path.Combine(outDir, "hardware-sheet-1240x800.png"));
        perfModel.CloseHardwareSheet();

        // Minimum-size performance pages: chart/stats must stack without overlap or clipping.
        perfHost.SetViewport(960, 600);
        perfModel.SelectResource(0);
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-960x600.png"));
        perfModel.SelectResource(4);
        perfHost.Capture(Path.Combine(outDir, "performance-gpu-960x600.png"));
        perfModel.SelectResource(5);
        perfHost.Capture(Path.Combine(outDir, "performance-battery-960x600.png"));

        // Process page and overlay variants with the latest snapshot.
        Shot(outDir, textEngine, runtime, "processes-light-1240x800.png");
        Shot(outDir, textEngine, runtime, "processes-sorted-memory-1240x800.png", setup: model => model.SetSort(new ProcessSort(ProcessColumnKey.Memory, Descending: true)));
        Shot(outDir, textEngine, runtime, "processes-dark-1240x800.png", configure: s => s.Appearance.Theme = AppTheme.Dark);
        Shot(outDir, textEngine, runtime, "processes-high-contrast-1240x800.png", configure: s => s.Appearance.HighContrast = true);
        Shot(outDir, textEngine, runtime, "processes-200pct-1240x800.png", width: 1240, height: 800, scale: 2f);
        Shot(outDir, textEngine, runtime, "processes-960x600.png", width: 960, height: 600);
        Shot(outDir, textEngine, runtime, "processes-1024x768.png", width: 1024, height: 768);
        Shot(outDir, textEngine, runtime, "processes-1280x800.png", width: 1280, height: 800);
        Shot(outDir, textEngine, runtime, "processes-1600x900.png", width: 1600, height: 900);
        Shot(outDir, textEngine, runtime, "processes-list-longtext-1240x800.png", setup: model => model.SetViewMode(ProcessViewMode.List));
        Shot(outDir, textEngine, runtime, "processes-tree-1240x800.png", setup: model => model.SetViewMode(ProcessViewMode.Tree));
        // Warm detail page: fills the detail CPU sparkline history.
        var detailSettings = new AppSettings();
        detailSettings.Language.Preference = s_defaultLanguage;
        var detailPage = new ShellPage { Runtime = runtime, Settings = detailSettings, AutoRefresh = false };
        var detailHost = new OffscreenHost(detailPage, textEngine, 1240, 800, 1f);
        AppModel detailModel = detailPage.Model!;
        for (int i = 0; i < 40; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            runtime.Sampler.SampleOnceAsync().GetAwaiter().GetResult();
            detailPage.RefreshNow();
            detailHost.RunStable();
            if (i == 0)
            {
                ProcessRowView first = detailModel.Snapshot.Peek().Rows[0];
                detailModel.OpenDetail(first);
                detailModel.LoadMetadataAsync(first.Key).GetAwaiter().GetResult();
            }
        }

        detailHost.Capture(Path.Combine(outDir, "detail-sheet-1240x800.png"));
        Console.WriteLine("Captured detail-sheet-1240x800.png");

        Shot(outDir, textEngine, runtime, "settings-appearance-1240x800.png", setup: model => model.OpenSettings("appearance"));
        Shot(outDir, textEngine, runtime, "settings-components-1240x800.png", setup: model => model.OpenSettings("components"));
        Shot(outDir, textEngine, runtime, "about-1240x800.png", setup: model => model.OpenSettings("about"));
        Shot(outDir, textEngine, runtime, "about-update-1240x800.png", setup: model =>
        {
            model.OpenSettings("about");
            model.CheckForUpdatesAsync().GetAwaiter().GetResult();
            model.UpdateUi(s => s with { Toast = null });
        });
        Shot(outDir, textEngine, runtime, "about-third-party-1240x800.png", setup: model =>
        {
            model.OpenSettings("about");
            model.OpenLegalDocument(LegalDocumentKind.ThirdParty);
        });
        Shot(outDir, textEngine, runtime, "palette-1240x800.png", setup: model => model.OpenPalette());
        Shot(outDir, textEngine, runtime, "services-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.SelectOnlyService(model.Services.Peek()[0].Name);
        });
        Shot(outDir, textEngine, runtime, "service-context-menu-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.SelectOnlyService(model.Services.Peek()[0].Name);
            model.OpenContextMenu(ServicesPage.BuildRowMenu(model, model.Services.Peek()[0], 1150, 720));
        });
        Shot(outDir, textEngine, runtime, "service-detail-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.OpenServiceDetail(model.Services.Peek()[0]);
        });
        Shot(outDir, textEngine, runtime, "startup-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "startup-detail-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
            model.OpenStartupDetail(model.StartupItems.Peek()[0]);
        });
        Shot(outDir, textEngine, runtime, "connections-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "connections-grouped-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
            model.SetConnectionGrouped(true);
        });
        Shot(outDir, textEngine, runtime, "connection-detail-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
            model.OpenConnectionDetail(model.Connections.Peek()[0]);
        });
        Shot(outDir, textEngine, runtime, "file-occupancy-1240x800.png", setup: model =>
        {
            model.OpenFileOccupancy("C:\\temp\\demo.txt");
            model.QueryFileOccupancyAsync("C:\\temp\\demo.txt").GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "column-dialog-1240x800.png", setup: model => model.OpenColumnDialog());
        Shot(outDir, textEngine, runtime, "advanced-dialog-1240x800.png", setup: model =>
        {
            ProcessRowView first = model.Snapshot.Peek().Rows[0];
            model.OpenAdvancedDialogAsync(first.ToRow()).GetAwaiter().GetResult();
        });

        if (checkMode)
        {
            return CompareGolden(outDir, baselineDir!, maxDiffPixels);
        }

        Console.WriteLine($"Golden screenshots written to {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static int CheckEnglish()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.FromHours(8)));
        AppRuntime runtime = CreateRuntime(time);
        TextEngine textEngine = TextEngineFactory.Create();
        var settings = new AppSettings();
        settings.Language.Preference = LanguagePreference.English;
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new OffscreenHost(page, textEngine, 1240, 800, 1f);
        for (int i = 0; i < 3; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            runtime.Sampler.SampleOnceAsync().GetAwaiter().GetResult();
            page.RefreshNow();
            host.RunStable();
        }

        AppModel model = page.Model!;
        var misses = new SortedSet<string>(StringComparer.Ordinal);
        var dataTexts = new HashSet<string>(StringComparer.Ordinal) { "以太网", "磁盘 0 (C: D:)" };
        void Scan(string state)
        {
            host.RunStable();
            var stack = new Stack<Element>();
            stack.Push(host.RootElement);
            while (stack.Count > 0)
            {
                Element element = stack.Pop();
                string cls = element.GetAttribute("class") ?? string.Empty;
                if (cls.Contains("wt-app-glyph", StringComparison.Ordinal))
                {
                    continue;
                }

                if (element.Children.Count == 0
                    && !cls.Contains("wt-proc-name", StringComparison.Ordinal))
                {
                    string text = element.TextContent;
                    if (HasCjk(text) && !dataTexts.Contains(text) && !IsDataText(text, dataTexts))
                    {
                        misses.Add($"[{state}] text: {text}");
                    }
                }

                foreach (string attr in new[] { "aria-label", "title", "placeholder" })
                {
                    string? value = element.GetAttribute(attr);
                    if (!string.IsNullOrEmpty(value) && HasCjk(value)
                        && !cls.Contains("wt-proc-name", StringComparison.Ordinal)
                        && !IsDataText(value, dataTexts))
                    {
                        misses.Add($"[{state}] {attr}: {value}");
                    }
                }

                for (int i = element.Children.Count - 1; i >= 0; i--)
                {
                    stack.Push(element.Children[i]);
                }
            }
        }

        Scan("processes-apps");
        model.SetViewMode(ProcessViewMode.Tree);
        Scan("processes-tree");
        model.SetViewMode(ProcessViewMode.List);
        Scan("processes-list");
        model.OpenPalette();
        Scan("palette");
        model.SetPaletteQuery("settings");
        Scan("palette-search-settings");
        model.ClosePalette();
        model.SetPage(AppPage.Performance);
        Scan("performance-cpu");
        foreach (CpuChartMode mode in new[] { CpuChartMode.Logical, CpuChartMode.Numa, CpuChartMode.Overall })
        {
            model.SetCpuChartMode(mode);
            Scan("performance-cpu-" + mode);
        }

        int resources = PerformancePage.BuildResources(model, model.Snapshot.Peek()).Count;
        for (int i = 0; i < resources; i++)
        {
            model.SelectResource(i);
            Scan("performance-resource-" + i);
        }

        model.SelectResource(0);
        model.OpenHardwareSheetAsync().GetAwaiter().GetResult();
        Scan("hardware-sheet");
        model.CloseHardwareSheet();
        model.SetPage(AppPage.Processes);
        Scan("processes-return");
        ProcessRowView first = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(first);
        model.LoadMetadataAsync(first.Key).GetAwaiter().GetResult();
        Scan("detail-sheet");
        model.CloseDetail();

        model.SetPage(AppPage.Services);
        model.LoadServicesAsync().GetAwaiter().GetResult();
        model.SelectOnlyService(model.Services.Peek()[0].Name);
        Scan("services");
        model.OpenContextMenu(ServicesPage.BuildRowMenu(model, model.Services.Peek()[0], 1150, 720));
        Scan("services-context-menu");
        model.CloseMenus();
        model.OpenServiceDetail(model.Services.Peek()[0]);
        Scan("service-detail");
        model.CloseServiceDetail();
        model.SetPage(AppPage.Startup);
        model.LoadStartupAsync().GetAwaiter().GetResult();
        Scan("startup");
        model.OpenContextMenu(StartupPage.BuildRowMenu(model, model.StartupItems.Peek()[0], 600, 400));
        Scan("startup-context-menu");
        model.CloseMenus();
        model.OpenStartupDetail(model.StartupItems.Peek()[0]);
        Scan("startup-detail");
        model.CloseStartupDetail();
        model.SetPage(AppPage.Connections);
        model.LoadConnectionsAsync().GetAwaiter().GetResult();
        Scan("connections");
        model.OpenContextMenu(ConnectionsPage.BuildRowMenu(model, model.Connections.Peek()[0], 600, 400));
        Scan("connections-context-menu");
        model.CloseMenus();
        model.SetConnectionGrouped(true);
        Scan("connections-grouped");
        model.OpenConnectionDetail(model.Connections.Peek()[0]);
        Scan("connection-detail");
        model.CloseConnectionDetail();
        model.SetPage(AppPage.Processes);
        model.OpenColumnDialog();
        Scan("column-dialog");
        model.CloseColumnDialog();
        model.OpenFileOccupancy("C:\\temp\\demo.txt");
        model.QueryFileOccupancyAsync("C:\\temp\\demo.txt").GetAwaiter().GetResult();
        Scan("file-occupancy");
        model.CloseFileOccupancyDialog();
        model.OpenAdvancedDialogAsync(first.ToRow()).GetAwaiter().GetResult();
        Scan("advanced-dialog");
        model.CloseAdvancedDialog();
        string[] categories = ["appearance", "startup", "components", "refresh", "permission", "history", "alerts", "rules", "language", "about"];
        model.OpenSettings(categories[0]);
        foreach (string category in categories)
        {
            model.SetSettingsCategory(category);
            Scan("settings-" + category);
        }

        model.OpenLegalDocument(LegalDocumentKind.License);
        Scan("legal-license");
        model.CloseLegalDocument();
        model.OpenLegalDocument(LegalDocumentKind.ThirdParty);
        Scan("legal-third-party");
        model.CloseLegalDocument();
        model.CloseSettings();
        model.OpenShortcuts();
        Scan("shortcuts");
        model.CloseShortcuts();
        model.OpenNewTask();
        Scan("new-task");
        model.CloseNewTask();
        model.OpenClassicMenu("file");
        Scan("classic-menu");
        model.CloseMenus();

        if (misses.Count > 0)
        {
            Console.Error.WriteLine($"English UI scan found {misses.Count} untranslated Chinese strings:");
            foreach (string miss in misses)
            {
                Console.Error.WriteLine("  " + miss);
            }

            return 1;
        }

        Console.WriteLine("English UI scan passed: no untranslated Chinese in tested states");
        return 0;
    }

    private static bool IsDataText(string text, HashSet<string> dataTexts)
    {
        if (text.Contains("企业微信会议助手", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (string data in dataTexts)
        {
            if (text.StartsWith(data, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCjk(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is >= '\u4e00' and <= '\u9fff')
            {
                return true;
            }
        }

        return false;
    }

    private static int CompareGolden(string generatedDir, string baselineDir, int maxDiffPixels)
    {
        if (!Directory.Exists(baselineDir))
        {
            Console.Error.WriteLine("Golden baseline directory not found: " + Path.GetFullPath(baselineDir));
            return 2;
        }

        string[] files = Directory.GetFiles(baselineDir, "*.png");
        Array.Sort(files, StringComparer.Ordinal);
        int failed = 0;
        foreach (string baselinePath in files)
        {
            string name = Path.GetFileName(baselinePath);
            string generatedPath = Path.Combine(generatedDir, name);
            if (!File.Exists(generatedPath))
            {
                Console.Error.WriteLine("MISSING generated image: " + name);
                failed++;
                continue;
            }

            (bool ok, string message) = ComparePng(baselinePath, generatedPath, maxDiffPixels);
            if (!ok)
            {
                Console.Error.WriteLine("DIFF " + name + ": " + message);
                failed++;
            }
        }

        if (failed > 0)
        {
            Console.Error.WriteLine(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Golden check failed: {failed}/{files.Length} images differ (tolerance {maxDiffPixels} px)"));
            return 1;
        }

        Console.WriteLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Golden check passed: {files.Length} images match {Path.GetFullPath(baselineDir)} (tolerance {maxDiffPixels} px)"));
        return 0;
    }

    private static (bool Ok, string Message) ComparePng(string expectedPath, string actualPath, int maxDiffPixels)
    {
        using Bitmap expected = PngCodec.Load(expectedPath);
        using Bitmap actual = PngCodec.Load(actualPath);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            return (false, string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"size {expected.Width}x{expected.Height} vs {actual.Width}x{actual.Height}"));
        }

        int width = expected.Width;
        int height = expected.Height;
        byte[] expectedRow = new byte[width * 4];
        byte[] actualRow = new byte[width * 4];
        long diffPixels = 0;
        int maxDelta = 0;
        for (int y = 0; y < height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(expected.Address + y * expected.RowBytes, expectedRow, 0, expectedRow.Length);
            System.Runtime.InteropServices.Marshal.Copy(actual.Address + y * actual.RowBytes, actualRow, 0, actualRow.Length);
            for (int x = 0; x < width; x++)
            {
                int index = x * 4;
                int delta = Math.Max(
                    Math.Max(Math.Abs(expectedRow[index] - actualRow[index]), Math.Abs(expectedRow[index + 1] - actualRow[index + 1])),
                    Math.Max(Math.Abs(expectedRow[index + 2] - actualRow[index + 2]), Math.Abs(expectedRow[index + 3] - actualRow[index + 3])));
                if (delta > 0)
                {
                    diffPixels++;
                    if (delta > maxDelta)
                    {
                        maxDelta = delta;
                    }
                }
            }
        }

        if (diffPixels > maxDiffPixels)
        {
            return (false, string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{diffPixels} differing pixels (max channel delta {maxDelta})"));
        }

        return (true, string.Empty);
    }

    private static void Shot(
        string outDir,
        TextEngine textEngine,
        AppRuntime runtime,
        string fileName,
        int width = 1240,
        int height = 800,
        float scale = 1f,
        Action<AppSettings>? configure = null,
        Action<AppModel>? setup = null)
    {
        var settings = new AppSettings();
        settings.Language.Preference = s_defaultLanguage;
        configure?.Invoke(settings);
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new OffscreenHost(page, textEngine, width, height, scale);
        page.RefreshNow();
        host.RunStable();
        setup?.Invoke(page.Model!);
        host.Capture(Path.Combine(outDir, fileName));
        Console.WriteLine("Captured " + fileName);
    }

    private static AppRuntime CreateRuntime(ManualTimeProvider time)
    {
        var store = new SnapshotStore();
        var source = new SyntheticProcessSource();
        var sampler = new SamplingCoordinator(
            new SamplingSources(
                source,
                new SyntheticGpuSource(),
                new SyntheticDiskSource(),
                new SyntheticNetworkSource(),
                new SyntheticPerProcessNetworkSource(),
                new SyntheticBatterySource()),
            store,
            time,
            new SamplingOptions { SourceBudgetMs = 500 });
        var actions = new StubActionService();
        return new AppRuntime
        {
            Snapshots = store,
            Sampler = sampler,
            Commands = new CommandDispatcher(actions),
            Metadata = new ProcessMetadataService(new StubMetadataResolver()),
            Hardware = new HardwareService(new StubHardwareSource()),
            SettingsStore = new MemorySettingsStore(),
            Actions = actions,
            Privilege = new StubPrivilegeBroker(),
            Meters = new PerformanceMeters(),
            Updates = new GoldenUpdateCoordinator(),
            Services = new GoldenServiceStore(),
            Startup = new GoldenStartupStore(),
            Connections = new GoldenConnectionStore(),
            FileOccupancy = new GoldenOccupancyProbe(),
            Windows = new GoldenWindowService(),
            ProcessAdvanced = new GoldenAdvancedService(),
            SelfPid = 999_999,
            IsElevated = false,
        };
    }

    private sealed class GoldenServiceStore : IServiceStore
    {
        private readonly List<ServiceInfo> _items =
        [
            new("Spooler", "Print Spooler", "Print queue and spooler service", ServiceState.Running, ServiceStartType.Automatic, false, 2116, "LocalSystem", @"C:\Windows\System32\spoolsv.exe", "Print", ["RpcSs"], ["Fax"], true, true),
            new("WSearch", "Windows Search", "Indexes files for fast search", ServiceState.Running, ServiceStartType.Automatic, true, 2864, "LocalSystem", @"C:\Windows\System32\SearchIndexer.exe", "Search", ["RpcSs"], [], true, false),
            new("wuauserv", "Windows Update", "Detects and installs Windows updates", ServiceState.Stopped, ServiceStartType.Manual, false, null, "LocalSystem", @"C:\Windows\System32\svchost.exe -k netsvcs", "Windows Update", ["RpcSs"], [], true, true),
            new("Dhcp", "DHCP Client", "Registers and updates IP addresses", ServiceState.Running, ServiceStartType.Automatic, false, 1840, "LocalServiceNetworkRestricted", @"C:\Windows\System32\svchost.exe -k LocalServiceNetworkRestricted", "Network", ["NSI", "Afd"], ["WlanSvc"], true, true),
        ];

        public ValueTask<Result<IReadOnlyList<ServiceInfo>>> QueryAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ServiceInfo>>.Success(_items.ToArray()));

        public ValueTask<CommandOutcome> StartAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> StopAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> RestartAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> PauseAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> ResumeAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> SetStartTypeAsync(string name, ServiceStartTypeOption option, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> DeleteAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
    }

    private sealed class GoldenStartupStore : IStartupStore
    {
        private readonly List<StartupItem> _items =
        [
            new("1", "Browser", "Nebula Software", "有效", true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Browser\\browser.exe\" --startup", @"C:\Program Files\Browser\browser.exe", false, false, "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run"),
            new("2", "CloudSync", "CloudSync Labs", "有效", true, StartupLocationKind.RegistryLocalMachine, "\"C:\\Program Files\\CloudSync\\CloudSync.exe\" /background", @"C:\Program Files\CloudSync\CloudSync.exe", true, false, "HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Run"),
            new("3", "NoteBoard", "NoteBoard Labs", "有效", false, StartupLocationKind.StartupFolderUser, "\"C:\\Program Files\\NoteBoard\\NoteBoard.exe\" --startup", @"C:\Program Files\NoteBoard\NoteBoard.exe", false, false, @"C:\Users\Demo\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup"),
            new("4", "TaskRunner", "Contoso", "有效", true, StartupLocationKind.ScheduledTask, @"C:\Program Files\Contoso\TaskRunner.exe /logon", @"C:\Program Files\Contoso\TaskRunner.exe", true, false, @"\Contoso\TaskRunner"),
            new("5", "MissingApp", null, null, true, StartupLocationKind.RegistryCurrentUser, "\"C:\\Program Files\\Missing\\missing.exe\"", @"C:\Program Files\Missing\missing.exe", false, true, "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run"),
        ];

        public double? LastBiosSeconds => null;

        public ValueTask<Result<IReadOnlyList<StartupItem>>> QueryAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<StartupItem>>.Success(_items.ToArray()));

        public ValueTask<CommandOutcome> SetEnabledAsync(StartupItem item, bool enabled, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> DeleteAsync(StartupItem item, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
    }

    private sealed class GoldenConnectionStore : IConnectionStore
    {
        private readonly List<ConnectionInfo> _items =
        [
            new("1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "192.168.1.20", 50123, "142.250.72.14", 443, ConnectionState.Established, 1000, "ZCode.exe", @"C:\Program Files\ZCode\ZCode.exe"),
            new("2", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "0.0.0.0", 135, "*", 0, ConnectionState.Listen, 4, "System", @"C:\Windows\System32\svchost.exe"),
            new("3", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv6, "::", 445, "*", 0, ConnectionState.Listen, 4, "System"),
            new("4", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, "192.168.1.20", 5353, "*", 0, ConnectionState.Unknown, 1000, "ZCode.exe", @"C:\Program Files\ZCode\ZCode.exe"),
            new("5", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 63342, "127.0.0.1", 51234, ConnectionState.Established, 1001, "Code.exe", @"C:\Program Files\Microsoft VS Code\Code.exe"),
        ];

        public ValueTask<Result<IReadOnlyList<ConnectionInfo>>> QueryAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ConnectionInfo>>.Success(_items.ToArray()));

        public ValueTask<CommandOutcome> DisconnectAsync(ConnectionInfo connection, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
    }

    private sealed class GoldenOccupancyProbe : IFileOccupancyProbe
    {
        public ValueTask<Result<FileOccupancyResult>> QueryAsync(string path, bool includeChildren, bool allowHandleScan, IProgress<FileOccupancyProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            progress?.Report(new FileOccupancyProgress("restart-manager", 30));
            var occupants = new List<FileOccupant>
            {
                new(1000, new ProcessKey(1000, 133_000_000_000_000_000L), "ZCode.exe", @"C:\Program Files\ZCode\ZCode.exe", null, FileOccupancySource.RestartManager),
                new(1001, new ProcessKey(1001, 133_000_000_000_000_100L), "Code.exe", @"C:\Program Files\Microsoft VS Code\Code.exe", null, FileOccupancySource.HandleScan),
            };
            progress?.Report(new FileOccupancyProgress("done", 100));
            return ValueTask.FromResult(Result<FileOccupancyResult>.Success(new FileOccupancyResult(path, occupants, false, false, Array.Empty<string>(), null)));
        }
    }

    private sealed class GoldenWindowService : IWindowService
    {
        public ValueTask<Result<IReadOnlyList<WindowInfo>>> QueryForProcessAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<WindowInfo>>.Success(new List<WindowInfo>
            {
                new(1, key, key.Pid, "WinTask — 进程", true, false, false, true),
            }));

        public ValueTask<Result<WindowInfo?>> PickWindowAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<WindowInfo?>.Success(null));

        public ValueTask<CommandOutcome> ActAsync(WindowInfo window, WindowActionKind action, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
    }

    private sealed class GoldenAdvancedService : IProcessAdvancedService
    {
        public ValueTask<Result<ProcessAdvancedOptions>> QueryAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessAdvancedOptions>.Success(new ProcessAdvancedOptions(key, 0b1111, 4, IoPriorityLevel.Normal, 5, [0, 1], [0, 1, 2, 3], true)));

        public ValueTask<CommandOutcome> SetAffinityAsync(ProcessKey key, ulong affinityMask, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> SetIoPriorityAsync(ProcessKey key, IoPriorityLevel level, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> SetMemoryPriorityAsync(ProcessKey key, int memoryPriority, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
        public ValueTask<CommandOutcome> SetCpuSetsAsync(ProcessKey key, IReadOnlyList<int> cpuSets, CancellationToken cancellationToken = default) => ValueTask.FromResult(CommandOutcome.Ok());
    }

    private sealed class GoldenUpdateCoordinator : IUpdateCoordinator
    {
        public ValueTask<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new UpdateCheckResult(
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
                    "修复高 DPI 缩放与排序问题\n提升启动与滚动性能")));

        public ValueTask<Result<PreparedUpdate>> DownloadUpdateAsync(UpdateRelease release, IProgress<int>? progress = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<PreparedUpdate>.Failure(WinTaskErrorCodes.InvalidState, "golden stub"));

        public ValueTask<Result<bool>> LaunchUpdaterAsync(PreparedUpdate update, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "golden stub"));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset start) => _now = start;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by)
        {
            _ticks += by.Ticks;
            _now += by;
        }
    }

    private sealed class OffscreenHost
    {
        private readonly RenderPipeline _pipeline;
        private readonly UIRoot _root;

        public OffscreenHost(ShellPage page, TextEngine textEngine, int width, int height, float scale)
        {
            _pipeline = new RenderPipeline(textEngine);
            _pipeline.SetViewport(new Size(width, height), scale);
            _root = new UIRoot { Pipeline = _pipeline };
            _root.Mount(page);
            RunStable();
        }

        public Element RootElement => _root.RootElement;

        public void SetViewport(int width, int height)
        {
            _pipeline.SetViewport(new Size(width, height), 1f);
            RunStable();
        }

        public void RunStable()
        {
            for (int i = 0; i < 20 && _root.NeedsFrame; i++)
            {
                _root.RunFrame();
            }
        }

        public void HoverClass(string className, double fx, double fy)
        {
            Element? target = FindClass(RootElement, className);
            if (target is null)
            {
                return;
            }

            Rect rect = target.GetBoundingClientRect();
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            var raw = new RawPointerEvent(
                RawPointerEventType.Move,
                PointerType.Mouse,
                1,
                new Point((float)(rect.Left + rect.Width * fx), (float)(rect.Top + rect.Height * fy)),
                PointerButtons.None,
                PointerButtons.None,
                KeyModifiers.None,
                TimeSpan.Zero,
                1f,
                0f,
                0f,
                false);
            _root.Input.DispatchPointer(in raw);
            RunStable();
        }

        public void MoveAway()
        {
            var raw = new RawPointerEvent(
                RawPointerEventType.Move,
                PointerType.Mouse,
                1,
                new Point(-10f, -10f),
                PointerButtons.None,
                PointerButtons.None,
                KeyModifiers.None,
                TimeSpan.Zero,
                1f,
                0f,
                0f,
                false);
            _root.Input.DispatchPointer(in raw);
        }

        private static Element? FindClass(Element root, string className)
        {
            if (root.HasClass(className))
            {
                return root;
            }

            for (int i = 0; i < root.Children.Count; i++)
            {
                Element? found = FindClass(root.Children[i], className);
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }

        public void Capture(string path)
        {
            RunStable();
            Size viewport = _pipeline.Viewport;
            float scale = _pipeline.Scale > 0 ? _pipeline.Scale : 1f;
            PixelSize pixelSize = PixelSize.FromSize(viewport, scale);
            var backend = new SoftwareRenderBackend();
            using RenderTarget target = backend.CreateOffscreenTarget(pixelSize, scale);
            var options = new RenderOptions(Color.White, null, null, null, _pipeline.VisualSlots);
            target.Render(_pipeline.Frame, in options);
            var rect = new PixelRect(0, 0, pixelSize.Width, pixelSize.Height);
            byte[] pixels = new byte[pixelSize.Width * pixelSize.Height * 4];
            target.ReadPixels(rect, pixels, PixelFormat.Rgba8888);
            using Bitmap bitmap = Bitmap.FromRgbaUnpremultiplied(pixels, pixelSize, PixelFormat.Rgba8888);
            PngCodec.Save(bitmap, path);
        }
    }

    private sealed class SyntheticProcessSource : IProcessSnapshotSource
    {
        private sealed class ProcDef
        {
            public string Name = string.Empty;
            public string? Path;
            public string Group = "System";
            public double CpuWeight;
            public double MemoryMb;
            public double DiskMBps;
            public bool Suspended;
            public bool Efficiency;
            public bool VisibleWindow;
            public int Threads;
            public string User = "Demo";
        }

        private static readonly ProcDef[] s_defs =
        [
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.068, MemoryMb = 860, DiskMBps = 8.6, VisibleWindow = true, Threads = 42 },
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.031, MemoryMb = 310, DiskMBps = 3.2, Threads = 28 },
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.016, MemoryMb = 128, DiskMBps = 1.4, Threads = 22 },
            new() { Name = "Code.exe", Path = @"C:\Program Files\Microsoft VS Code\Code.exe", Group = "Code", CpuWeight = 0.028, MemoryMb = 240, DiskMBps = 1.8, VisibleWindow = true, Threads = 31 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.034, MemoryMb = 512, DiskMBps = 2.6, VisibleWindow = true, Threads = 38 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.012, MemoryMb = 168, DiskMBps = 0.6, Threads = 18 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.008, MemoryMb = 96, DiskMBps = 0.3, Threads = 14 },
            new() { Name = "explorer.exe", Path = @"C:\Windows\explorer.exe", Group = "Explorer", CpuWeight = 0.007, MemoryMb = 92, DiskMBps = 0.4, VisibleWindow = true, Threads = 46 },
            new() { Name = "WeChat.exe", Path = @"C:\Program Files\Tencent\WeChat\WeChat.exe", Group = "WeChat", CpuWeight = 0.014, MemoryMb = 318, DiskMBps = 0.8, VisibleWindow = true, Threads = 32 },
            new() { Name = "WindowsTerminal.exe", Path = @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe", Group = "Terminal", CpuWeight = 0.011, MemoryMb = 124, DiskMBps = 0.2, VisibleWindow = true, Threads = 26 },
            new() { Name = "powershell.exe", Path = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Group = "PowerShell", CpuWeight = 0.018, MemoryMb = 72, DiskMBps = 0.6, Threads = 16 },
            new() { Name = "powershell.exe", Path = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Group = "PowerShell", CpuWeight = 0.004, MemoryMb = 48, DiskMBps = 0.2, Threads = 12 },
            new() { Name = "notepad.exe", Path = @"C:\Windows\System32\notepad.exe", Group = "Notepad", CpuWeight = 0.002, MemoryMb = 24, DiskMBps = 0.1, VisibleWindow = true, Threads = 8 },
            new() { Name = "steam.exe", Path = @"C:\Program Files (x86)\Steam\steam.exe", Group = "Steam", CpuWeight = 0.006, MemoryMb = 186, DiskMBps = 0.5, Threads = 44 },
            new() { Name = "OneDrive.exe", Path = @"C:\Program Files\Microsoft OneDrive\OneDrive.exe", Group = "OneDrive", CpuWeight = 0.004, MemoryMb = 112, DiskMBps = 1.1, Efficiency = true, Threads = 24 },
            new() { Name = "SearchHost.exe", Path = @"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS\SearchHost.exe", Group = "Search", CpuWeight = 0.001, MemoryMb = 84, Suspended = true, Threads = 18 },
            new() { Name = "WidgetService.exe", Path = @"C:\Windows\SystemApps\MicrosoftWindows.Client.WebExperience\WidgetService.exe", Group = "Widgets", CpuWeight = 0.003, MemoryMb = 66, VisibleWindow = true, Threads = 21 },
            new() { Name = "RuntimeBroker.exe", Path = @"C:\Windows\System32\RuntimeBroker.exe", Group = "RuntimeBroker", CpuWeight = 0.002, MemoryMb = 34, Threads = 12 },
            new() { Name = "RuntimeBroker.exe", Path = @"C:\Windows\System32\RuntimeBroker.exe", Group = "RuntimeBroker", CpuWeight = 0.001, MemoryMb = 28, Threads = 11 },
            new() { Name = "dwm.exe", Path = @"C:\Windows\System32\dwm.exe", Group = "DWM", CpuWeight = 0.019, MemoryMb = 148, DiskMBps = 0.3, Threads = 24 },
            new() { Name = "svchost.exe", Path = @"C:\Windows\System32\svchost.exe", Group = "Service Host", CpuWeight = 0.006, MemoryMb = 42, DiskMBps = 0.3, Threads = 18, User = "SYSTEM" },
            new() { Name = "svchost.exe", Path = @"C:\Windows\System32\svchost.exe", Group = "Service Host", CpuWeight = 0.004, MemoryMb = 32, DiskMBps = 0.2, Threads = 14, User = "SYSTEM" },
            new() { Name = "svchost.exe", Path = @"C:\Windows\System32\svchost.exe", Group = "Service Host", CpuWeight = 0.003, MemoryMb = 26, DiskMBps = 0.1, Threads = 11, User = "SYSTEM" },
            new() { Name = "svchost.exe", Path = @"C:\Windows\System32\svchost.exe", Group = "Service Host", CpuWeight = 0.002, MemoryMb = 21, DiskMBps = 0.1, Threads = 9, User = "NETWORK SERVICE" },
            new() { Name = "System", Path = null, Group = "System", CpuWeight = 0.009, MemoryMb = 16, DiskMBps = 4.2, Threads = 128, User = "SYSTEM" },
            new() { Name = "Registry", Path = null, Group = "Registry", CpuWeight = 0.001, MemoryMb = 12, Threads = 4, User = "SYSTEM" },
            new() { Name = "lsass.exe", Path = @"C:\Windows\System32\lsass.exe", Group = "lsass", CpuWeight = 0.002, MemoryMb = 54, Threads = 22, User = "SYSTEM" },
            new() { Name = "企业微信会议助手（长文本测试）.exe", Path = @"C:\Program Files\Tencent\WXWork\MeetingAssistant.exe", Group = "WXWork", CpuWeight = 0.005, MemoryMb = 132, Threads = 17 },
        ];

        private int _sample;

        private static uint ParentPidOf(int index) => index switch
        {
            1 or 2 => 1000u,
            5 or 6 => 1016u,
            11 => 1040u,
            18 => 1072u,
            25 or 26 or 27 => 0u,
            _ => 4u,
        };

        public ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            const int logical = 8;
            const double baseMhz = 3200;
            const double baseCyclesPerSecond = 3_200_000_000d;
            long ts = 1_764_000_000_000L + _sample * 1000L;
            var processes = new RawProcessSample[s_defs.Length];

            for (int i = 0; i < s_defs.Length; i++)
            {
                ProcDef def = s_defs[i];
                double wave = 0.75 + 0.25 * Math.Sin((t + i * 3.4) / 7.0);
                double cpuPercent = def.CpuWeight * 100d * wave;
                long cpuTicks = (long)(_sample * cpuPercent / 100d * logical * 10_000_000d);
                long cycles = (long)(_sample * cpuPercent / 100d * logical * baseCyclesPerSecond);
                long memBytes = (long)(def.MemoryMb * 1024d * 1024d * (0.97 + 0.03 * Math.Sin((t + i) / 5.0)));
                long diskBytes = (long)(_sample * def.DiskMBps * 1024d * 1024d);
                processes[i] = new RawProcessSample(
                    new ProcessKey(1000u + (uint)(i * 4), 133_000_000_000_000_000L + i * 10_000L),
                    ParentPidOf(i),
                    def.Name,
                    def.Path,
                    cpuTicks,
                    def.Threads,
                    120 + i * 7 + _sample / 8,
                    8,
                    1,
                    memBytes,
                    (long)(memBytes * 1.15),
                    (long)(memBytes * 1.35),
                    diskBytes,
                    diskBytes / 3,
                    0,
                    0,
                    0,
                    0,
                    i is 0 or 1,
                    def.Suspended,
                    def.Efficiency,
                    def.VisibleWindow,
                    def.User == "SYSTEM",
                    def.User,
                    "S-1-5-18",
                    cycles);
            }

            double[] coreValues = new double[logical];
            double totalCore = 0;
            for (int c = 0; c < logical; c++)
            {
                double core = 18 + (c % 2 == 0 ? 9 : -4) * Math.Sin((t + c * 1.3) / 6.0) + (c == 2 ? 14 * Math.Sin(t / 3.1) : 0);
                coreValues[c] = Math.Clamp(core, 1, 96);
                totalCore += coreValues[c];
            }

            long totalMemory = 16L * 1024 * 1024 * 1024;
            double usedMemory = 7.3 + 0.45 * Math.Sin(t / 8.0);
            long usedBytes = (long)(usedMemory * 1024 * 1024 * 1024);
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = logical,
                PhysicalCoreCount = 8,
                TotalPercent = MetricValue<double>.Valid(Math.Round(totalCore / logical, 1), MetricSource.NtSnapshot, ts),
                KernelPercent = MetricValue<double>.Valid(4.2, MetricSource.NtSnapshot, ts),
                UserPercent = MetricValue<double>.Valid(Math.Round(totalCore / logical - 4.2, 1), MetricSource.NtSnapshot, ts),
                Cores = [new CpuCoreSample(0, coreValues[0]), new CpuCoreSample(1, coreValues[1]), new CpuCoreSample(2, coreValues[2]), new CpuCoreSample(3, coreValues[3]), new CpuCoreSample(4, coreValues[4]), new CpuCoreSample(5, coreValues[5]), new CpuCoreSample(6, coreValues[6]), new CpuCoreSample(7, coreValues[7])],
                NumaNodes = [new CpuNumaNodeSample(0, Math.Round((coreValues[0] + coreValues[1] + coreValues[2] + coreValues[3]) / 4.0, 1)), new CpuNumaNodeSample(1, Math.Round((coreValues[4] + coreValues[5] + coreValues[6] + coreValues[7]) / 4.0, 1))],
                CurrentFrequencyMhz = MetricValue<double>.Valid(3700 + 180 * Math.Sin(t / 4.0), MetricSource.Win32, ts),
                BaseFrequencyMhz = MetricValue<double>.Valid(baseMhz, MetricSource.Registry, ts),
                ProcessCount = s_defs.Length,
                ThreadCount = 612,
                HandleCount = 38_420,
                UptimeSeconds = 86_400 + _sample,
            };
            var memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(totalMemory, MetricSource.Win32, ts),
                AvailableBytes = MetricValue<long>.Valid(totalMemory - usedBytes, MetricSource.Win32, ts),
                UsedBytes = MetricValue<long>.Valid(usedBytes, MetricSource.Win32, ts),
                CompressedBytes = MetricValue<long>.Valid((long)(1.15 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                CommitTotalBytes = MetricValue<long>.Valid((long)(8.6 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                CommitLimitBytes = MetricValue<long>.Valid((long)(24.0 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                CachedBytes = MetricValue<long>.Valid((long)(3.4 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                PagedPoolBytes = MetricValue<long>.Valid((long)(512 * 1024 * 1024), MetricSource.Win32, ts),
                NonPagedPoolBytes = MetricValue<long>.Valid((long)(704 * 1024 * 1024), MetricSource.Win32, ts),
                HardwareReservedBytes = MetricValue<long>.Valid((long)(320 * 1024 * 1024), MetricSource.Win32, ts),
            };
            return ValueTask.FromResult(Result<RawProcessBatch>.Success(new RawProcessBatch(processes, cpu, memory, ts, _sample)));
        }
    }

    private sealed class SyntheticGpuSource : IGpuSource
    {
        private int _sample;

        public ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            double util = Math.Clamp(24 + 18 * Math.Sin(t / 5.0) + 8 * Math.Sin(t / 2.1), 2, 99);
            var adapters = new List<GpuAdapterMetrics>
            {
                new()
                {
                    Index = 0,
                    Name = "NVIDIA GeForce RTX 4070 SUPER",
                    DriverVersion = "31.0.15.5222",
                    DedicatedMemoryBytes = 12L * 1024 * 1024 * 1024,
                    SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
                    UtilizationPercent = MetricValue<double>.Valid(Math.Round(util, 1), MetricSource.Pdh),
                    BusiestEngine = "3D",
                    Engines =
                    [
                        new GpuEngineSample("3D", Math.Round(util, 1)),
                        new GpuEngineSample("Copy", Math.Round(2.4 + 1.2 * Math.Sin(t / 3.0), 1)),
                        new GpuEngineSample("VideoEncode", Math.Round(0.8 + 0.5 * Math.Sin(t / 4.0), 1)),
                    ],
                    DedicatedMemoryUsedBytes = MetricValue<double>.Valid((long)(2.35 * 1024 * 1024 * 1024 + 96 * 1024 * 1024 * Math.Sin(t / 6.0)), MetricSource.Pdh),
                    SharedMemoryUsedBytes = MetricValue<double>.Valid((long)(420 * 1024 * 1024), MetricSource.Pdh),
                },
            };
            var processes = new Dictionary<uint, ProcessGpuSample>
            {
                [1000] = new(3.8, "3D", 512L * 1024 * 1024, 64L * 1024 * 1024),
                [1016] = new(1.1, "3D", 180L * 1024 * 1024, 32L * 1024 * 1024),
                [1012] = new(0.4, "3D", 96L * 1024 * 1024, 16L * 1024 * 1024),
                [1080] = new(1.6, "3D", 24L * 1024 * 1024, 48L * 1024 * 1024),
            };
            return ValueTask.FromResult(Result<GpuBatch>.Success(new GpuBatch(adapters, processes, NpuMetrics.Unavailable)));
        }
    }

    private sealed class SyntheticDiskSource : IDiskSource
    {
        private int _sample;

        public ValueTask<Result<IReadOnlyList<DiskDeviceMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            double read = 68 + 32 * Math.Sin(t / 4.5);
            double write = 34 + 18 * Math.Sin(t / 3.3 + 1.2);
            var disks = new List<DiskDeviceMetrics>
            {
                new()
                {
                    Name = "磁盘 0 (C: D:)",
                    Model = "Samsung SSD 990 PRO 2TB",
                    MountPoint = "C:, D:",
                    ActivityPercent = MetricValue<double>.Valid(Math.Clamp(18 + 12 * Math.Sin(t / 5.0), 1, 99), MetricSource.Win32),
                    ReadBytesPerSecond = MetricValue<double>.Valid((long)(read * 1024 * 1024), MetricSource.Win32),
                    WriteBytesPerSecond = MetricValue<double>.Valid((long)(write * 1024 * 1024), MetricSource.Win32),
                    AverageResponseMs = MetricValue<double>.Valid(Math.Round(0.4 + 0.2 * Math.Abs(Math.Sin(t / 4.0)), 2), MetricSource.Win32),
                    QueueLength = MetricValue<double>.Valid(Math.Round(0.3 + 0.25 * Math.Abs(Math.Sin(t / 3.0)), 2), MetricSource.Win32),
                    CapacityBytes = 2L * 1024 * 1024 * 1024 * 1024,
                    FreeBytes = 1080L * 1024 * 1024 * 1024,
                    FileSystem = "NTFS",
                    IsSystemDisk = true,
                    HasPageFile = true,
                    MediaType = "NVMe",
                },
            };
            return ValueTask.FromResult(Result<IReadOnlyList<DiskDeviceMetrics>>.Success(disks));
        }
    }

    private sealed class SyntheticNetworkSource : INetworkSource
    {
        private int _sample;

        public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            double send = Math.Max(0, 1.8 + 1.4 * Math.Sin(t / 3.7));
            double receive = Math.Max(0, 6.4 + 4.2 * Math.Sin(t / 4.3 + 0.8));
            var adapters = new List<NetworkAdapterMetrics>
            {
                new()
                {
                    Name = "以太网",
                    Description = "Intel(R) Ethernet Controller I226-V",
                    DnsName = "desktop.wintask.local",
                    SendMbps = MetricValue<double>.Valid(Math.Round(send, 2), MetricSource.Win32),
                    ReceiveMbps = MetricValue<double>.Valid(Math.Round(receive, 2), MetricSource.Win32),
                    SendBytesPerSecond = (long)(send * 1_000_000 / 8),
                    ReceiveBytesPerSecond = (long)(receive * 1_000_000 / 8),
                    LinkSpeedBitsPerSecond = 1_000_000_000,
                    MacAddress = "00-1B-21-5A-7C-3E",
                    Mtu = 1500,
                    Ipv4 = "192.168.1.20",
                    Ipv6 = "fe80::1b21:5a7c:3e",
                    DriverVersion = "12.18.9.12",
                    AdapterType = "Ethernet 802.3",
                    IsUp = true,
                },
            };
            return ValueTask.FromResult(Result<IReadOnlyList<NetworkAdapterMetrics>>.Success(adapters));
        }
    }

    private sealed class SyntheticPerProcessNetworkSource : IPerProcessNetworkSource
    {
        private int _sample;

        public ValueTask<Result<PerProcessNetworkBatch>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            double a = Math.Max(0, 0.9 + 0.6 * Math.Sin(t / 3.4));
            var rates = new Dictionary<uint, NetworkRateSample>
            {
                [1000] = new(Math.Round(a, 2), Math.Round(a + 2.6, 2), (long)(a * 125_000), (long)((a + 2.6) * 125_000)),
                [1016] = new(0.12, 0.42, 15_000, 52_500),
                [1048] = new(0.04, 0.18, 5_000, 22_500),
                [1080] = new(0, 0, 0, 0),
            };
            return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Success(new PerProcessNetworkBatch(rates, 0.02, 0.05)));
        }
    }

    private sealed class SyntheticBatterySource : IBatterySource
    {
        private int _sample;

        public ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default)
        {
            _sample++;
            double t = _sample;
            var battery = new BatteryMetrics
            {
                IsPresent = true,
                OnAcPower = false,
                IsCharging = false,
                ChargePercent = MetricValue<double>.Valid(Math.Max(38, 76 - t * 0.08), MetricSource.Win32),
                VoltageVolts = MetricValue<double>.Valid(15.42, MetricSource.Win32),
                DischargePowerWatts = MetricValue<double>.Valid(Math.Round(9.8 + 1.1 * Math.Sin(t / 5.0), 2), MetricSource.Win32),
                DesignCapacityMwh = MetricValue<double>.Valid(80_000, MetricSource.Win32),
                FullChargeCapacityMwh = MetricValue<double>.Valid(74_500, MetricSource.Win32),
                CurrentCapacityMwh = MetricValue<double>.Valid(56_600, MetricSource.Win32),
                HealthPercent = MetricValue<double>.Valid(93.1, MetricSource.Win32),
                CycleCount = MetricValue<int>.Valid(142, MetricSource.Win32),
                EstimatedRemainingMinutes = MetricValue<int>.Valid(345, MetricSource.Win32),
                Chemistry = "Li-ion",
                Manufacturer = "SMP",
                Model = "5B11H56379",
                DevicePath = @"\Device\Battery\0001",
            };
            return ValueTask.FromResult(Result<BatteryMetrics>.Success(battery));
        }
    }

    private sealed class StubActionService : IProcessActionService
    {
        public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok("done"));
    }

    private sealed class StubPrivilegeBroker : IPrivilegeBroker
    {
        public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(Result<bool>.Success(false));

        public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok("elevated"));
    }

    private sealed class StubMetadataResolver : IProcessMetadataResolver
    {
        public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessMetadata>.Success(new ProcessMetadata(key, @"C:\Program Files\ZCode\ZCode.exe", "ZCode.exe", "Demo", "S-1-5-21-1", "WinTask Labs", "有效", false, true)));
    }

    private sealed class StubHardwareSource : IHardwareInfoSource
    {
        public ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(Result<HardwareOverview>.Success(new HardwareOverview
            {
                CollectedAtUnixMs = 1_764_000_000_000L,
                Cpu = new CpuHardwareInfo
                {
                    Name = "AMD Ryzen 7 7800X3D 8-Core Processor",
                    Manufacturer = "AuthenticAMD",
                    PhysicalCores = 8,
                    LogicalProcessors = 8,
                    BaseFrequencyMhz = 3200,
                    L2CacheBytes = 8L * 1024 * 1024,
                    L3CacheBytes = 96L * 1024 * 1024,
                },
                Memory = new MemoryHardwareInfo
                {
                    TotalBytes = 16L * 1024 * 1024 * 1024,
                    Modules = [new MemoryModuleInfo { Slot = "DIMM_A1", Manufacturer = "Kingston", PartNumber = "KF560C36-16", CapacityBytes = 16L * 1024 * 1024 * 1024, ConfiguredSpeedMhz = 6000, MaxSpeedMhz = 6000 }],
                },
            }));
        }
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
}
