using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WinTask.ArchitectureTests;

/// <summary>
/// Source and repository scanners used by the executable architecture gates.
/// Each scanner is a pure function so the gates can prove they fail on known-bad input.
/// </summary>
internal static class RepoGuard
{
    internal static readonly string RepoRoot = FindRepoRoot();

    internal static readonly string[] BuiltinAwauiTags = ["div", "text", "span", "img", "svg", "input"];

    private static readonly HashSet<string> s_ignoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "artifacts", "local", "screenshots",
    };

    private static readonly Regex s_forbiddenCodePatterns = new(
        string.Join(
            "|",
            @"\bType\s*\.\s*GetType\s*\(",
            @"\bActivator\s*\.\s*CreateInstance\b",
            @"\bAssembly\s*\.\s*(?:Load|LoadFrom|GetType|GetTypes)\b",
            @"\b(?:GetMethod|GetMethods|GetProperties|GetFields|InvokeMember)\s*\(",
            @"\bReflection\s*\.\s*Emit\b",
            @"\bDynamicMethod\b",
            @"\bdynamic\b",
            @"\bEntityFrameworkCore\b",
            @"\bNewtonsoft\b",
            @"\bSystem\s*\.\s*Management\b"),
        RegexOptions.Compiled);

    private static readonly Regex s_dllImport = new(@"\bDllImport\b", RegexOptions.Compiled);

    private static readonly Regex s_libraryImport = new(@"\bLibraryImport\b", RegexOptions.Compiled);

    private static readonly Regex s_unsafe = new(@"\bunsafe\b", RegexOptions.Compiled);

    private static readonly Regex s_microsoftWin32 = new(@"\bMicrosoft\s*\.\s*Win32\b", RegexOptions.Compiled);

    private static string FindRepoRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "WinTask.slnx")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("找不到包含 WinTask.slnx 的仓库根目录");
    }

    internal static IReadOnlyList<string> EnumerateFiles(string relativeDirectory, string pattern)
    {
        string root = Path.Combine(RepoRoot, relativeDirectory);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(RepoRoot, path).Replace('\\', '/'))
            .Where(relative => !relative.Split('/').Any(part => s_ignoredDirectories.Contains(part)))
            .OrderBy(relative => relative, StringComparer.Ordinal)
            .ToArray();
    }

    internal static string ReadText(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot, relativePath));

    internal static IReadOnlyList<string> ProjectReferences(string projectPath)
    {
        string text = ReadText(projectPath);
        return Regex.Matches(text, "<ProjectReference\\s+Include=\"(?<path>[^\"]+)\"")
            .Select(match => Path.GetFileNameWithoutExtension(match.Groups["path"].Value.Replace('\\', '/')))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<string> PackageReferences(string projectPath)
    {
        string text = ReadText(projectPath);
        return Regex.Matches(text, "<PackageReference\\s+Include=\"(?<name>[^\"]+)\"")
            .Select(match => match.Groups["name"].Value)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<string> CentralPackageNames()
    {
        string text = ReadText("Directory.Packages.props");
        return Regex.Matches(text, "<PackageVersion\\s+Include=\"(?<name>[^\"]+)\"")
            .Select(match => match.Groups["name"].Value)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Removes comments, string/char literals so source scans only inspect executable syntax.</summary>
    internal static string StripCommentsAndStrings(string source)
    {
        var output = new StringBuilder(source.Length);
        int index = 0;
        while (index < source.Length)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';

            if (current == '/' && next == '/')
            {
                while (index < source.Length && source[index] != '\n')
                {
                    index++;
                }

                continue;
            }

            if (current == '/' && next == '*')
            {
                index += 2;
                while (index + 1 < source.Length && !(source[index] == '*' && source[index + 1] == '/'))
                {
                    index++;
                }

                index = Math.Min(source.Length, index + 2);
                continue;
            }

            if (current == '$' && next == '@' && index + 2 < source.Length && source[index + 2] == '"')
            {
                index = SkipVerbatimString(source, index + 3);
                continue;
            }

            if (current == '@' && (next == '"' || (next == '$' && index + 2 < source.Length && source[index + 2] == '"')))
            {
                index = SkipVerbatimString(source, source[index + 1] == '"' ? index + 2 : index + 3);
                continue;
            }

            if (current == '"')
            {
                int quoteCount = 0;
                while (index + quoteCount < source.Length && source[index + quoteCount] == '"')
                {
                    quoteCount++;
                }

                if (quoteCount >= 3)
                {
                    string close = new('"', quoteCount);
                    int end = source.IndexOf(close, index + quoteCount, StringComparison.Ordinal);
                    index = end < 0 ? source.Length : end + quoteCount;
                    continue;
                }

                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == '"')
                    {
                        index++;
                        break;
                    }

                    if (source[index] == '\n')
                    {
                        break;
                    }

                    index++;
                }

                continue;
            }

            if (current == '\'')
            {
                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == '\'')
                    {
                        index++;
                        break;
                    }

                    index++;
                }

                continue;
            }

            output.Append(current);
            index++;
        }

        return output.ToString();
    }

    private static int SkipVerbatimString(string source, int start)
    {
        int index = start;
        while (index < source.Length)
        {
            if (source[index] == '"')
            {
                if (index + 1 < source.Length && source[index + 1] == '"')
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        return source.Length;
    }

    internal static IReadOnlyList<string> ForbiddenCodeViolations(string layer, string relativePath, string source)
    {
        var violations = new List<string>();
        string code = StripCommentsAndStrings(source);
        Match match = s_forbiddenCodePatterns.Match(code);
        if (match.Success)
        {
            violations.Add($"{relativePath}: 禁止的运行期发现/反射/动态/非白名单依赖用法 `{match.Value}`");
        }

        if (s_dllImport.IsMatch(code))
        {
            violations.Add($"{relativePath}: 禁止 DllImport，互操作必须使用源生成 LibraryImport");
        }

        bool isWindows = string.Equals(layer, "WinTask.Windows", StringComparison.Ordinal);
        if (s_libraryImport.IsMatch(code) && (!isWindows || !relativePath.Contains("/Interop/", StringComparison.Ordinal)))
        {
            violations.Add($"{relativePath}: LibraryImport 仅允许位于 src/WinTask.Windows/Interop/");
        }

        if (s_unsafe.IsMatch(code) && !isWindows)
        {
            violations.Add($"{relativePath}: unsafe 仅允许位于 WinTask.Windows");
        }

        if (s_microsoftWin32.IsMatch(code) && !isWindows)
        {
            violations.Add($"{relativePath}: Microsoft.Win32 仅允许位于 WinTask.Windows");
        }

        return violations;
    }

    internal static IReadOnlyList<string> SuppressionViolations(string source)
    {
        var violations = new List<string>();
        MatchCollection matches = Regex.Matches(
            source,
            @"\[(?:System\.Diagnostics\.CodeAnalysis\.)?(?:Unconditional)?SuppressMessage\s*\(");
        foreach (Match match in matches)
        {
            int openParen = match.Index + match.Length - 1;
            int closeParen = FindMatchingParen(source, openParen);
            if (closeParen < 0)
            {
                violations.Add("SuppressMessage 特性括号未闭合");
                continue;
            }

            string arguments = source.Substring(openParen + 1, closeParen - openParen - 1);
            Match justification = Regex.Match(
                arguments,
                """Justification\s*=\s*(?:"(?<value>[^"]*)"|(?<expr>[A-Za-z_][A-Za-z0-9_.]*))""");
            if (!justification.Success
                || (justification.Groups["value"].Success && string.IsNullOrWhiteSpace(justification.Groups["value"].Value)))
            {
                string snippet = source.Substring(match.Index, Math.Min(120, source.Length - match.Index));
                violations.Add("缺少非空 Justification: " + snippet);
            }
        }

        return violations;
    }

    private static int FindMatchingParen(string source, int openParen)
    {
        int depth = 0;
        bool inString = false;
        for (int index = openParen; index < source.Length; index++)
        {
            char current = source[index];
            if (inString)
            {
                if (current == '\\')
                {
                    index++;
                }
                else if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (current == '"')
            {
                inString = true;
            }
            else if (current == '(')
            {
                depth++;
            }
            else if (current == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    internal static IReadOnlyList<string> SkippedTestViolations(string source)
    {
        var violations = new List<string>();
        foreach (Match match in Regex.Matches(source, @"\[\s*Skip\b|\bSkip\s*="))
        {
            violations.Add($"跳过测试: `{match.Value}`");
        }

        return violations;
    }

    internal static IReadOnlyList<string> MarkupViolations(string source)
    {
        var violations = new List<string>();
        string text = Regex.Replace(source, "<!--.*?-->", string.Empty, RegexOptions.Singleline);
        foreach (Match match in Regex.Matches(text, @"<\s*(?<close>/)?(?<name>[A-Za-z][A-Za-z0-9-]*)\b[^>]*>"))
        {
            bool closing = match.Groups["close"].Success;
            string name = match.Groups["name"].Value;
            if (string.Equals(name, "LucideIcon", StringComparison.Ordinal))
            {
                violations.Add("禁止 <LucideIcon> 组件，改用 <Icon Document=\"@LucideIcons.X\" />");
                continue;
            }

            bool builtin = char.IsLower(name[0]);
            if (builtin && !BuiltinAwauiTags.Contains(name, StringComparer.Ordinal))
            {
                violations.Add($"非内建 HTML/AwAUI 小写标签 <{name}>");
                continue;
            }

            if (name.Contains('-', StringComparison.Ordinal))
            {
                violations.Add($"禁止自定义元素标签 <{name}>，使用 PascalCase 组件");
                continue;
            }

            if (closing)
            {
                continue;
            }

            if (builtin && Regex.IsMatch(match.Value, @"\sClass\s*="))
            {
                violations.Add($"内建标签 <{name}> 必须使用小写 class=\"...\"");
            }
            else if (!builtin && Regex.IsMatch(match.Value, @"(?:^|\s)class\s*="))
            {
                violations.Add($"组件 <{name}> 必须使用 PascalCase Class=\"...\"");
            }
        }

        int searchIndex = 0;
        while (true)
        {
            int foreachIndex = text.IndexOf("@foreach", searchIndex, StringComparison.Ordinal);
            if (foreachIndex < 0)
            {
                break;
            }

            int openBrace = text.IndexOf('{', foreachIndex);
            if (openBrace < 0)
            {
                violations.Add("@foreach 缺少代码块");
                break;
            }

            int closeBrace = FindMatchingBrace(text, openBrace);
            if (closeBrace < 0)
            {
                violations.Add("@foreach 代码块未闭合");
                break;
            }

            string block = text.Substring(openBrace + 1, closeBrace - openBrace - 1);
            if (!block.Contains("@key", StringComparison.Ordinal))
            {
                violations.Add("@foreach 必须包含 @key");
            }

            searchIndex = closeBrace + 1;
        }

        return violations;
    }

    private static int FindMatchingBrace(string text, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < text.Length; index++)
        {
            if (text[index] == '{')
            {
                depth++;
            }
            else if (text[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    internal static IReadOnlyList<string> BrokenMarkdownLinks(
        string relativePath,
        string markdown,
        Func<string, bool> fileExists)
    {
        var broken = new List<string>();
        foreach (Match match in Regex.Matches(markdown, @"\]\(\s*<?(?<target>[^)\s>]+)>?[^)]*\)"))
        {
            string target = match.Groups["target"].Value.Trim();
            if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith('#'))
            {
                continue;
            }

            int hash = target.IndexOf('#');
            if (hash >= 0)
            {
                target = target.Substring(0, hash);
            }

            if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string decoded = Uri.UnescapeDataString(target);
            string directory = Path.GetDirectoryName(relativePath.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty;
            string resolved = Path.GetRelativePath(RepoRoot, Path.GetFullPath(Path.Combine(RepoRoot, directory, decoded)))
                .Replace('\\', '/');
            if (resolved.StartsWith("../", StringComparison.Ordinal) || !fileExists(resolved))
            {
                broken.Add($"{relativePath} -> {match.Groups["target"].Value}");
            }
        }

        return broken;
    }

    private const string CompetitorPattern = @"\bAr" + @"gus\b";

    internal static IReadOnlyList<string> CompetitorMentions(string relativePath, string content)
    {
        var mentions = new List<string>();
        foreach (Match match in Regex.Matches(content, CompetitorPattern, RegexOptions.IgnoreCase))
        {
            mentions.Add($"{relativePath}: `{match.Value}`");
        }

        return mentions;
    }

    internal static IReadOnlyList<string> EmbeddedTestCountMentions(string relativePath, string markdown)
    {
        var mentions = new List<string>();
        string[] patterns =
        [
            @"\b([1-9]\d*)/\1\b",
            @"\b\d+\s*项测试",
            @"\b\d+\s+(?:automated\s+)?tests?\b",
            @"\b[\d,]+\s*条\s*UI\s*词条",
            @"\b[\d,]+\s+UI\s+strings\b",
        ];
        foreach (string pattern in patterns)
        {
            foreach (Match match in Regex.Matches(markdown, pattern, RegexOptions.IgnoreCase))
            {
                mentions.Add($"{relativePath}: `{match.Value}`");
            }
        }

        return mentions;
    }
}
