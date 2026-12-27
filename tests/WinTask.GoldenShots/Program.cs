using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        if (args.Length > 0 && string.Equals(args[0], "--self-test", StringComparison.Ordinal))
        {
            return RunSelfTest();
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

        // Minimum-size performance pages: chart/stats must stack without overlap or clipping.
        perfHost.SetViewport(960, 600);
        perfModel.SelectResource(0);
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-960x600.png"));
        perfModel.SelectResource(4);
        perfHost.Capture(Path.Combine(outDir, "performance-gpu-960x600.png"));
        perfModel.SelectResource(5);
        perfHost.Capture(Path.Combine(outDir, "performance-battery-960x600.png"));

        perfHost.SetViewport(1024, 768);
        perfModel.SelectResource(0);
        perfModel.SetCpuChartMode(CpuChartMode.Logical);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-logical-1024x768.png"));
        perfModel.SetCpuChartMode(CpuChartMode.Overall);

        // Absolute minimum window: 800x520 must stay readable without distorting charts or sheets.
        perfHost.SetViewport(800, 520);
        perfModel.SelectResource(0);
        perfModel.SetCpuChartMode(CpuChartMode.Overall);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-800x520.png"));
        perfModel.SelectResource(1);
        perfHost.Capture(Path.Combine(outDir, "performance-memory-800x520.png"));
        perfModel.SelectResource(2);
        perfHost.Capture(Path.Combine(outDir, "performance-disk-800x520.png"));
        perfModel.SelectResource(3);
        perfHost.Capture(Path.Combine(outDir, "performance-network-800x520.png"));
        perfModel.SelectResource(4);
        perfHost.Capture(Path.Combine(outDir, "performance-gpu-800x520.png"));
        perfModel.SelectResource(5);
        perfHost.Capture(Path.Combine(outDir, "performance-battery-800x520.png"));
        perfModel.SelectResource(0);
        perfModel.SetCpuChartMode(CpuChartMode.Logical);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-logical-800x520.png"));
        perfModel.SetCpuChartMode(CpuChartMode.Overall);

        perfHost.SetViewport(1240, 800);
        perfModel.UpdateSettings(settings => settings.Appearance.Theme = AppTheme.Dark);
        perfModel.SelectResource(0);
        perfModel.SetCpuChartMode(CpuChartMode.Overall);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-dark-1240x800.png"));
        perfModel.SelectResource(1);
        perfHost.Capture(Path.Combine(outDir, "performance-memory-dark-1240x800.png"));
        perfModel.SelectResource(0);
        perfModel.SetCpuChartMode(CpuChartMode.Logical);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-cpu-logical-dark-1240x800.png"));
        perfModel.SelectResource(4);
        perfHost.Settle();
        perfHost.Capture(Path.Combine(outDir, "performance-gpu-dark-1240x800.png"));

        // Process page and overlay variants with the latest snapshot.
        Shot(outDir, textEngine, runtime, "processes-light-1240x800.png");
        Shot(outDir, textEngine, runtime, "processes-hover-1240x800.png", hover: host => host.HoverProcessRow(2));
        Shot(outDir, textEngine, runtime, "processes-sorted-memory-1240x800.png", setup: model => model.SetSort(new ProcessSort(ProcessColumnKey.Memory, Descending: true)));
        Shot(outDir, textEngine, runtime, "processes-dark-1240x800.png", configure: s => s.Appearance.Theme = AppTheme.Dark);
        Shot(outDir, textEngine, runtime, "processes-dark-hover-1240x800.png", configure: s => s.Appearance.Theme = AppTheme.Dark, hover: host => host.HoverProcessRow(2));
        Shot(outDir, textEngine, runtime, "processes-high-contrast-1240x800.png", configure: s => s.Appearance.HighContrast = true);
        Shot(outDir, textEngine, runtime, "processes-200pct-1240x800.png", width: 1240, height: 800, scale: 2f);
        Shot(outDir, textEngine, runtime, "processes-960x600.png", width: 960, height: 600);
        Shot(outDir, textEngine, runtime, "processes-1024x768.png", width: 1024, height: 768);
        Shot(outDir, textEngine, runtime, "processes-1280x800.png", width: 1280, height: 800);
        Shot(outDir, textEngine, runtime, "processes-1600x900.png", width: 1600, height: 900);
        Shot(outDir, textEngine, runtime, "processes-list-longtext-1240x800.png", setup: model => model.SetViewMode(ProcessViewMode.List));
        Shot(outDir, textEngine, runtime, "processes-tree-1240x800.png", setup: model => model.SetViewMode(ProcessViewMode.Tree));
        Shot(outDir, textEngine, runtime, "processes-compact-800x520.png", width: 800, height: 520);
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
        detailHost.SetViewport(800, 520);
        detailHost.Settle();
        detailHost.Capture(Path.Combine(outDir, "detail-sheet-800x520.png"));
        Console.WriteLine("Captured detail-sheet-800x520.png");
        var diagnosticsTime = new ManualTimeProvider(time.GetUtcNow());
        AppRuntime diagnosticsRuntime = CreateRuntime(
            diagnosticsTime,
            history: BuildGoldenHistory(diagnosticsTime),
            signatures: new GoldenSignatureService(),
            waitChain: new GoldenWaitChainProbe(),
            processDiagnostics: new GoldenProcessDiagnosticsService());
        for (int i = 0; i < 12; i++)
        {
            diagnosticsTime.Advance(TimeSpan.FromSeconds(1));
            diagnosticsRuntime.Sampler.SampleOnceAsync().GetAwaiter().GetResult();
        }

        var diagnosticsPage = new ShellPage { Runtime = diagnosticsRuntime, Settings = detailSettings, AutoRefresh = false };
        var diagnosticsHost = new OffscreenHost(diagnosticsPage, textEngine, 1240, 800, 1f);
        diagnosticsPage.RefreshNow();
        diagnosticsHost.RunStable();
        AppModel diagnosticsModel = diagnosticsPage.Model!;
        ProcessRowView richDetailRow = diagnosticsModel.Snapshot.Peek().Rows[0];
        diagnosticsModel.OpenDetail(richDetailRow);
        diagnosticsModel.LoadMetadataAsync(richDetailRow.Key).GetAwaiter().GetResult();
        diagnosticsModel.LoadDetailSignatureAsync(richDetailRow.Key).GetAwaiter().GetResult();
        diagnosticsModel.LoadDetailWaitChainAsync(richDetailRow.Key).GetAwaiter().GetResult();
        diagnosticsModel.LoadDetailServicesAsync(richDetailRow.Key, richDetailRow.Name).GetAwaiter().GetResult();
        diagnosticsModel.LoadDetailWindowsAsync(richDetailRow.Key).GetAwaiter().GetResult();
        diagnosticsHost.RunStable();
        diagnosticsHost.ScrollClassToTop("wt-sheet-body", "wt-diag-detail-card");
        diagnosticsHost.Capture(Path.Combine(outDir, "detail-sheet-diagnostics-1240x800.png"));
        Console.WriteLine("Captured detail-sheet-diagnostics-1240x800.png");

        Shot(outDir, textEngine, diagnosticsRuntime, "history-compact-800x520.png", width: 800, height: 520, setup: model =>
        {
            model.SetPage(AppPage.History);
            model.LoadHistoryAsync().GetAwaiter().GetResult();
        });

        Shot(outDir, textEngine, runtime, "settings-appearance-1240x800.png", setup: model => model.OpenSettings("appearance"));
        Shot(outDir, textEngine, runtime, "settings-appearance-dark-1240x800.png", configure: s => s.Appearance.Theme = AppTheme.Dark, setup: model => model.OpenSettings("appearance"));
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
        Shot(outDir, textEngine, runtime, "palette-search-1240x800.png", setup: model =>
        {
            model.OpenPalette();
            model.SetPaletteQuery("内存");
        });
        Shot(outDir, textEngine, runtime, "palette-process-search-1240x800.png", setup: model =>
        {
            model.OpenPalette();
            model.SetPaletteQuery("ZCode");
        });
        Shot(outDir, textEngine, runtime, "services-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.SelectOnlyService(model.Services.Peek()[0].Name);
        });
        Shot(outDir, textEngine, runtime, "services-960x600.png", width: 960, height: 600, setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.SelectOnlyService(model.Services.Peek()[0].Name);
        });
        Shot(outDir, textEngine, runtime, "services-compact-800x520.png", width: 800, height: 520, setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
            model.SelectOnlyService(model.Services.Peek()[0].Name);
        });
        Shot(outDir, textEngine, runtime, "services-hover-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
        }, hover: host => host.HoverNthClass("wt-mt-name-text", 1));
        Shot(outDir, textEngine, runtime, "services-dark-hover-1240x800.png", configure: s => s.Appearance.Theme = AppTheme.Dark, setup: model =>
        {
            model.SetPage(AppPage.Services);
            model.LoadServicesAsync().GetAwaiter().GetResult();
        }, hover: host => host.HoverNthClass("wt-mt-name-text", 1));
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
        Shot(outDir, textEngine, runtime, "service-detail-800x520.png", width: 800, height: 520, setup: model =>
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
        Shot(outDir, textEngine, runtime, "startup-960x600.png", width: 960, height: 600, setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "startup-compact-800x520.png", width: 800, height: 520, setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "startup-hover-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
        }, hover: host => host.HoverNthClass("wt-mt-name-text", 1));
        Shot(outDir, textEngine, runtime, "startup-detail-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Startup);
            model.LoadStartupAsync().GetAwaiter().GetResult();
            model.OpenStartupDetail(model.StartupItems.Peek()[0]);
        });
        Shot(outDir, textEngine, runtime, "startup-detail-800x520.png", width: 800, height: 520, setup: model =>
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
        Shot(outDir, textEngine, runtime, "connections-960x600.png", width: 960, height: 600, setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
        });
        Shot(outDir, textEngine, runtime, "connections-compact-800x520.png", width: 800, height: 520, setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
            model.SelectOnlyConnection(model.Connections.Peek()[0].Id);
        });
        Shot(outDir, textEngine, runtime, "connections-hover-1240x800.png", setup: model =>
        {
            model.SetPage(AppPage.Connections);
            model.LoadConnectionsAsync().GetAwaiter().GetResult();
        }, hover: host => host.HoverNthClass("wt-mt-name-text", 1));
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
        Shot(outDir, textEngine, runtime, "connection-detail-800x520.png", width: 800, height: 520, setup: model =>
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
        GoldenHistoryService history = BuildGoldenHistory(time);
        GoldenHistoryService importedHistory = BuildGoldenHistory(time, imported: true);
        AppRuntime runtime = CreateRuntime(
            time,
            history,
            _ => ValueTask.FromResult(Result<IHistoryService>.Success(importedHistory)),
            new GoldenRuleService(),
            new GoldenDiagnosisService(),
            new GoldenSignatureService(),
            new GoldenWaitChainProbe(),
            new GoldenProcessDiagnosticsService(),
            new GoldenStartupImpactService());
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
        bool IsProcessDataText(string text)
        {
            // Process names, display names and paths are data fields: they are never translated
            // by the UI, so CJK is allowed only when the text matches a real snapshot row.
            SnapshotView snapshot = model.Snapshot.Peek();
            if (!snapshot.HasData)
            {
                return false;
            }

            for (int i = 0; i < snapshot.Rows.Count; i++)
            {
                ProcessRowView row = snapshot.Rows[i];
                if (string.Equals(row.Name, text, StringComparison.Ordinal)
                    || string.Equals(row.DisplayName, text, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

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

                if (element.Children.Count == 0)
                {
                    string text = element.TextContent;
                    if (HasCjk(text)
                        && !dataTexts.Contains(text)
                        && !IsDataText(text, dataTexts)
                        && !(cls.Contains("wt-proc-name", StringComparison.Ordinal) && IsProcessDataText(text)))
                    {
                        misses.Add($"[{state}] text: {text}");
                    }
                }

                foreach (string attr in new[] { "aria-label", "title", "placeholder" })
                {
                    string? value = element.GetAttribute(attr);
                    if (!string.IsNullOrEmpty(value) && HasCjk(value)
                        && !IsDataText(value, dataTexts)
                        && !(cls.Contains("wt-proc-name", StringComparison.Ordinal) && IsProcessDataText(value)))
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
        foreach (string query in new[] { "settings", "startup", "rules", "history", "diagnosis", "占用" })
        {
            model.SetPaletteQuery(query);
            Scan("palette-search-" + query);
        }

        model.ClosePalette();
        model.SetPage(AppPage.Performance);
        SnapshotView perfSnapshot = model.Snapshot.Peek();
        var adaptersWithWifi = new List<NetworkAdapterMetrics>();
        for (int i = 0; i < perfSnapshot.System.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = perfSnapshot.System.NetworkAdapters[i];
            adaptersWithWifi.Add(i == 0
                ? adapter with { Ssid = "Home Network", SignalQualityPercent = 73, DnsName = "corp.example", IsWireless = true, HasWirelessStatus = true }
                : adapter);
        }

        BluetoothMetrics englishBluetooth = new()
        {
            IsPresent = true,
            RadioState = BluetoothRadioState.On,
            AdapterName = "Intel Bluetooth Adapter",
            Address = "AA:BB:CC:DD:EE:FF",
            Manufacturer = "Intel",
            Connectable = true,
            Discoverable = false,
            Devices =
            [
                new BluetoothDeviceMetrics("Headphones", "11:22:33:44:55:66", BluetoothDeviceCategory.Audio, false, true),
                new BluetoothDeviceMetrics("Mouse", "AA:BB:CC:11:22:33", BluetoothDeviceCategory.Peripheral, true, false),
                new BluetoothDeviceMetrics("Band", "", BluetoothDeviceCategory.OtherLowEnergy, true, null),
            ],
        };
        model.Snapshot.Value = perfSnapshot with
        {
            System = perfSnapshot.System with { NetworkAdapters = adaptersWithWifi, Bluetooth = englishBluetooth },
        };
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
        model.SetPage(AppPage.Processes);
        Scan("processes-return");

        // Diagnosis banners, compact strip, history diagnosis stack and warning history.
        model.LoadDiagnosisAsync(force: true).GetAwaiter().GetResult();
        Scan("processes-diagnosis-banners");
        model.LeakHints.Value = new List<LeakHint>
        {
            new(new ProcessKey(1000, 133_000_000_000_000_000L), "ZCode.exe", LeakKind.Handles, 1200, 500, "句柄数在 30 个采样内增长 1200，当前 3319", 1_700_000_000_000),
        };
        ProcessRowView first = model.Snapshot.Peek().Rows[0];
        model.OpenDetail(first);
        model.LoadMetadataAsync(first.Key).GetAwaiter().GetResult();
        Scan("detail-sheet");
        model.CloseDetail();
        model.SetDiagnosisBannersEnabled(false);
        Scan("processes-diagnosis-hidden");
        model.SetDiagnosisBannersEnabled(true);

        // Rich process detail: file signature/hash, wait chain analysis, troubleshooting tools, windows, services, leak hint.
        model.OpenDetail(first);
        model.LoadDetailSignatureAsync(first.Key).GetAwaiter().GetResult();
        model.LoadDetailWaitChainAsync(first.Key).GetAwaiter().GetResult();
        model.LoadDetailServicesAsync(first.Key, first.Name).GetAwaiter().GetResult();
        model.LoadDetailWindowsAsync(first.Key).GetAwaiter().GetResult();
        Scan("detail-sheet-rich");
        model.CloseDetail();

        model.SetPage(AppPage.Services);
        model.LoadServicesAsync().GetAwaiter().GetResult();
        ServiceInfo service = model.Services.Peek()[0];
        model.SelectOnlyService(service.Name);
        Scan("services");
        model.OpenContextMenu(ServicesPage.BuildRowMenu(model, service, 1150, 720));
        Scan("services-context-menu");
        model.CloseMenus();
        model.OpenServiceDetail(service);
        Scan("service-detail");
        model.CloseServiceDetail();
        model.RequestServiceAction(service, ServiceActionKind.Stop);
        Scan("confirm-service-stop");
        model.CancelActionConfirm();
        model.RequestServiceAction(service, ServiceActionKind.Delete);
        Scan("confirm-service-delete");
        model.ConfirmActionPending();
        Scan("confirm-service-delete-again");
        model.CancelActionConfirm();

        model.SetPage(AppPage.Startup);
        model.LoadStartupAsync().GetAwaiter().GetResult();
        StartupItem startupItem = model.StartupItems.Peek()[0];
        Scan("startup");
        model.OpenContextMenu(StartupPage.BuildRowMenu(model, startupItem, 600, 400));
        Scan("startup-context-menu");
        model.CloseMenus();
        model.OpenStartupDetail(startupItem);
        model.LoadStartupImpactAsync().GetAwaiter().GetResult();
        Scan("startup-detail");
        model.CloseStartupDetail();
        model.RequestToggleStartup(startupItem);
        Scan("confirm-startup-disable");
        model.CancelActionConfirm();
        model.RequestDeleteStartup(startupItem);
        Scan("confirm-startup-delete");
        model.CancelActionConfirm();

        model.SetPage(AppPage.Connections);
        model.LoadConnectionsAsync().GetAwaiter().GetResult();
        ConnectionInfo connection = model.Connections.Peek()[0];
        Scan("connections");
        model.OpenContextMenu(ConnectionsPage.BuildRowMenu(model, connection, 600, 400));
        Scan("connections-context-menu");
        model.CloseMenus();
        model.SetConnectionGrouped(true);
        Scan("connections-grouped");
        model.OpenConnectionDetail(connection);
        Scan("connection-detail");
        model.CloseConnectionDetail();
        model.RequestDisconnectConnections([connection]);
        Scan("confirm-disconnect");
        model.CancelActionConfirm();

        // History page, imported copy, replay and read-only source.
        model.SetPage(AppPage.History);
        model.LoadHistoryAsync().GetAwaiter().GetResult();
        Scan("history");
        foreach (HistoryMetricKind metric in new[] { HistoryMetricKind.Memory, HistoryMetricKind.Disk, HistoryMetricKind.Network, HistoryMetricKind.Gpu })
        {
            model.SetHistoryMetric(metric);
            Scan("history-metric-" + metric);
        }

        model.SetHistoryMetric(HistoryMetricKind.Cpu);
        model.ToggleHistoryCompare();
        Scan("history-compare");
        model.ToggleHistoryCompare();
        model.ToggleHistoryWatchedOnly();
        Scan("history-watched");
        model.ToggleHistoryWatchedOnly();
        model.SetHistorySearch("ZCode");
        Scan("history-search");
        model.SetHistorySearch(string.Empty);
        model.SetHistoryRange(HistoryRangePreset.Hour1);
        Scan("history-1h");
        model.SetHistoryRange(HistoryRangePreset.Day7);
        Scan("history-7d");
        model.SetHistoryRange(HistoryRangePreset.Hour24);
        if (model.HistoryFrames.Value.Count > 0)
        {
            model.ReplayHistoryAsync(model.HistoryFrames.Value[^1].TimestampUnixMs).GetAwaiter().GetResult();
            Scan("history-replay");
            model.CloseHistoryReplay();
            Scan("history-replay-closed");
        }

        model.PickPathAsync = _ => Task.FromResult<string?>(@"C:\Users\Demo\imported.wtrace");
        model.ImportHistoryAsync().GetAwaiter().GetResult();
        Scan("history-imported");
        model.ReturnToLiveHistoryAsync().GetAwaiter().GetResult();
        Scan("history-live-returned");
        model.RequestClearHistory();
        Scan("confirm-clear-history");
        model.CancelActionConfirm();
        model.RequestDeleteProcessHistory(first.Key, first.Name);
        Scan("confirm-delete-process-history");
        model.CancelActionConfirm();

        // Toasts with actions and warning/error history.
        model.ShowToast(
            @"已导出 .wtrace（默认脱敏）：C:\Users\Demo\AppData\Local\WinTask\exports\history.wtrace",
            NoticeKind.Success,
            new NoticeAction("打开所在文件夹", () => Task.CompletedTask));
        Scan("toast-export");
        model.DismissToast(model.Ui.Peek().Toast!.Id);
        model.ShowToast("规则已应用：匹配 3，成功 2，权限不足 1，失败 0", NoticeKind.Warning);
        Scan("toast-rules-warning");
        model.ShowToast("操作失败", NoticeKind.Error);
        Scan("toast-error");
        model.DismissToast(model.Ui.Peek().Toast!.Id);
        model.ShowToast("已加入观察列表：ZCode.exe（跨启动持续记录，容量有界）", NoticeKind.Success);
        Scan("toast-watch");
        model.DismissToast(model.Ui.Peek().Toast!.Id);

        // Rules settings: populated list, editor, save, apply, rollback confirm.
        model.OpenSettings("rules");
        Scan("settings-rules-populated");
        model.OpenRuleEditor();
        Scan("settings-rules-editor");
        model.SetRuleDraftName("Demo rule");
        model.SetRuleDraftPattern("demo.exe");
        model.SaveRuleDraftAsync().GetAwaiter().GetResult();
        Scan("settings-rules-saved");
        model.ApplyRulesAsync().GetAwaiter().GetResult();
        Scan("toast-rules-applied");
        model.DismissToast(model.Ui.Peek().Toast!.Id);
        model.RequestRollbackRules();
        Scan("confirm-rule-rollback");
        model.CancelActionConfirm();

        // Settings, legal, shortcuts, new task, classic menus.
        string[] categories = ["appearance", "process", "startup", "components", "refresh", "permission", "history", "cleanup", "alerts", "rules", "language", "update", "about"];
        model.OpenSettings(categories[0]);
        foreach (string category in categories)
        {
            model.SetSettingsCategory(category);
            Scan("settings-" + category);
        }

        model.SetSettingsCategory("cleanup");
        model.UpdateSettings(s => s.Cleanup.Trigger = CleanupTrigger.Periodic);
        Scan("settings-cleanup-periodic");
        model.UpdateSettings(s => s.Cleanup.Trigger = CleanupTrigger.OnStartup);
        model.RunCleanupNowAsync().GetAwaiter().GetResult();
        Scan("toast-cleanup");
        model.DismissToast(model.Ui.Peek().Toast!.Id);

        model.OpenLegalDocument(LegalDocumentKind.License);
        Scan("legal-license");
        model.CloseLegalDocument();
        model.OpenLegalDocument(LegalDocumentKind.ThirdParty);
        Scan("legal-third-party");
        model.CloseLegalDocument();
        model.CloseSettings();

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

        model.OpenShortcuts();
        Scan("shortcuts");
        model.CloseShortcuts();
        model.OpenNewTask();
        Scan("new-task");
        model.CloseNewTask();
        foreach (string menu in new[] { "file", "options", "view", "help" })
        {
            model.OpenClassicMenu(menu);
            Scan("classic-menu-" + menu);
            model.CloseMenus();
        }

        model.OpenSettings("about");
        model.CheckForUpdatesAsync().GetAwaiter().GetResult();
        Scan("about-update-available");
        model.CloseSettings();

        model.CheckForUpdatesOnStartupAsync().GetAwaiter().GetResult();
        host.RunStable();
        Scan("update-prompt-available");
        model.UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Downloading, UpdateProgressPercent = 50, UpdateStatus = "正在下载更新 50%" });
        Scan("update-prompt-downloading");
        model.UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Ready, UpdateProgressPercent = 100, UpdateStatus = "更新包 v0.2.0 已下载并通过 SHA-256 校验", UpdateIsSigned = false });
        Scan("update-prompt-ready");
        model.UpdateUi(s => s with { UpdatePhase = UpdateUiPhase.Failed, UpdateStatus = "更新下载失败，请稍后重试" });
        Scan("update-prompt-failed");
        model.CloseUpdatePrompt();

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
        if (text.Contains("企业微信会议助手", StringComparison.Ordinal)
            || text.Contains("修复高 DPI 缩放与排序问题", StringComparison.Ordinal))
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

    private static int CompareGolden(string generatedDir, string baselineDir, int maxDiffPixels, bool quiet = false)
    {
        void Report(string message)
        {
            if (!quiet)
            {
                Console.Error.WriteLine(message);
            }
        }

        if (!Directory.Exists(baselineDir))
        {
            Report("Golden baseline directory not found: " + Path.GetFullPath(baselineDir));
            return 2;
        }

        string[] files = Directory.GetFiles(baselineDir, "*.png");
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0)
        {
            Report("Golden baseline directory is empty (no PNG files): " + Path.GetFullPath(baselineDir));
            return 1;
        }

        var baselineNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++)
        {
            baselineNames.Add(Path.GetFileName(files[i]));
        }

        var generatedNames = new HashSet<string>(StringComparer.Ordinal);
        string[] generatedFiles = Directory.GetFiles(generatedDir, "*.png");
        for (int i = 0; i < generatedFiles.Length; i++)
        {
            string generatedName = Path.GetFileName(generatedFiles[i]);
            generatedNames.Add(generatedName);
            if (!baselineNames.Contains(generatedName))
            {
                Report("UNEXPECTED generated image (not in baseline): " + generatedName);
            }
        }

        int failed = 0;
        foreach (string baselinePath in files)
        {
            string name = Path.GetFileName(baselinePath);
            string generatedPath = Path.Combine(generatedDir, name);
            if (!File.Exists(generatedPath))
            {
                Report("MISSING generated image: " + name);
                failed++;
                continue;
            }

            (bool ok, string message) = ComparePng(baselinePath, generatedPath, maxDiffPixels);
            if (!ok)
            {
                Report("DIFF " + name + ": " + message);
                failed++;
            }
        }

        failed += generatedNames.Count(name => !baselineNames.Contains(name));
        if (failed > 0)
        {
            Report(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Golden check failed: {failed} mismatch(es) against {files.Length} baseline images (tolerance {maxDiffPixels} px)"));
            return 1;
        }

        Console.WriteLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Golden check passed: {files.Length} images match {Path.GetFullPath(baselineDir)} (tolerance {maxDiffPixels} px)"));
        return 0;
    }

    private static (bool Ok, string Message) ValidateImage(string path)
    {
        using Bitmap bitmap = PngCodec.Load(path);
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return (false, "image has zero dimensions");
        }

        byte[] row = new byte[bitmap.Width * 4];
        int firstColor = -1;
        bool hasOpaque = false;
        bool hasSecondColor = false;
        for (int y = 0; y < bitmap.Height && !hasSecondColor; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(bitmap.Address + y * bitmap.RowBytes, row, 0, row.Length);
            for (int x = 0; x < bitmap.Width; x++)
            {
                int index = x * 4;
                if (row[index + 3] == 0)
                {
                    continue;
                }

                hasOpaque = true;
                int color = row[index] | (row[index + 1] << 8) | (row[index + 2] << 16);
                if (firstColor < 0)
                {
                    firstColor = color;
                }
                else if (color != firstColor)
                {
                    hasSecondColor = true;
                    break;
                }
            }
        }

        if (!hasOpaque)
        {
            return (false, "image is fully transparent");
        }

        if (!hasSecondColor)
        {
            return (false, "image is a single flat color (blank/all-white render)");
        }

        return (true, string.Empty);
    }

    private static int RunSelfTest()
    {
        string root = Path.Combine(Path.GetTempPath(), "wintask-golden-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            string baseline = Path.Combine(root, "baseline");
            string generated = Path.Combine(root, "generated");
            Directory.CreateDirectory(baseline);
            Directory.CreateDirectory(generated);

            bool emptyFailed = CompareGolden(generated, baseline, 0, quiet: true) != 0;

            WritePatternPng(Path.Combine(baseline, "a.png"), 8, 8);
            WritePatternPng(Path.Combine(baseline, "b.png"), 8, 8);
            WritePatternPng(Path.Combine(generated, "a.png"), 8, 8);
            bool missingFailed = CompareGolden(generated, baseline, 0, quiet: true) != 0;

            WritePatternPng(Path.Combine(generated, "b.png"), 8, 8);
            WritePatternPng(Path.Combine(generated, "extra.png"), 8, 8);
            bool extraFailed = CompareGolden(generated, baseline, 0, quiet: true) != 0;

            File.Delete(Path.Combine(generated, "extra.png"));
            WriteSolidPng(Path.Combine(generated, "a.png"), 8, 8, 255, 255, 255, 255);
            bool singleColorFailed = CompareGolden(generated, baseline, 0, quiet: true) != 0;

            WriteSolidPng(Path.Combine(generated, "a.png"), 8, 8, 0, 0, 0, 0);
            bool transparentFailed = CompareGolden(generated, baseline, 0, quiet: true) != 0;

            WritePatternPng(Path.Combine(generated, "a.png"), 8, 8);
            bool validPassed = CompareGolden(generated, baseline, 0, quiet: true) == 0;

            bool allOk = emptyFailed && missingFailed && extraFailed && singleColorFailed && transparentFailed && validPassed;
            Console.WriteLine(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Golden self-test: empty={emptyFailed} missing={missingFailed} extra={extraFailed} singleColor={singleColorFailed} transparent={transparentFailed} valid={validPassed}"));
            return allOk ? 0 : 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private static void WriteSolidPng(string path, int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = a;
        }

        using Bitmap bitmap = Bitmap.FromRgbaUnpremultiplied(pixels, PixelSize.FromSize(new Size(width, height), 1f), PixelFormat.Rgba8888);
        PngCodec.Save(bitmap, path);
    }

    private static void WritePatternPng(string path, int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = (y * width + x) * 4;
                bool left = x < width / 2;
                pixels[index] = (byte)(left ? 32 : 220);
                pixels[index + 1] = (byte)(left ? 64 : 120);
                pixels[index + 2] = (byte)(left ? 180 : 40);
                pixels[index + 3] = 255;
            }
        }

        using Bitmap bitmap = Bitmap.FromRgbaUnpremultiplied(pixels, PixelSize.FromSize(new Size(width, height), 1f), PixelFormat.Rgba8888);
        PngCodec.Save(bitmap, path);
    }

    private static (bool Ok, string Message) ComparePng(string expectedPath, string actualPath, int maxDiffPixels)
    {
        (bool expectedValid, string expectedMessage) = ValidateImage(expectedPath);
        if (!expectedValid)
        {
            return (false, "invalid baseline image: " + expectedMessage);
        }

        (bool actualValid, string actualMessage) = ValidateImage(actualPath);
        if (!actualValid)
        {
            return (false, "invalid generated image: " + actualMessage);
        }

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
        Action<AppModel>? setup = null,
        Action<OffscreenHost>? hover = null)
    {
        var settings = new AppSettings();
        settings.Language.Preference = s_defaultLanguage;
        configure?.Invoke(settings);
        var page = new ShellPage { Runtime = runtime, Settings = settings, AutoRefresh = false };
        var host = new OffscreenHost(page, textEngine, width, height, scale);
        page.RefreshNow();
        host.RunStable();
        setup?.Invoke(page.Model!);
        host.RunStable();
        hover?.Invoke(host);
        host.Capture(Path.Combine(outDir, fileName));
        Console.WriteLine("Captured " + fileName);
    }

    private static AppRuntime CreateRuntime(
        ManualTimeProvider time,
        IHistoryService? history = null,
        Func<string, ValueTask<Result<IHistoryService>>>? openHistoryCopy = null,
        IRuleService? rules = null,
        IDiagnosisService? diagnosis = null,
        ISignatureService? signatures = null,
        IWaitChainProbe? waitChain = null,
        IProcessDiagnosticsService? processDiagnostics = null,
        IStartupImpactService? startupImpact = null)
    {
        var store = new SnapshotStore();
        var source = new SyntheticProcessSource(time);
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
            TimeProvider = time,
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
            History = history,
            OpenHistoryCopy = openHistoryCopy,
            Rules = rules,
            Diagnosis = diagnosis,
            Signatures = signatures,
            WaitChain = waitChain,
            ProcessDiagnostics = processDiagnostics,
            StartupImpact = startupImpact,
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

    private static GoldenHistoryService BuildGoldenHistory(ManualTimeProvider time, bool imported = false)
    {
        long now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var history = new GoldenHistoryService();
        int frames = imported ? 24 : 60;
        for (int i = 0; i < frames; i++)
        {
            long ts = now - (frames - 1 - i) * 5000L;
            double wave = Math.Sin(i / 6.0);
            double cpu = Math.Clamp(42 + 16 * wave + (i == frames - 12 ? 34 : 0), 2, 98);
            double memory = Math.Clamp(58 + 8 * Math.Sin(i / 11.0), 10, 96);
            double disk = Math.Clamp(22 + 14 * Math.Cos(i / 7.0), 0, 100);
            double gpu = Math.Clamp(30 + 18 * Math.Sin(i / 5.0), 0, 100);
            history.Frames.Add(new HistoryFramePoint(
                ts,
                cpu,
                memory,
                6L * 1024 * 1024 * 1024,
                16L * 1024 * 1024 * 1024,
                disk,
                12.5,
                0.8,
                1_200_000 + i * 1000,
                800_000 + i * 700,
                gpu,
                78 - i * 0.02,
                i == 0 ? 1 : 0));
        }

        var keyA = new ProcessKey(1000, 133_000_000_000_000_000L);
        var keyB = new ProcessKey(1004, 133_000_000_000_000_000L);
        var keyC = new ProcessKey(1008, 133_000_000_000_000_000L);
        history.Processes.Add(new HistoryProcessAggregate(keyA, "ZCode.exe", 24.6, 62.1, 420_000_000, 860_000_000, 2_400_000, 5_200_000, 4.2, 120, now - 300_000, now, 12.0, 34.0));
        history.Processes.Add(new HistoryProcessAggregate(keyB, "Code.exe", 8.4, 24.3, 180_000_000, 240_000_000, 640_000, 1_300_000, 1.1, 96, now - 300_000, now, 7.0, 10.0));
        history.Processes.Add(new HistoryProcessAggregate(keyC, "msedge.exe", 4.8, 18.7, 260_000_000, 512_000_000, 320_000, 900_000, 0.6, 88, now - 300_000, now, 5.0, 4.0));
        history.Events.Add(new HistoryEvent(now - 60_000, HistoryEventKind.CpuHigh, HistoryEventSeverity.Warning, "CPU 持续偏高", "CPU 连续 5 秒高于 85%，峰值 92.0%", 92.0, keyA, "ZCode.exe", 1));
        history.Events.Add(new HistoryEvent(now - 120_000, HistoryEventKind.MemoryPressure, HistoryEventSeverity.Critical, "内存压力持续偏高", "内存使用率持续 10 秒高于 90%，峰值 94.0%", 94.0, keyB, "Code.exe", 2));
        history.Watched.Add(new HistoryWatchEntry(keyA, "ZCode.exe", now - 3_600_000));
        history.Status = new HistoryStatus(
            true,
            imported ? @"C:\Users\Demo\imported.wtrace\history.sqlite" : @"C:\Users\Demo\AppData\Local\WinTask\history\history.sqlite",
            imported ? 4_800_000 : 25_600_000,
            history.Frames[0].TimestampUnixMs,
            history.Frames[^1].TimestampUnixMs,
            7,
            2L * 1024 * 1024 * 1024,
            history.Frames.Count,
            480,
            history.Events.Count,
            12,
            imported ? 0 : 2,
            null,
            PartialData: !imported,
            MinuteAggregation: true);
        return history;
    }

    private sealed class GoldenHistoryService : IHistoryService
    {
        public bool IsEnabled => true;

        public IHistoryStore? Store => null;

        public List<HistoryFramePoint> Frames { get; } = [];

        public List<HistoryProcessAggregate> Processes { get; } = [];

        public List<HistoryEvent> Events { get; } = [];

        public List<HistoryWatchEntry> Watched { get; } = [];

        public HistoryStatus Status { get; set; } = HistoryStatus.Empty(true);

        public IReadOnlyList<HistoryWatchEntry> WatchedProcesses => Watched;

        public ValueTask<HistoryStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Status);

        public ValueTask<Result<IReadOnlyList<HistoryFramePoint>>> QueryFramesAsync(HistoryFrameQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryFramePoint>>.Success(Frames.ToArray()));

        public ValueTask<Result<IReadOnlyList<HistoryProcessAggregate>>> QueryProcessesAsync(HistoryProcessQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessAggregate>>.Success(Processes.Take(query.Limit).ToArray()));

        public ValueTask<Result<IReadOnlyList<HistoryProcessSample>>> QueryProcessSamplesAsync(HistoryProcessSamplesQuery query, CancellationToken cancellationToken = default)
        {
            string name = Processes.FirstOrDefault(p => p.Key == query.Key)?.Name ?? "ZCode.exe";
            return ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessSample>>.Success(
            [
                new HistoryProcessSample(query.FromUnixMs, query.Key, name, 12.5, 420_000_000, 2_000_000, 4.0, 3.0, ProcessPowerLevel.Medium),
                new HistoryProcessSample(query.ToUnixMs - 1000, query.Key, name, 24.8, 460_000_000, 2_600_000, 5.0, 4.0, ProcessPowerLevel.Medium),
            ]));
        }

        public ValueTask<Result<IReadOnlyList<HistoryProcessLifecycle>>> QueryLifecycleAsync(HistoryLifecycleQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryProcessLifecycle>>.Success(Array.Empty<HistoryProcessLifecycle>()));

        public ValueTask<Result<IReadOnlyList<HistoryEvent>>> QueryEventsAsync(HistoryEventQuery query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<HistoryEvent>>.Success(Events.ToArray()));

        public IReadOnlyList<HistoryFramePoint> QueryHotFrames(long fromUnixMs, long toUnixMs) => Frames;

        public IReadOnlyList<HistoryProcessAggregate> QueryHotProcesses(long fromUnixMs, long toUnixMs, int limit) => Processes.Take(limit).ToArray();

        public ValueTask<Result<bool>> WatchProcessAsync(ProcessKey key, string name, CancellationToken cancellationToken = default)
        {
            if (!Watched.Any(w => w.Key == key))
            {
                Watched.Add(new HistoryWatchEntry(key, name, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }

            return ValueTask.FromResult(Result<bool>.Success(true));
        }

        public ValueTask<bool> UnwatchProcessAsync(ProcessKey key, CancellationToken cancellationToken = default)
        {
            int removed = Watched.RemoveAll(w => w.Key == key);
            return ValueTask.FromResult(removed > 0);
        }

        public ValueTask<Result<HistoryRetentionResult>> RunRetentionAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HistoryRetentionResult>.Success(new HistoryRetentionResult(1, 2, 0, 0, 0, 0, 1024, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())));

        public ValueTask<Result<HistoryDeleteResult>> DeleteAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HistoryDeleteResult>.Success(new HistoryDeleteResult(2, 2, 1, 1)));

        public ValueTask<Result<int>> DeleteProcessAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<int>.Success(3));

        public ValueTask<Result<HistoryExportResult>> ExportWtTraceAsync(HistoryExportRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HistoryExportResult>.Success(new HistoryExportResult(true, request.OutputPath, 1024, "abc", null)));

        public ValueTask<Result<HistoryImportResult>> ImportWtTraceAsync(HistoryImportRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<HistoryImportResult>.Success(new HistoryImportResult(true, @"C:\Users\Demo\imported.wtrace", 2, 3, 1, "1", null)));
    }

    private sealed class GoldenDiagnosisService : IDiagnosisService
    {
        public ValueTask<DiagnosisReport> AnalyzeAsync(ProcessKey? focusProcess = null, CancellationToken cancellationToken = default)
        {
            var key = new ProcessKey(1000, 133_000_000_000_000_000L);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var diagnoses = new List<Diagnosis>
            {
                new(
                    "cpu.saturation",
                    "1.0",
                    "CPU 高负载",
                    "CPU 持续处于高负载（96.0%），最近历史中有 5 个采样高于 85%。",
                    DiagnosisSeverity.Critical,
                    0.92,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("总 CPU 利用率", "96.0%", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu),
                        new DiagnosisEvidence("满载逻辑处理器", "6 个", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu),
                        new DiagnosisEvidence("Top CPU 进程", "ZCode.exe · 75.0%", DiagnosisEvidenceKind.Process, key, "ZCode.exe"),
                    ],
                    [
                        new SuggestedAction("查看 ZCode.exe", DiagnosisActionKind.OpenProcess, key, Description: "跳转到进程页并打开详情", RequiresConfirmation: false),
                        new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对每个逻辑处理器的负载", RequiresConfirmation: false),
                        new SuggestedAction("回放该时刻", DiagnosisActionKind.OpenHistoryMoment, TimestampUnixMs: now, Description: "在历史页回放当前时刻", RequiresConfirmation: false),
                    ],
                    "ZCode.exe 占当前进程 CPU 合计的 75%，是主要贡献者。"),
                new(
                    "memory.pressure",
                    "1.0",
                    "内存压力",
                    "物理内存压力偏高，可用内存或提交空间紧张；系统可能开始压缩内存或使用页面文件。",
                    DiagnosisSeverity.Warning,
                    0.8,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("物理内存使用率", "94.0%", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Memory),
                        new DiagnosisEvidence("可用物理内存", "1.0 GB", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Memory),
                        new DiagnosisEvidence("Top 私有工作集进程", "ZCode.exe · 860.0 MB", DiagnosisEvidenceKind.Process, key, "ZCode.exe"),
                    ],
                    [
                        new SuggestedAction("查看 ZCode.exe", DiagnosisActionKind.OpenProcess, key, Description: "检查该进程的内存占用", RequiresConfirmation: false),
                        new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "确认可用内存与提交内存", RequiresConfirmation: false),
                    ],
                    "内存使用率按“物理总量 − 可用”计算，不把缓存当作已用；如需确认是否出现硬缺页或频繁换页，请结合内存详情判断。"),
                new(
                    "disk.slow",
                    "1.0",
                    "磁盘响应慢",
                    "磁盘 磁盘 0 响应变慢：平均响应 58.0 ms，活动时间 96.0%，队列 4.2。活动时间高不等于已跑满接口带宽。",
                    DiagnosisSeverity.Warning,
                    0.78,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("平均响应", "58.0 ms", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk),
                        new DiagnosisEvidence("活动时间 / 队列", "96.0% / 4.2", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk),
                        new DiagnosisEvidence("吞吐", "12.0 MB/s", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk),
                    ],
                    [
                        new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对磁盘延迟与吞吐", RequiresConfirmation: false),
                    ],
                    "延迟升高且队列积压通常意味着磁盘或存储路径繁忙；请结合吞吐判断，而不是只把 100% 活动时间当作满速。 当前 Top 为 System，可能主要是文件系统元数据 I/O 或分页，应单独核查。"),
                new(
                    "gpu.bottleneck",
                    "1.0",
                    "GPU 瓶颈",
                    "GPU 持续繁忙（96.0%），最忙引擎为 3D（计算）。",
                    DiagnosisSeverity.Critical,
                    0.75,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("GPU 适配器", "GPU", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Gpu),
                        new DiagnosisEvidence("GPU 利用率 / 最忙引擎", "96.0% · 3D（计算）", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Gpu),
                        new DiagnosisEvidence("专用显存", "6.0 GB / 8.0 GB", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Gpu),
                    ],
                    [
                        new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对 GPU 引擎表与显存", RequiresConfirmation: false),
                    ],
                    "GPU 利用率取最忙引擎并显示引擎名；NPU 不可用或系统未提供时显示 N/A。"),
                new(
                    "app.hang",
                    "1.0",
                    "应用挂起或等待链阻塞",
                    "ZCode.exe 的等待链被阻塞：ZCode.exe → ZCode.exe",
                    DiagnosisSeverity.Warning,
                    0.82,
                    DiagnosisStatus.Partial,
                    [
                        new DiagnosisEvidence("等待链 #1 线程", "ZCode.exe", DiagnosisEvidenceKind.WaitChain),
                        new DiagnosisEvidence("等待链 #2 互斥体", "ZCode.exe · Mutex（死锁）", DiagnosisEvidenceKind.WaitChain),
                    ],
                    [
                        new SuggestedAction("查看等待链", DiagnosisActionKind.ShowWaitChain, key, Description: "在进程详情中展开等待链", RequiresConfirmation: false),
                    ],
                    "等待链遍历只返回了部分结果（权限不足或超时），请以详情中的提示为准。"),
                new(
                    "leak.detector",
                    "1.0",
                    "疑似资源泄漏：句柄持续增长",
                    "ZCode.exe 在样本窗口内持续增长，超过阈值；正常高峰也可能触发提示，可忽略或恢复。",
                    DiagnosisSeverity.Warning,
                    0.65,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("泄漏提示", "句柄数在 30 个采样内增长 1200，当前 3319", DiagnosisEvidenceKind.Process, key, "ZCode.exe"),
                        new DiagnosisEvidence("增长 / 阈值", "1200 / 500", DiagnosisEvidenceKind.Metric),
                    ],
                    [
                        new SuggestedAction("查看 ZCode.exe", DiagnosisActionKind.OpenProcess, key, RequiresConfirmation: false),
                    ],
                    "泄漏提示基于有界样本窗口的相对增长，不是结论；可在提醒设置中关闭。"),
                new(
                    "network.bandwidth",
                    "1.0",
                    "网络带宽接近上限",
                    "适配器 Ethernet 吞吐约为链路速率的 88%。",
                    DiagnosisSeverity.Warning,
                    0.7,
                    DiagnosisStatus.Available,
                    [
                        new DiagnosisEvidence("网络适配器", "Ethernet · 链路 125.0 MB/s", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Network),
                        new DiagnosisEvidence("当前吞吐", "880.00 Mbps", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Network),
                        new DiagnosisEvidence("Top 网络进程", "ZCode.exe · 5.20 Mbps", DiagnosisEvidenceKind.Process, key, "ZCode.exe"),
                    ],
                    [
                        new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, RequiresConfirmation: false),
                        new SuggestedAction("查看 ZCode.exe", DiagnosisActionKind.OpenProcess, key, RequiresConfirmation: false),
                    ],
                    "逐进程网络来自 ETW 按 PID 归属；无法归属的流量不计入具体进程。"),
            };
            return ValueTask.FromResult(new DiagnosisReport(diagnoses, true, 4.2, now));
        }
    }

    private sealed class GoldenRuleService : IRuleService
    {
        private readonly List<ProcessRule> _rules =
        [
            new("rule-1", "Developer priority", RuleMatchKind.Name, "ZCode.exe", RuleActionKind.Priority, ProcessPriorityLevel.BelowNormal, true, true, 1_700_000_000_000),
            new("rule-2", "Tool efficiency", RuleMatchKind.Path, @"C:\Program Files\ZCode\*", RuleActionKind.EfficiencyMode, ProcessPriorityLevel.Normal, true, true, 1_700_000_000_000),
        ];

        public IReadOnlyList<ProcessRule> Rules => _rules;

        public ValueTask<Result<IReadOnlyList<ProcessRule>>> LoadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<ProcessRule>>.Success(_rules.ToArray()));

        public ValueTask<Result<ProcessRule>> UpsertAsync(ProcessRule rule, CancellationToken cancellationToken = default)
        {
            int index = _rules.FindIndex(r => r.Id == rule.Id);
            if (index >= 0)
            {
                _rules[index] = rule;
            }
            else
            {
                _rules.Add(rule);
            }

            return ValueTask.FromResult(Result<ProcessRule>.Success(rule));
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
            ValueTask.FromResult(Result<IReadOnlyList<ProcessRule>>.Success(_rules.ToArray()));

        public ValueTask<RuleRunSummary> ApplyToCurrentAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new RuleRunSummary(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 3, 2, 1, 0, null));

        public ValueTask<RuleRunSummary> ApplyAtStartupAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new RuleRunSummary(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 2, 1, 1, 0, null));

        public ValueTask<Result<int>> RollbackLastAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<int>.Success(2));
    }

    private sealed class GoldenSignatureService : ISignatureService
    {
        public ValueTask<Result<SignatureInfo>> GetAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<SignatureInfo>.Success(new SignatureInfo(key, @"C:\Program Files\ZCode\ZCode.exe", true, true, "Contoso Ltd.", new string('a', 64), null, true, "Trusted signature")));
    }

    private sealed class GoldenWaitChainProbe : IWaitChainProbe
    {
        public ValueTask<Result<WaitChainResult>> QueryAsync(ProcessKey key, uint threadId = 0, CancellationToken cancellationToken = default)
        {
            var nodes = new List<WaitChainNode>
            {
                new(0, WaitChainNodeKind.Thread, key.Pid, 42, "ZCode.exe"),
                new(1, WaitChainNodeKind.Process, key.Pid, 0, "ZCode.exe"),
                new(2, WaitChainNodeKind.Mutex, key.Pid, 0, "ZCode.exe", "DemoMutex", IsDeadlock: true, IsBlocked: true, StatusText: "阻塞"),
                new(3, WaitChainNodeKind.CriticalSection, key.Pid, 0, "ZCode.exe", null, IsDeadlock: false, IsBlocked: true, StatusText: "已拥有"),
                new(4, WaitChainNodeKind.Event, key.Pid, 0, "ZCode.exe"),
                new(5, WaitChainNodeKind.Semaphore, key.Pid, 0, "ZCode.exe"),
                new(6, WaitChainNodeKind.Unknown, key.Pid, 0, "ZCode.exe"),
            };
            return ValueTask.FromResult(Result<WaitChainResult>.Success(new WaitChainResult(key, 42, nodes, false, true)));
        }
    }

    private sealed class GoldenProcessDiagnosticsService : IProcessDiagnosticsService
    {
        public ValueTask<Result<ProcessDumpResult>> CreateDumpAsync(ProcessDumpRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<ProcessDumpResult>.Success(new ProcessDumpResult(true, request.OutputPath, 4096, null, null)));

        public ValueTask<Result<UacVirtualizationInfo>> QueryVirtualizationAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<UacVirtualizationInfo>.Success(new UacVirtualizationInfo(key, true, true)));

        public ValueTask<CommandOutcome> SetVirtualizationAsync(ProcessKey key, bool enabled, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(CommandOutcome.Ok(enabled ? "已启用 UAC 文件虚拟化" : "已关闭 UAC 文件虚拟化"));
    }

    private sealed class GoldenStartupImpactService : IStartupImpactService
    {
        public ValueTask<Result<IReadOnlyList<StartupImpact>>> AnalyzeAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Result<IReadOnlyList<StartupImpact>>.Success(new List<StartupImpact>
            {
                new("1", StartupImpactLevel.High, 24.0, 55.0, null, 620_000_000, 18, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "登录后 0–120 秒：平均 CPU 24.0%，峰值 55.0%，内存峰值 620.0 MB，18 个样本"),
                new("2", StartupImpactLevel.Unknown, Evidence: "暂无登录时间线数据，显示 N/A"),
            }));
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
        private readonly ManualUIClock _clock = new();
        private readonly UIRoot _root;

        public OffscreenHost(ShellPage page, TextEngine textEngine, int width, int height, float scale)
        {
            _pipeline = new RenderPipeline(textEngine);
            _pipeline.SetViewport(new Size(width, height), scale);
            _root = new UIRoot { Pipeline = _pipeline, Clock = _clock };
            _root.Mount(page);
            RunStable();
        }

        public void WaitForHover()
        {
            for (int elapsed = 0; elapsed < 400; elapsed += 16)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(16));
                RunStable();
            }
        }

        public void Settle()
        {
            for (int elapsed = 0; elapsed < 240; elapsed += 16)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(16));
                RunStable();
            }
        }

        public Element RootElement => _root.RootElement;

        public void SetViewport(int width, int height)
        {
            _pipeline.SetViewport(new Size(width, height), 1f);
            RunStable();
        }

        public void ScrollClassToTop(string scrollClassName, string targetClassName)
        {
            Element? scroll = FindClass(RootElement, scrollClassName);
            Element? target = FindClass(RootElement, targetClassName);
            if (scroll is null || target is null)
            {
                return;
            }

            RunStable();
            double delta = target.GetBoundingClientRect().Top - scroll.GetBoundingClientRect().Top - 10d;
            double offset = Math.Clamp(scroll.ScrollController.OffsetY + delta, 0d, scroll.ScrollController.MaxOffset.Y);
            scroll.ScrollController.JumpTo(0, offset);
            RunStable();
        }

        public void RunStable()
        {
            for (int i = 0; i < 20 && _root.NeedsFrame; i++)
            {
                _root.RunFrame();
            }
        }

        public void PointerAt(double x, double y)
        {
            var raw = new RawPointerEvent(
                RawPointerEventType.Move,
                PointerType.Mouse,
                1,
                new Point((float)x, (float)y),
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

        public void HoverProcessRow(int rowIndex, int rowHeight = 32)
        {
            Element? scroll = FindClass(RootElement, "wt-pt-scroll");
            if (scroll is null)
            {
                return;
            }

            Rect rect = scroll.GetBoundingClientRect();
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            PointerAt(rect.Left + 160, rect.Top + rowIndex * rowHeight + (rowHeight * 0.5));
            WaitForHover();
        }

        public void HoverNthClass(string className, int index)
        {
            var matches = new List<Element>();
            CollectClass(RootElement, className, matches);
            if (index < 0 || index >= matches.Count)
            {
                return;
            }

            Rect rect = matches[index].GetBoundingClientRect();
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            PointerAt(rect.Left + Math.Min(220, rect.Width * 0.4), rect.Top + (rect.Height * 0.5));
            WaitForHover();
        }

        private static void CollectClass(Element root, string className, List<Element> matches)
        {
            if (root.HasClass(className))
            {
                matches.Add(root);
            }

            for (int i = 0; i < root.Children.Count; i++)
            {
                CollectClass(root.Children[i], className, matches);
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
        private readonly TimeProvider _time;

        public SyntheticProcessSource(TimeProvider time) => _time = time;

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
            public bool Is32Bit;
        }

        private static readonly ProcDef[] s_defs =
        [
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.068, MemoryMb = 860, DiskMBps = 8.6, VisibleWindow = true, Threads = 42, Is32Bit = true },
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.031, MemoryMb = 310, DiskMBps = 3.2, Threads = 28 },
            new() { Name = "ZCode.exe", Path = @"C:\Program Files\ZCode\ZCode.exe", Group = "ZCode", CpuWeight = 0.016, MemoryMb = 128, DiskMBps = 1.4, Threads = 22 },
            new() { Name = "Code.exe", Path = @"C:\Program Files\Microsoft VS Code\Code.exe", Group = "Code", CpuWeight = 0.028, MemoryMb = 240, DiskMBps = 1.8, VisibleWindow = true, Threads = 31 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.034, MemoryMb = 512, DiskMBps = 2.6, VisibleWindow = true, Threads = 38 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.012, MemoryMb = 168, DiskMBps = 0.6, Threads = 18 },
            new() { Name = "msedge.exe", Path = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Group = "Edge", CpuWeight = 0.008, MemoryMb = 96, DiskMBps = 0.3, Threads = 14 },
            new() { Name = "explorer.exe", Path = @"C:\Windows\explorer.exe", Group = "Explorer", CpuWeight = 0.007, MemoryMb = 92, DiskMBps = 0.4, VisibleWindow = true, Threads = 46 },
            new() { Name = "WeChat.exe", Path = @"C:\Program Files\Tencent\WeChat\WeChat.exe", Group = "WeChat", CpuWeight = 0.014, MemoryMb = 318, DiskMBps = 0.8, VisibleWindow = true, Threads = 32, Is32Bit = true },
            new() { Name = "WindowsTerminal.exe", Path = @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe", Group = "Terminal", CpuWeight = 0.011, MemoryMb = 124, DiskMBps = 0.2, VisibleWindow = true, Threads = 26 },
            new() { Name = "powershell.exe", Path = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Group = "PowerShell", CpuWeight = 0.018, MemoryMb = 72, DiskMBps = 0.6, Threads = 16 },
            new() { Name = "powershell.exe", Path = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Group = "PowerShell", CpuWeight = 0.004, MemoryMb = 48, DiskMBps = 0.2, Threads = 12 },
            new() { Name = "notepad.exe", Path = @"C:\Windows\System32\notepad.exe", Group = "Notepad", CpuWeight = 0.002, MemoryMb = 24, DiskMBps = 0.1, VisibleWindow = true, Threads = 8 },
            new() { Name = "steam.exe", Path = @"C:\Program Files (x86)\Steam\steam.exe", Group = "Steam", CpuWeight = 0.006, MemoryMb = 186, DiskMBps = 0.5, Threads = 44, Is32Bit = true },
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
            long ts = _time.GetUtcNow().ToUnixTimeMilliseconds();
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
                    cycles,
                    Is32Bit: def.Is32Bit);
            }

            double[] coreValues = new double[logical];
            double[] coreFreqs = new double[logical];
            double totalCore = 0;
            for (int c = 0; c < logical; c++)
            {
                double core = 18 + (c % 2 == 0 ? 9 : -4) * Math.Sin((t + c * 1.3) / 6.0) + (c == 2 ? 14 * Math.Sin(t / 3.1) : 0);
                coreValues[c] = Math.Clamp(core, 1, 96);
                coreFreqs[c] = Math.Round(3750 + c * 55 + 220 * Math.Sin((t + c * 1.1) / 5.0), 0);
                totalCore += coreValues[c];
            }

            long totalMemory = 16L * 1024 * 1024 * 1024;
            double usedMemory = 7.3 + 0.45 * Math.Sin(t / 8.0);
            long usedBytes = (long)(usedMemory * 1024 * 1024 * 1024);
            long availableBytes = totalMemory - usedBytes;
            long modifiedBytes = (long)(0.24 * 1024 * 1024 * 1024);
            long standbyBytes = (long)(availableBytes * 0.76);
            long freeBytes = availableBytes - standbyBytes;
            var cpu = new CpuSystemMetrics
            {
                LogicalProcessorCount = logical,
                PhysicalCoreCount = 8,
                TotalPercent = MetricValue<double>.Valid(Math.Round(totalCore / logical, 1), MetricSource.NtSnapshot, ts),
                KernelPercent = MetricValue<double>.Valid(4.2, MetricSource.NtSnapshot, ts),
                UserPercent = MetricValue<double>.Valid(Math.Round(totalCore / logical - 4.2, 1), MetricSource.NtSnapshot, ts),
                Cores = [new CpuCoreSample(0, coreValues[0], coreFreqs[0]), new CpuCoreSample(1, coreValues[1], coreFreqs[1]), new CpuCoreSample(2, coreValues[2], coreFreqs[2]), new CpuCoreSample(3, coreValues[3], coreFreqs[3]), new CpuCoreSample(4, coreValues[4], coreFreqs[4]), new CpuCoreSample(5, coreValues[5], coreFreqs[5]), new CpuCoreSample(6, coreValues[6], coreFreqs[6]), new CpuCoreSample(7, coreValues[7], coreFreqs[7])],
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
                ModifiedBytes = MetricValue<long>.Valid(modifiedBytes, MetricSource.Win32, ts),
                StandbyBytes = MetricValue<long>.Valid(standbyBytes, MetricSource.Win32, ts),
                FreeBytes = MetricValue<long>.Valid(freeBytes, MetricSource.Win32, ts),
                CommitTotalBytes = MetricValue<long>.Valid((long)(8.6 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                CommitLimitBytes = MetricValue<long>.Valid((long)(24.0 * 1024 * 1024 * 1024), MetricSource.Win32, ts),
                CachedBytes = MetricValue<long>.Valid(modifiedBytes + standbyBytes, MetricSource.Win32, ts),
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
                        new GpuEngineSample("Compute 0", Math.Round(4.1 + 1.8 * Math.Sin(t / 4.2), 1)),
                        new GpuEngineSample("Timer 0", 0),
                        new GpuEngineSample("Security 1", Math.Round(0.6 + 0.3 * Math.Sin(t / 5.0), 1)),
                        new GpuEngineSample("High Priority Compute", Math.Round(1.4 + 0.7 * Math.Sin(t / 2.6), 1)),
                        new GpuEngineSample("Video Decode 1", Math.Round(0.8 + 0.5 * Math.Sin(t / 4.0), 1)),
                        new GpuEngineSample("Video Encode", Math.Round(0.5 + 0.4 * Math.Sin(t / 3.4), 1)),
                    ],
                    DedicatedMemoryUsedBytes = MetricValue<double>.Valid((long)(2.35 * 1024 * 1024 * 1024 + 96 * 1024 * 1024 * Math.Sin(t / 6.0)), MetricSource.Pdh),
                    SharedMemoryUsedBytes = MetricValue<double>.Valid((long)(420 * 1024 * 1024), MetricSource.Pdh),
                    TemperatureCelsius = MetricValue<double>.Valid(68.5, MetricSource.D3dkmt),
                    CoreClockMhz = MetricValue<double>.Valid(2475, MetricSource.D3dkmt),
                    MemoryClockMhz = MetricValue<double>.Valid(10501, MetricSource.D3dkmt),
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
                Gpus =
                [
                    new GpuHardwareInfo
                    {
                        Index = 0,
                        Name = "NVIDIA GeForce RTX 4070 SUPER",
                        DedicatedMemoryBytes = 12L * 1024 * 1024 * 1024,
                        SharedMemoryBytes = 16L * 1024 * 1024 * 1024,
                        DriverVersion = "31.0.15.5222",
                        DriverDate = "2026-11-28",
                        DirectXVersion = "12 (FL 12.1)",
                        PciBus = 1,
                        PciDevice = 0,
                        PciFunction = 0,
                        HardwareReservedBytes = 256L * 1024 * 1024,
                    },
                ],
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
