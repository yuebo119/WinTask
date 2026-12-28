using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WinTask.ArchitectureTests;

public sealed class ArchitectureGuardTests
{
    private static readonly Dictionary<string, string[]> s_expectedProjectReferences = new(StringComparer.Ordinal)
    {
        ["src/WinTask.Domain/WinTask.Domain.csproj"] = [],
        ["src/WinTask.Engine/WinTask.Engine.csproj"] = ["WinTask.Domain"],
        ["src/WinTask.Storage/WinTask.Storage.csproj"] = ["WinTask.Domain"],
        ["src/WinTask.UI/WinTask.UI.csproj"] = ["WinTask.Domain", "WinTask.Engine"],
        ["src/WinTask.Windows/WinTask.Windows.csproj"] = ["WinTask.Domain"],
        ["src/WinTask.Desktop/WinTask.Desktop.csproj"] =
            ["WinTask.Domain", "WinTask.Engine", "WinTask.Storage", "WinTask.UI", "WinTask.Windows"],
    };

    private static readonly Dictionary<string, string[]> s_expectedPackageReferences = new(StringComparer.Ordinal)
    {
        ["src/WinTask.Domain/WinTask.Domain.csproj"] = [],
        ["src/WinTask.Engine/WinTask.Engine.csproj"] = [],
        ["src/WinTask.Storage/WinTask.Storage.csproj"] = ["Microsoft.Data.Sqlite", "SQLite"],
        ["src/WinTask.UI/WinTask.UI.csproj"] =
            ["AwAUI", "AwAUI.Icons.Lucide", "AwAUI.Markup", "AwAUI.Shadcn", "AwAUI.Tailwind"],
        ["src/WinTask.Windows/WinTask.Windows.csproj"] = [],
        ["src/WinTask.Desktop/WinTask.Desktop.csproj"] = ["AwAUI.Desktop.App", "AwAUI.Shadcn"],
    };

    private static readonly string[] s_allowedTestPackages = ["AwAUI", "AwAUI.Headless", "AwAUI.Shadcn", "TUnit"];

    private static readonly string[] s_allowedCentralPackages =
    [
        "AwAUI", "AwAUI.Desktop.App", "AwAUI.Headless", "AwAUI.Icons.Lucide", "AwAUI.Markup",
        "AwAUI.Shadcn", "AwAUI.Tailwind", "Microsoft.Data.Sqlite", "SQLite", "TUnit",
    ];

