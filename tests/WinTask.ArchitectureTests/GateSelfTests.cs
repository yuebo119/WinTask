using System.Threading.Tasks;

namespace WinTask.ArchitectureTests;

/// <summary>
/// Proves each gate scanner can fail on known-bad input, so a permanently green gate is not mistaken for enforcement.
/// </summary>
public sealed class GateSelfTests
{
    [Test]
    public async Task Forbidden_api_scanner_detects_bad_input_and_accepts_clean_input()
    {
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.UI", "src/WinTask.UI/Page.cs", "var t = Type.GetType(\"X\");").Count > 0).IsTrue();
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.Domain", "src/WinTask.Domain/Model.cs", "dynamic value = 1;").Count > 0).IsTrue();
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.UI", "src/WinTask.UI/Page.cs", "[DllImport(\"user32\")] static extern void X();").Count > 0).IsTrue();
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.Windows", "src/WinTask.Windows/Other.cs", "[LibraryImport(\"user32\")] static partial void X();").Count > 0).IsTrue();
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.Engine", "src/WinTask.Engine/Copy.cs", "var x = new List<User>();").Count).IsEqualTo(0);
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.Windows", "src/WinTask.Windows/Interop/NativeMethods.cs", "[LibraryImport(\"user32\")] static partial void X();").Count).IsEqualTo(0);
    }

    [Test]
    public async Task Comment_and_string_scanner_ignores_comments_and_accepts_real_code()
    {
        string source = "// Type.GetType(\"X\")\nvar text = \"dynamic Type.GetType()\"; /* DllImport */";
        await Assert.That(RepoGuard.ForbiddenCodeViolations("WinTask.UI", "src/WinTask.UI/Page.cs", source).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Suppression_scanner_flags_missing_and_empty_justifications()
    {
        string missing = "[Suppress" + "Message(\"A\", \"B\")]";
        string empty = "[UnconditionalSuppress" + "Message(\"A\", \"B\", Justification = \"\")]";
        string valid = "[Suppress" + "Message(\"A\", \"B\", Justification = \"刻意设计\")]";
        await Assert.That(RepoGuard.SuppressionViolations(missing).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.SuppressionViolations(empty).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.SuppressionViolations(valid).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Skip_scanner_flags_skipped_tests()
    {
        string attribute = "[Sk" + "ip(\"later\")]";
        string named = "[Test(Sk" + "ip = \"later\")]";
        await Assert.That(RepoGuard.SkippedTestViolations(attribute).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.SkippedTestViolations(named).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.SkippedTestViolations("var skip = JsonCommentHandling.Skip;").Count).IsEqualTo(0);
    }

    [Test]
    public async Task Markup_scanner_flags_forbidden_tags_attributes_and_missing_keys()
    {
        await Assert.That(RepoGuard.MarkupViolations("<LucideIcon />").Count > 0).IsTrue();
        await Assert.That(RepoGuard.MarkupViolations("<section>hello</section>").Count > 0).IsTrue();
        await Assert.That(RepoGuard.MarkupViolations("<div Class=\"a\"></div>").Count > 0).IsTrue();
        await Assert.That(RepoGuard.MarkupViolations("<Card class=\"a\"></Card>").Count > 0).IsTrue();
        await Assert.That(RepoGuard.MarkupViolations("@foreach (var x in items) { <div>@x</div> }").Count > 0).IsTrue();
        string valid = "@foreach (var x in items) { <div @key=\"x\" class=\"row\">@x</div> <Icon Document=\"@LucideIcons.X\" Size=\"16px\" /> }";
        await Assert.That(RepoGuard.MarkupViolations(valid).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Link_scanner_flags_missing_targets_and_accepts_existing_ones()
    {
        await Assert.That(RepoGuard.BrokenMarkdownLinks("docs/README.md", "[x](missing.md)", _ => false).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.BrokenMarkdownLinks("docs/README.md", "[x](present.md#anchor)", _ => true).Count).IsEqualTo(0);
        await Assert.That(RepoGuard.BrokenMarkdownLinks("docs/README.md", "[x](https://example.com/missing.md)", _ => false).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Embedded_count_scanner_flags_raw_counts_and_accepts_descriptive_text()
    {
        await Assert.That(RepoGuard.EmbeddedTestCountMentions("README.md", "自动化测试 237/237 通过").Count > 0).IsTrue();
        await Assert.That(RepoGuard.EmbeddedTestCountMentions("README.en.md", "2,145 UI strings passed").Count > 0).IsTrue();
        await Assert.That(RepoGuard.EmbeddedTestCountMentions("README.md", "自动化测试全部通过（0 失败、0 跳过）").Count).IsEqualTo(0);
    }

    [Test]
    public async Task Competitor_scanner_flags_mentions()
    {
        string mention = "see Ar" + "gus for details";
        await Assert.That(RepoGuard.CompetitorMentions("README.md", mention).Count).IsEqualTo(1);
        await Assert.That(RepoGuard.CompetitorMentions("README.md", "see the task manager").Count).IsEqualTo(0);
    }
}
