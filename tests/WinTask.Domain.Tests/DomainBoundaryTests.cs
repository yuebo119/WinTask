using System.Globalization;
using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class DomainBoundaryTests
{
    [Test]
    public async Task Cpu_utility_missing_current_cpu_time_is_unavailable_not_zero()
    {
        MetricValue<double> value = MetricFormulas.CpuUtilityApprox(
            previousCycleTime: null,
            currentCycleTime: null,
            previousCpuTime100ns: 1000,
            currentCpuTime100ns: null,
            deltaWallSeconds: 1,
            logicalProcessors: 4,
            baseFrequencyHz: 3_000_000_000,
            currentFrequencyHz: 3_200_000_000);
        await Assert.That(value.HasValue).IsFalse();
    }

    [Test]
    public async Task Memory_used_percent_clamps_available_above_total_and_rejects_non_finite()
    {
        var over = new MemorySystemMetrics
        {
            TotalBytes = MetricValue<long>.Valid(1000),
            AvailableBytes = MetricValue<long>.Valid(1500),
        };
        await Assert.That(over.UsedPercent).IsEqualTo(0d);

        var normal = new MemorySystemMetrics
        {
            TotalBytes = MetricValue<long>.Valid(1000),
            AvailableBytes = MetricValue<long>.Valid(250),
        };
        await Assert.That(normal.UsedPercent).IsEqualTo(75d);

        var missing = new MemorySystemMetrics
        {
            TotalBytes = MetricValue<long>.Valid(1000),
            AvailableBytes = MetricValue<long>.Unavailable(),
        };
        await Assert.That(missing.UsedPercent).IsNull();
    }

    [Test]
    public async Task Formatting_promotes_units_after_rounding_and_clamps_negative_rates()
    {
        await Assert.That(MetricFormatter.FormatBytes(1048575d, CultureInfo.InvariantCulture)).IsEqualTo("1.0 MB");
        await Assert.That(MetricFormatter.FormatBytesPerSecond(1048575d, CultureInfo.InvariantCulture)).IsEqualTo("1.0 MB/s");
        await Assert.That(MetricFormatter.FormatNetworkByteRate(7.9996d, CultureInfo.InvariantCulture)).IsEqualTo("1.0 MB/s");
        await Assert.That(MetricFormatter.FormatNetworkRate(-5d, CultureInfo.InvariantCulture)).IsEqualTo("0.0 Kbps");
        await Assert.That(MetricFormatter.FormatNetworkKbpsDetailed(-5d, CultureInfo.InvariantCulture)).IsEqualTo("0.0 KB/s");
    }

    [Test]
    public async Task Redaction_handles_url_without_path_quoted_options_dash_values_and_quoted_connection_strings()
    {
        await Assert.That(SensitiveDataRedactor.RedactCommandLine("app --url https://user:pass@host"))
            .IsEqualTo("app --url https://user:***@host");
        await Assert.That(SensitiveDataRedactor.RedactCommandLine("app \"--password=secret\" next"))
            .IsEqualTo("app \"--password=***\" next");
        await Assert.That(SensitiveDataRedactor.RedactCommandLine("app --token -secret"))
            .IsEqualTo("app --token ***");
        await Assert.That(SensitiveDataRedactor.RedactCommandLine("app Server=x;Password=\"a;b\";User=y"))
            .IsEqualTo("app Server=x;Password=***;User=y");
    }

    [Test]
    public async Task Settings_normalize_sanitizes_damaged_enums_columns_window_and_lists()
    {
        var settings = new AppSettings
        {
            Appearance = new AppearanceSettings { Theme = (AppTheme)99, Density = (RowDensity)1, Accent = (AccentColor)99 },
            Startup = new StartupSettings { DefaultPage = (AppPage)99, CloseBehavior = (CloseBehavior)99 },
            Language = new LanguageSettings { Preference = (LanguagePreference)99 },
            Window = new WindowSettings { Left = double.NaN, Top = double.PositiveInfinity },
            ProcessTable = new ProcessTableSettings
            {
                ViewMode = (ProcessViewMode)99,
                SortKey = (ProcessColumnKey)999,
                SelectedPage = (AppPage)99,
                Columns =
                [
                    null!,
                    new ProcessColumnSettings { Key = ProcessColumnKey.Cpu, Width = double.NaN },
                    new ProcessColumnSettings { Key = ProcessColumnKey.Cpu, Width = 120 },
                    new ProcessColumnSettings { Key = ProcessColumnKey.Memory, Width = 99999 },
                    new ProcessColumnSettings { Key = (ProcessColumnKey)999, Width = 80 },
                ],
            },
            Connections = new ConnectionSettings { CollapsedGroups = [null!, "", "a", "a", "b"] },
            History = new HistorySettings
            {
                WatchedProcesses = [null!, new HistoryWatchEntry(new ProcessKey(0, 0), "invalid", 0), new HistoryWatchEntry(new ProcessKey(1, 2), "demo", 0)],
                IgnoredLeakKeys = [null!, "", "1@2", "1@2", "3@4"],
            },
        };

        settings.Normalize();

        await Assert.That(settings.Appearance.Theme).IsEqualTo(AppTheme.System);
        await Assert.That(settings.Appearance.Density).IsEqualTo(RowDensity.Comfortable);
        await Assert.That(settings.Appearance.Accent).IsEqualTo(AccentColor.System);
        await Assert.That(settings.Startup.DefaultPage).IsEqualTo(AppPage.Processes);
        await Assert.That(settings.Startup.CloseBehavior).IsEqualTo(CloseBehavior.Exit);
        await Assert.That(settings.Language.Preference).IsEqualTo(LanguagePreference.System);
        await Assert.That(settings.Window.Left).IsNull();
        await Assert.That(settings.Window.Top).IsNull();
        await Assert.That(settings.ProcessTable.ViewMode).IsEqualTo(ProcessViewMode.Apps);
        await Assert.That(settings.ProcessTable.PartitionMode).IsEqualTo(ProcessPartitionMode.Unified);
        await Assert.That(settings.ProcessTable.SortKey).IsEqualTo(ProcessColumnKey.Cpu);
        await Assert.That(settings.ProcessTable.SelectedPage).IsEqualTo(AppPage.Processes);
        await Assert.That(settings.ProcessTable.Columns.Count).IsEqualTo(2);
        await Assert.That(settings.ProcessTable.Columns[0].Key).IsEqualTo(ProcessColumnKey.Cpu);
        await Assert.That(settings.ProcessTable.Columns[0].Width).IsNull();
        await Assert.That(settings.ProcessTable.Columns[1].Key).IsEqualTo(ProcessColumnKey.Memory);
        await Assert.That(settings.ProcessTable.Columns[1].Width).IsEqualTo(640d);
        await Assert.That(settings.Connections.CollapsedGroups).IsEquivalentTo(["a", "b"]);
        await Assert.That(settings.History.WatchedProcesses.Count).IsEqualTo(1);
        await Assert.That(settings.History.WatchedProcesses[0].Name).IsEqualTo("demo");
        await Assert.That(settings.History.IgnoredLeakKeys).IsEquivalentTo(["1@2", "3@4"]);
    }
}
