using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Centralized zh/en string table. English mode translates rendered node text, tooltips,
/// accessible labels and input placeholders without changing process data or command logic.
/// </summary>
public static class Loc
{
    private const string ResourceName = "WinTask.UI.en.txt";
    private const char DataStart = '\uE000';
    private const char DataEnd = '\uE001';
    private const char UiStart = '\uE004';
    private const char UiEnd = '\uE005';
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<TemplateRule> Templates = [];
    private static readonly Dictionary<char, List<TemplateRule>> FirstCharTemplates = new();
    private static readonly List<TemplateRule> PrefixlessTemplates = [];
    private static readonly Dictionary<TranslationKey, string> ResultCache = new();
    private const int MaxResultCacheEntries = 8192;
    private readonly record struct TranslationKey(string Text, bool English);
    private static volatile bool _loaded;
    private static bool _english;

    public static bool IsEnglish => System.Threading.Volatile.Read(ref _english);

    /// <summary>Marks a value as opaque data; template matching preserves it verbatim.</summary>
    public static string Data(string? value) =>
        string.IsNullOrEmpty(value) ? value ?? string.Empty : DataStart + EscapeMarker(value) + DataEnd;

    /// <summary>Wraps data stored in UI nodes only while English translation traversal is active.</summary>
    public static string Protected(string? value) => IsEnglish ? Data(value) : value ?? string.Empty;

    /// <summary>Marks a template hole as UI text that should be translated recursively.</summary>
    public static string Ui(string? value) =>
        string.IsNullOrEmpty(value) ? value ?? string.Empty : UiStart + EscapeMarker(value) + UiEnd;

    internal static int CacheEntryCount
    {
        get
        {
            lock (Gate)
            {
                return ResultCache.Count;
            }
        }
    }