    [Test]
    public async Task Layer_project_references_match_documented_direction()
    {
        var problems = new List<string>();
        foreach ((string project, string[] expected) in s_expectedProjectReferences)
        {
            string[] actual = RepoGuard.ProjectReferences(project).ToArray();
            if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
            {
                problems.Add($"{project}: 期望 [{string.Join(", ", expected)}]，实际 [{string.Join(", ", actual)}]");
            }
        }

        await Assert.That(string.Join("\n", problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Runtime_and_test_packages_stay_within_the_whitelist()
    {
        var problems = new List<string>();
        foreach ((string project, string[] expected) in s_expectedPackageReferences)
        {
            string[] actual = RepoGuard.PackageReferences(project).ToArray();
            if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
            {
                problems.Add($"{project}: 期望 [{string.Join(", ", expected)}]，实际 [{string.Join(", ", actual)}]");
            }
        }

        foreach (string project in RepoGuard.EnumerateFiles("tests", "*.csproj"))
        {
            string[] disallowed = RepoGuard.PackageReferences(project)
                .Where(name => !s_allowedTestPackages.Contains(name, StringComparer.Ordinal))
                .ToArray();
            if (disallowed.Length > 0)
            {
                problems.Add($"{project}: 测试项目使用未登记包 [{string.Join(", ", disallowed)}]");
            }
        }

        string[] central = RepoGuard.CentralPackageNames().ToArray();
        string[] extraCentral = central.Where(name => !s_allowedCentralPackages.Contains(name, StringComparer.Ordinal)).ToArray();
        if (extraCentral.Length > 0)
        {
            problems.Add($"Directory.Packages.props 使用未登记包 [{string.Join(", ", extraCentral)}]");
        }

        string[] missingCentral = s_allowedCentralPackages.Where(name => !central.Contains(name, StringComparer.Ordinal)).ToArray();
        if (missingCentral.Length > 0)
        {
            problems.Add($"Directory.Packages.props 缺少白名单包 [{string.Join(", ", missingCentral)}]");
        }

        await Assert.That(string.Join("\n", problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Source_code_avoids_forbidden_runtime_apis()
    {
        var violations = new List<string>();
        foreach (string file in RepoGuard.EnumerateFiles("src", "*.cs"))
        {
            string[] parts = file.Split('/');
            string layer = parts.Length > 1 ? parts[1] : string.Empty;
            violations.AddRange(RepoGuard.ForbiddenCodeViolations(layer, file, RepoGuard.ReadText(file)));
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Interop_and_unsafe_code_are_confined_to_windows_adapters()
    {
        var problems = new List<string>();
        int libraryImportFiles = 0;
        int unsafeFiles = 0;
        foreach (string file in RepoGuard.EnumerateFiles("src", "*.cs"))
        {
            string text = RepoGuard.ReadText(file);
            string code = RepoGuard.StripCommentsAndStrings(text);
            if (System.Text.RegularExpressions.Regex.IsMatch(code, @"\bLibraryImport\b"))
            {
                libraryImportFiles++;
                if (!file.StartsWith("src/WinTask.Windows/Interop/", StringComparison.Ordinal))
                {
                    problems.Add($"{file}: LibraryImport 不在 WinTask.Windows/Interop");
                }
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(code, @"\bunsafe\b"))
            {
                unsafeFiles++;
                if (!file.StartsWith("src/WinTask.Windows/", StringComparison.Ordinal))
                {
                    problems.Add($"{file}: unsafe 不在 WinTask.Windows");
                }
            }
        }

        await Assert.That(string.Join("\n", problems)).IsEqualTo(string.Empty);
        await Assert.That(libraryImportFiles > 0).IsTrue();
        await Assert.That(unsafeFiles > 0).IsTrue();
    }

    [Test]
    public async Task Winrt_references_are_confined_to_windows_bluetooth_and_use_stable_projection()
    {
        var problems = new List<string>();
        int bluetoothWinRtFiles = 0;
        var winrtNamespace = new System.Text.RegularExpressions.Regex(
            @"\b(?:Windows\.(?:Devices|Foundation|Storage|ApplicationModel|System|UI|Globalization|Management|Networking|Security|Data)\b|WinRT\.)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        foreach (string file in RepoGuard.EnumerateFiles("src", "*.cs"))
        {
            string code = RepoGuard.StripCommentsAndStrings(RepoGuard.ReadText(file));
            if (!winrtNamespace.IsMatch(code))
            {
                continue;
            }

            if (!file.StartsWith("src/WinTask.Windows/Bluetooth/", StringComparison.Ordinal))
            {
                problems.Add($"{file}: WinRT 引用只允许位于 src/WinTask.Windows/Bluetooth/（ADR-0053）");
            }
            else
            {
                bluetoothWinRtFiles++;
            }
        }

        string windowsProject = RepoGuard.ReadText("src/WinTask.Windows/WinTask.Windows.csproj");
        if (!windowsProject.Contains("<TargetFramework>net11.0-windows10.0.19041.0</TargetFramework>", StringComparison.Ordinal))
        {
            problems.Add("WinTask.Windows.csproj 必须使用 net11.0-windows10.0.19041.0（ADR-0053）");
        }

        if (!windowsProject.Contains("<TargetPlatformMinVersion>10.0.19041.0</TargetPlatformMinVersion>", StringComparison.Ordinal))
        {
            problems.Add("WinTask.Windows.csproj 必须设置 TargetPlatformMinVersion=10.0.19041.0");
        }

        if (!windowsProject.Contains("<WindowsSdkPackageVersion>10.0.26100.87</WindowsSdkPackageVersion>", StringComparison.Ordinal))
        {
            problems.Add("WinTask.Windows.csproj 必须固定稳定 SDK 投影 10.0.26100.87（禁止 preview 投影）");
        }

        if (!windowsProject.Contains("<AllowUnsafeBlocks>true</AllowUnsafeBlocks>", StringComparison.Ordinal))
        {
            problems.Add("WinTask.Windows.csproj 必须保留 AllowUnsafeBlocks（CsWinRT AOT shim 需要）");
        }

        string centralPackages = RepoGuard.ReadText("Directory.Packages.props");
        if (centralPackages.Contains("CsWinRT", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("禁止引入 Microsoft.Windows.CsWinRT 包：SDK 投影 + 外部类型 shim 已满足 B0（ADR-0053）");
        }

        await Assert.That(string.Join("\n", problems)).IsEqualTo(string.Empty);
        await Assert.That(bluetoothWinRtFiles).IsGreaterThan(0).Because("WinRT guard must fail if the allowed Bluetooth directory loses its WinRT references (no vacuous green)");
    }

    [Test]
    public async Task Drawing_surface_and_hot_path_chart_boundaries_are_enforced()
    {
        var violations = new List<string>();
        string[] allowedDrawingSurfaceFiles =
        [
            "src/WinTask.UI/ChartAreaView.cs",
            "src/WinTask.UI/ProcessTable.cs",
            "src/WinTask.UI/ProcessTablePainter.cs",
        ];
        string[] hotPathFiles =
        [
            "src/WinTask.UI/ChartAreaView.cs",
            "src/WinTask.UI/ChartPlotPainter.cs",
            "src/WinTask.UI/PlotGeometry.cs",
            "src/WinTask.UI/PerformancePage.cs",
            "src/WinTask.UI/ProcessTable.cs",
            "src/WinTask.UI/ProcessTablePainter.cs",
        ];
        var drawingSurfacePattern = new System.Text.RegularExpressions.Regex(@"\bDrawingSurface(?:Element|PaintContext)?\b");
        var hotChartPattern = new System.Text.RegularExpressions.Regex(@"\b(?:Charts\s*\.\s*(?:Area|MiniChart|CoreChart|Sparkline)|SvgDocument\s*\.\s*Parse)\s*\(");
        var coreIndexPattern = new System.Text.RegularExpressions.Regex(@"\bCharts\s*\.\s*CoreIndex\s*\(");
        var parsePattern = new System.Text.RegularExpressions.Regex(@"\bSvgDocument\s*\.\s*Parse\s*\(");

        int drawingSurfaceFiles = 0;
        foreach (string file in RepoGuard.EnumerateFiles("src", "*.cs"))
        {
            string code = RepoGuard.StripCommentsAndStrings(RepoGuard.ReadText(file));
            if (drawingSurfacePattern.IsMatch(code))
            {
                drawingSurfaceFiles++;
                if (!allowedDrawingSurfaceFiles.Contains(file, StringComparer.Ordinal))
                {
                    violations.Add($"{file}: 未登记的 DrawingSurface 使用（需评审并加入白名单）");
                }
            }
        }

        foreach (string file in hotPathFiles)
        {
            string code = RepoGuard.StripCommentsAndStrings(RepoGuard.ReadText(file));
            if (hotChartPattern.IsMatch(code))
            {
                violations.Add($"{file}: 热路径禁止元素树图表或 SVG 解析");
            }

            if (coreIndexPattern.IsMatch(code) && file != "src/WinTask.UI/ChartAreaView.cs")
            {
                violations.Add($"{file}: Charts.CoreIndex 仅允许在 ChartAreaView 白名单使用");
            }

            if (parsePattern.IsMatch(code))
            {
                violations.Add($"{file}: 热路径禁止 SvgDocument.Parse");
            }
        }

        foreach (string file in RepoGuard.EnumerateFiles("src/WinTask.UI", "*.cs"))
        {
            string code = RepoGuard.StripCommentsAndStrings(RepoGuard.ReadText(file));
            if (parsePattern.IsMatch(code) && file is not ("src/WinTask.UI/Charts.cs" or "src/WinTask.UI/WtIcons.cs"))
            {
                violations.Add($"{file}: SvgDocument.Parse 仅保留于低频图标/历史页图表白名单");
            }
        }

        // Negative control: the detector must actually reject a forbidden hot-path call.
        string synthetic = "static void Paint() { Charts.Area(values, null, 100, \"#fff\", null); SvgDocument.Parse(markup, null); }";
        if (!hotChartPattern.IsMatch(synthetic) || !parsePattern.IsMatch(synthetic))
        {
            violations.Add("热路径守卫负对照未触发（规则失效）");
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
        await Assert.That(drawingSurfaceFiles).IsGreaterThan(0);
    }

    [Test]
    public async Task Suppress_message_attributes_carry_a_justification()
    {
        var violations = new List<string>();
        foreach (string directory in new[] { "src", "tests" })
        {
            foreach (string file in RepoGuard.EnumerateFiles(directory, "*.cs"))
            {
                violations.AddRange(RepoGuard.SuppressionViolations(RepoGuard.ReadText(file)).Select(v => $"{file}: {v}"));
            }
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Tests_never_skip_or_disable_cases()
    {
        var violations = new List<string>();
        foreach (string file in RepoGuard.EnumerateFiles("tests", "*.cs"))
        {
            violations.AddRange(RepoGuard.SkippedTestViolations(RepoGuard.ReadText(file)).Select(v => $"{file}: {v}"));
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Awaui_markup_follows_builtin_tag_and_key_rules()
    {
        var violations = new List<string>();
        string[] files = RepoGuard.EnumerateFiles("src", "*.awaui").ToArray();
        foreach (string file in files)
        {
            violations.AddRange(RepoGuard.MarkupViolations(RepoGuard.ReadText(file)).Select(v => $"{file}: {v}"));
        }

        string uiProject = RepoGuard.ReadText("src/WinTask.UI/WinTask.UI.csproj");
        if (!uiProject.Contains("<AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>", StringComparison.Ordinal))
        {
            violations.Add("WinTask.UI.csproj 必须设置 AwAUIMarkupBuiltInNamespaces=none");
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
        await Assert.That(files.Length > 0).IsTrue();
    }

    [Test]
    public async Task Documentation_links_and_indexes_are_complete()
    {
        var violations = new List<string>();
        string[] markdownFiles = RepoGuard.EnumerateFiles(".", "*.md").ToArray();
        foreach (string file in markdownFiles)
        {
            violations.AddRange(RepoGuard.BrokenMarkdownLinks(
                file,
                RepoGuard.ReadText(file),
                relative => File.Exists(Path.Combine(RepoGuard.RepoRoot, relative))));
        }

        string docsIndex = RepoGuard.ReadText("docs/README.md");
        foreach (string doc in RepoGuard.EnumerateFiles("docs", "*.md"))
        {
            if (doc == "docs/README.md" || doc.StartsWith("docs/adr/", StringComparison.Ordinal))
            {
                continue;
            }

            string name = Path.GetFileName(doc);
            if (!docsIndex.Contains($"]({name})", StringComparison.Ordinal))
            {
                violations.Add($"docs/README.md 缺少索引项: {name}");
            }
        }

        string adrIndex = RepoGuard.ReadText("docs/adr/README.md");
        foreach (string adr in RepoGuard.EnumerateFiles("docs/adr", "*.md"))
        {
            string name = Path.GetFileName(adr);
            if (name == "README.md" || adrIndex.Contains($"]({name})", StringComparison.Ordinal))
            {
                continue;
            }

            violations.Add($"docs/adr/README.md 缺少索引项: {name}");
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
        await Assert.That(markdownFiles.Length > 0).IsTrue();
    }

    [Test]
    public async Task Entry_documents_do_not_embed_hardcoded_test_counts()
    {
        string[] entryDocs = ["AGENTS.md", "CONTRIBUTING.md", "README.md", "README.en.md", "docs/README.md"];
        var violations = new List<string>();
        foreach (string file in entryDocs)
        {
            violations.AddRange(RepoGuard.EmbeddedTestCountMentions(file, RepoGuard.ReadText(file)));
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Agents_instruction_file_stays_within_budget_and_points_to_guards()
    {
        string agents = RepoGuard.ReadText("AGENTS.md");
        await Assert.That(System.Text.Encoding.UTF8.GetByteCount(agents) <= 8000).IsTrue();
        await Assert.That(agents.Contains("docs/README.md", StringComparison.Ordinal)).IsTrue();
        await Assert.That(agents.Contains("tests/WinTask.ArchitectureTests", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task Task_run_is_forbidden_in_source_and_tests()
    {
        var violations = new List<string>();
        foreach (string directory in new[] { "src", "tests" })
        {
            foreach (string file in RepoGuard.EnumerateFiles(directory, "*.cs"))
            {
                string code = RepoGuard.StripCommentsAndStrings(RepoGuard.ReadText(file));
                if (System.Text.RegularExpressions.Regex.IsMatch(code, @"\bTask\s*\.\s*Run\s*\("))
                {
                    violations.Add(file);
                }
            }
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task English_localization_table_has_unique_keys()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        foreach (string line in File.ReadAllLines(Path.Combine(RepoGuard.RepoRoot, "src", "WinTask.UI", "Localization", "en.txt")))
        {
            int separator = line.IndexOf(" || ", StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = line[..separator];
            if (!seen.Add(key))
            {
                duplicates.Add(key);
            }
        }

        await Assert.That(string.Join("\n", duplicates)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Competitor_name_is_absent_from_docs_code_and_workflows()
    {
        var violations = new List<string>();
        foreach (string file in RepoGuard.EnumerateFiles(".", "*.*"))
        {
            string extension = Path.GetExtension(file);
            if (extension is not (".md" or ".cs" or ".yml" or ".yaml" or ".ps1"))
            {
                continue;
            }

            violations.AddRange(RepoGuard.CompetitorMentions(file, RepoGuard.ReadText(file)));
        }

        await Assert.That(string.Join("\n", violations)).IsEqualTo(string.Empty);
    }
}