    public static bool Resolve(LanguagePreference preference) => preference switch
    {
        LanguagePreference.English => true,
        LanguagePreference.SimplifiedChinese => false,
        _ => !CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase),
    };

    public static void Use(LanguagePreference preference)
    {
        bool next = Resolve(preference);
        if (System.Threading.Volatile.Read(ref _english) == next)
        {
            return;
        }

        System.Threading.Volatile.Write(ref _english, next);
        lock (Gate)
        {
            ResultCache.Clear();
        }
    }

    public static string TranslateFor(LanguagePreference preference, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (!Resolve(preference))
        {
            return StripMarkers(text);
        }

        EnsureLoaded();
        return TranslateInternal(text, 0);
    }

    public static string ChartAria(string title, int seconds)
    {
        string titleText = Translate(title);
        return IsEnglish
            ? titleText + " " + seconds.ToString(CultureInfo.InvariantCulture) + "s chart"
            : title + " " + seconds.ToString(CultureInfo.InvariantCulture) + " 秒图表";
    }

    public static string T(string text, string? context = null)
    {
        if (!IsEnglish || string.IsNullOrEmpty(text))
        {
            return StripMarkers(text);
        }

        if (!string.IsNullOrEmpty(context))
        {
            string scopedInput = "[" + context + "] " + text;
            string scoped = TranslateInternal(scopedInput, 0);
            if (!string.Equals(StripMarkers(scoped), StripMarkers(scopedInput), StringComparison.Ordinal))
            {
                return scoped;
            }
        }

        return TranslateInternal(text, 0);
    }

    public static string Translate(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        EnsureLoaded();
        return TranslateInternal(text, 0);
    }

    /// <summary>Translates a node tree in place (TextNode children are replaced) and returns the root.</summary>
    public static Node Apply(Node node)
    {
        if (!_english)
        {
            return node;
        }

        EnsureLoaded();
        return TranslateNode(node);
    }

    private static Node TranslateNode(Node node)
    {
        if (node is Text text)
        {
            if (!string.IsNullOrEmpty(text.Content))
            {
                text.Content = TranslateInternal(text.Content, 0);
            }

            return node;
        }

        if (node is TextNode textNode)
        {
            string translated = TranslateInternal(textNode.Text, 0);
            return string.Equals(translated, textNode.Text, StringComparison.Ordinal) ? textNode : new TextNode(translated);
        }

        if (node is ElementNode element)
        {
            TranslateElement(element);
            return node;
        }

        return node;
    }

    private static void TranslateElement(ElementNode element)
    {
        if (element is Input input && !string.IsNullOrEmpty(input.Placeholder))
        {
            input.Placeholder = TranslateInternal(input.Placeholder, 0);
        }

        if (element is Image image && !string.IsNullOrEmpty(image.Alt))
        {
            image.Alt = TranslateInternal(image.Alt, 0);
        }

        if (!string.IsNullOrEmpty(element.AriaLabel))
        {
            element.AriaLabel = TranslateInternal(element.AriaLabel, 0);
        }

        AttributeMap attributes = element.Attributes;
        if (attributes.Count > 0)
        {
            List<KeyValuePair<string, string>>? updates = null;
            for (int i = 0; i < attributes.Count; i++)
            {
                KeyValuePair<string, string> pair = attributes[i];
                if (pair.Key is not ("title" or "aria-label" or "placeholder" or "alt"))
                {
                    continue;
                }

                string translated = TranslateInternal(pair.Value, 0);
                if (!string.Equals(translated, pair.Value, StringComparison.Ordinal))
                {
                    updates ??= [];
                    updates.Add(new KeyValuePair<string, string>(pair.Key, translated));
                }
            }

            if (updates is not null)
            {
                for (int i = 0; i < updates.Count; i++)
                {
                    attributes[updates[i].Key] = updates[i].Value;
                }
            }
        }

        NodeList children = element.Children;
        if (children.Count == 0)
        {
            return;
        }

        NodeList? rebuilt = null;
        for (int i = 0; i < children.Count; i++)
        {
            Node child = children[i];
            Node translated = TranslateNode(child);
            if (!ReferenceEquals(translated, child))
            {
                if (rebuilt is null)
                {
                    rebuilt = new NodeList(children.Count);
                    for (int j = 0; j < i; j++)
                    {
                        rebuilt.Add(children[j]);
                    }
                }

                rebuilt.Add(translated);
            }
            else if (rebuilt is not null)
            {
                rebuilt.Add(child);
            }
        }

        if (rebuilt is not null)
        {
            element.Children = rebuilt;
        }
    }

    private static string EscapeMarker(string value)
    {
        if (!HasBoundaryMarker(value))
        {
            return value;
        }

        return value
            .Replace(DataStart, '\uE002')
            .Replace(DataEnd, '\uE003')
            .Replace(UiStart, '\uE006')
            .Replace(UiEnd, '\uE007');
    }

    private static string UnescapeMarker(string value)
    {
        if (value.IndexOf('\uE002') < 0
            && value.IndexOf('\uE003') < 0
            && value.IndexOf('\uE006') < 0
            && value.IndexOf('\uE007') < 0)
        {
            return value;
        }

        return value
            .Replace('\uE002', DataStart)
            .Replace('\uE003', DataEnd)
            .Replace('\uE006', UiStart)
            .Replace('\uE007', UiEnd);
    }

    private static bool HasBoundaryMarker(string text) =>
        text.IndexOf(DataStart) >= 0
        || text.IndexOf(DataEnd) >= 0
        || text.IndexOf(UiStart) >= 0
        || text.IndexOf(UiEnd) >= 0;

    private static bool IsSingleWrapped(string text, char start, char end, out string inner)
    {
        if (text.Length >= 2 && text[0] == start && text[^1] == end
            && text.IndexOf(start, 1) < 0 && text.IndexOf(end, 0, text.Length - 1) < 0)
        {
            inner = UnescapeMarker(text[1..^1]);
            return true;
        }

        inner = string.Empty;
        return false;
    }

    private static string StripMarkers(string text)
    {
        if (!HasBoundaryMarker(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is DataStart or DataEnd or UiStart or UiEnd)
            {
                continue;
            }

            builder.Append(c);
        }

        return UnescapeMarker(builder.ToString());
    }

    private static string TranslateInternal(string text, int depth)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        // The generic data boundary: marked values bypass exact/template translation entirely.
        if (IsSingleWrapped(text, DataStart, DataEnd, out string data))
        {
            return data;
        }

        if (IsSingleWrapped(text, UiStart, UiEnd, out string ui))
        {
            return depth < 2 ? TranslateInternal(ui, depth + 1) : ui;
        }

        if (Exact.TryGetValue(text, out string? exact))
        {
            return exact;
        }

        if (depth == 0)
        {
            lock (Gate)
            {
                if (ResultCache.TryGetValue(new TranslationKey(text, true), out string? cached))
                {
                    return cached;
                }
            }
        }

        if (TryTranslateTemplate(text, depth, out string templateResult))
        {
            templateResult = StripMarkers(templateResult);
            if (depth == 0)
            {
                CacheResult(text, templateResult);
            }

            return templateResult;
        }

        string untouched = StripMarkers(text);
        if (depth == 0)
        {
            CacheResult(text, untouched);
        }

        return untouched;
    }

    private static bool TryTranslateTemplate(string text, int depth, out string result)
    {
        if (depth < 2 && text.Length > 0)
        {
            // Candidates come from two lists that are each subsequences of the globally sorted
            // template list: the bucket for the leading character and the prefixless templates.
            // Merge them by the original precedence so a longer prefixless rule still beats a
            // shorter literal-prefixed one (e.g. "{0} · 平均" before "磁盘 {0}").
            List<TemplateRule>? bucket = FirstCharTemplates.TryGetValue(text[0], out List<TemplateRule>? found)
                ? found
                : null;
            int bucketIndex = 0;
            int prefixlessIndex = 0;
            while ((bucket is not null && bucketIndex < bucket.Count) || prefixlessIndex < PrefixlessTemplates.Count)
            {
                TemplateRule rule;
                if (bucket is null || bucketIndex >= bucket.Count)
                {
                    rule = PrefixlessTemplates[prefixlessIndex++];
                }
                else if (prefixlessIndex >= PrefixlessTemplates.Count)
                {
                    rule = bucket[bucketIndex++];
                }
                else if (CompareTemplateOrder(bucket[bucketIndex], PrefixlessTemplates[prefixlessIndex]) <= 0)
                {
                    rule = bucket[bucketIndex++];
                }
                else
                {
                    rule = PrefixlessTemplates[prefixlessIndex++];
                }

                if (rule.TryApply(text, depth + 1, out result))
                {
                    return true;
                }
            }
        }

        result = text;
        return false;
    }

    private static int CompareTemplateOrder(TemplateRule left, TemplateRule right)
    {
        int byLength = right.LiteralLength.CompareTo(left.LiteralLength);
        if (byLength != 0)
        {
            return byLength;
        }

        int byHoles = left.Holes.CompareTo(right.Holes);
        if (byHoles != 0)
        {
            return byHoles;
        }

        return string.CompareOrdinal(left.Template, right.Template);
    }

    private static void CacheResult(string input, string result)
    {
        lock (Gate)
        {
            if (ResultCache.Count >= MaxResultCacheEntries)
            {
                ResultCache.Clear();
            }

            ResultCache[new TranslationKey(input, true)] = result;
        }
    }

    private static void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        lock (Gate)
        {
            if (_loaded)
            {
                return;
            }

            try
            {
                using Stream? stream = typeof(Loc).Assembly.GetManifestResourceStream(ResourceName);
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    string? line;
                    while ((line = reader.ReadLine()) is not null)
                    {
                        int separator = line.IndexOf(" || ", StringComparison.Ordinal);
                        if (separator <= 0)
                        {
                            continue;
                        }

                        string key = Unescape(line[..separator]);
                        string value = Unescape(line[(separator + 4)..]);
                        TemplateRule? template = TemplateRule.TryCreate(key, value);
                        if (template is not null)
                        {
                            Templates.Add(template);
                        }
                        else
                        {
                            Exact[key] = value;
                        }
                    }
                }
            }
            catch (IOException)
            {
                // Keep the Chinese fallback if the embedded table cannot be read.
            }

            Templates.Sort(static (a, b) =>
            {
                int byLength = b.LiteralLength.CompareTo(a.LiteralLength);
                if (byLength != 0)
                {
                    return byLength;
                }

                int byHoles = a.Holes.CompareTo(b.Holes);
                if (byHoles != 0)
                {
                    return byHoles;
                }

                return string.CompareOrdinal(a.Template, b.Template);
            });
            for (int i = 0; i < Templates.Count; i++)
            {
                TemplateRule rule = Templates[i];
                string first = rule.FirstLiteral;
                if (first.Length == 0)
                {
                    PrefixlessTemplates.Add(rule);
                    continue;
                }

                char key = first[0];
                if (!FirstCharTemplates.TryGetValue(key, out List<TemplateRule>? bucket))
                {
                    bucket = [];
                    FirstCharTemplates[key] = bucket;
                }

                bucket.Add(rule);
            }

            _loaded = true;
        }
    }

    private static string Unescape(string text)
    {
        if (text.IndexOf('\\') < 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                char next = text[++i];
                builder.Append(next switch
                {
                    't' => '\t',
                    'n' => '\n',
                    'r' => '\r',
                    's' => ' ',
                    '\\' => '\\',
                    _ => next,
                });
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private sealed class TemplateRule
    {
        private readonly string[] _literals;
        private readonly string _template;

        private TemplateRule(string[] literals, string template)
        {
            _literals = literals;
            _template = template;
            int total = 0;
            for (int i = 0; i < literals.Length; i++)
            {
                total += literals[i].Length;
            }

            LiteralLength = total;
        }

        public int LiteralLength { get; }

        public int Holes => _literals.Length - 1;

        public string Template => _template;

        public string FirstLiteral => _literals[0];

        public static TemplateRule? TryCreate(string key, string value)
        {
            if (key.IndexOf('{') < 0)
            {
                return null;
            }

            var literals = new List<string>();
            int index = 0;
            int start = 0;
            while (index < key.Length)
            {
                if (key[index] == '{')
                {
                    int close = key.IndexOf('}', index + 1);
                    if (close > index)
                    {
                        literals.Add(key[start..index]);
                        index = close + 1;
                        start = index;
                        continue;
                    }
                }

                index++;
            }

            literals.Add(key[start..]);
            if (literals.Count <= 1)
            {
                return null;
            }

            return new TemplateRule(literals.ToArray(), value);
        }

        public bool TryApply(string input, int depth, out string result)
        {
            int holes = _literals.Length - 1;
            string first = _literals[0];
            int position = 0;
            if (first.Length > 0)
            {
                if (!input.StartsWith(first, StringComparison.Ordinal))
                {
                    result = string.Empty;
                    return false;
                }

                position = first.Length;
            }

            // Validate the trailing literal before allocating any capture buffer; most rejected
            // templates fail here or on the first separator without allocating.
            string last = _literals[holes];
            int lastStart = input.Length;
            if (last.Length > 0)
            {
                if (!input.EndsWith(last, StringComparison.Ordinal))
                {
                    result = string.Empty;
                    return false;
                }

                lastStart = input.Length - last.Length;
                if (lastStart < position)
                {
                    result = string.Empty;
                    return false;
                }
            }

            Span<int> bounds = holes <= 32 ? stackalloc int[holes * 2] : new int[holes * 2];
            for (int hole = 0; hole < holes; hole++)
            {
                string next = _literals[hole + 1];
                if (hole == holes - 1)
                {
                    if (lastStart < position)
                    {
                        result = string.Empty;
                        return false;
                    }

                    bounds[hole * 2] = position;
                    bounds[(hole * 2) + 1] = lastStart;
                }
                else if (next.Length == 0)
                {
                    bounds[hole * 2] = position;
                    bounds[(hole * 2) + 1] = position;
                }
                else
                {
                    int found = input.IndexOf(next, position, StringComparison.Ordinal);
                    if (found < 0)
                    {
                        result = string.Empty;
                        return false;
                    }

                    bounds[hole * 2] = position;
                    bounds[(hole * 2) + 1] = found;
                    position = found + next.Length;
                }
            }

            if (position > lastStart)
            {
                result = string.Empty;
                return false;
            }

            var builder = new StringBuilder(_template.Length + 16);
            for (int i = 0; i < _template.Length; i++)
            {
                char c = _template[i];
                if (c == '{' && i + 1 < _template.Length && char.IsAsciiDigit(_template[i + 1]))
                {
                    int j = i + 1;
                    int index = 0;
                    while (j < _template.Length && char.IsAsciiDigit(_template[j]))
                    {
                        index = index * 10 + (_template[j] - '0');
                        j++;
                    }

                    if (j < _template.Length && _template[j] == '}' && index < holes)
                    {
                        int start = bounds[index * 2];
                        int end = bounds[(index * 2) + 1];
                        // Data marked with Loc.Data(...) always bypasses translation. Unmarked holes
                        // preserve the existing nested UI behavior (status/scope labels etc.).
                        string hole = input.Substring(start, end - start);
                        if (IsSingleWrapped(hole, DataStart, DataEnd, out string dataHole))
                        {
                            builder.Append(dataHole);
                        }
                        else if (IsSingleWrapped(hole, UiStart, UiEnd, out string uiHole))
                        {
                            builder.Append(depth < 2 ? TranslateInternal(uiHole, depth + 1) : uiHole);
                        }
                        else
                        {
                            builder.Append(TranslateInternal(hole, depth));
                        }

                        i = j;
                        continue;
                    }
                }

                builder.Append(c);
            }

            result = builder.ToString();
            return true;
        }
    }
}
