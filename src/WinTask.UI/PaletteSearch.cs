using System;
using System.Collections.Generic;
using AwAUI.Svg;

namespace WinTask.UI;

/// <summary>Top-level search scope chosen in the global command palette.</summary>
public enum PaletteScope
{
    All = 0,
    Pages = 1,
    Actions = 2,
    Settings = 3,
    Resources = 4,
    Processes = 5,
    Services = 6,
    Startup = 7,
    Connections = 8,
    History = 9,
    Rules = 10,
}

/// <summary>Result group; maps one-to-one to <see cref="PaletteScope"/>.</summary>
public enum PaletteGroup
{
    Pages = 0,
    Actions = 1,
    Settings = 2,
    Resources = 3,
    Processes = 4,
    Services = 5,
    Startup = 6,
    Connections = 7,
    History = 8,
    Rules = 9,
}

public sealed record PaletteItem(
    PaletteGroup Group,
    string Title,
    string Subtitle,
    string? Meta,
    Action Invoke,
    SvgDocument? Icon = null,
    int Score = 0,
    int Order = 0);

/// <summary>Parsed search query with bounded raw text and deduplicated terms.</summary>
internal readonly struct PaletteQuery
{
    private const int MaxRawChars = 256;
    private const int MaxTerms = 8;
    private static readonly char[] s_separators = [' ', '\t', '\r', '\n'];

    public string Raw { get; }

    public string[] Terms { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Raw);

    public bool HasDigit { get; }

    private PaletteQuery(string raw, string[] terms, bool hasDigit)
    {
        Raw = raw;
        Terms = terms;
        HasDigit = hasDigit;
    }

    public static PaletteQuery Parse(string? text)
    {
        string trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length > MaxRawChars)
        {
            trimmed = trimmed[..MaxRawChars].TrimEnd();
        }

        if (trimmed.Length == 0)
        {
            return new PaletteQuery(string.Empty, Array.Empty<string>(), false);
        }

        bool hasDigit = false;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsAsciiDigit(trimmed[i]))
            {
                hasDigit = true;
                break;
            }
        }

        string[] split = trimmed.Split(s_separators, StringSplitOptions.RemoveEmptyEntries);
        if (split.Length == 0)
        {
            return new PaletteQuery(string.Empty, Array.Empty<string>(), false);
        }

        if (split.Length == 1)
        {
            return new PaletteQuery(trimmed, split, hasDigit);
        }

        var terms = new List<string>(Math.Min(split.Length, MaxTerms));
        for (int i = 0; i < split.Length && terms.Count < MaxTerms; i++)
        {
            bool duplicate = false;
            for (int j = 0; j < terms.Count; j++)
            {
                if (string.Equals(terms[j], split[i], StringComparison.OrdinalIgnoreCase))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
            {
                terms.Add(split[i]);
            }
        }

        return new PaletteQuery(trimmed, terms.ToArray(), hasDigit);
    }
}

internal readonly record struct PaletteHit(int Index, int Score, int Kind = 0);

/// <summary>Bounded top-K buffer for a single result group; retains matches without materializing captions.</summary>
internal sealed class PaletteTopHits
{
    private readonly PaletteHit[] _items;
    private int _count;

    public int Total { get; private set; }

    public PaletteTopHits(int capacity)
    {
        _items = new PaletteHit[Math.Max(1, capacity)];
    }

    public void Offer(int index, int score, int kind = 0)
    {
        Total++;
        if (_count < _items.Length)
        {
            _items[_count++] = new PaletteHit(index, score, kind);
            return;
        }

        int worst = 0;
        int worstScore = _items[0].Score;
        for (int i = 1; i < _count; i++)
        {
            if (_items[i].Score < worstScore)
            {
                worst = i;
                worstScore = _items[i].Score;
            }
        }

        if (score > worstScore)
        {
            _items[worst] = new PaletteHit(index, score, kind);
        }
    }

    public PaletteHit[] ToSorted()
    {
        if (_count == 0)
        {
            return Array.Empty<PaletteHit>();
        }

        var result = new PaletteHit[_count];
        Array.Copy(_items, result, _count);
        Array.Sort(result, static (left, right) =>
        {
            int score = right.Score.CompareTo(left.Score);
            if (score != 0)
            {
                return score;
            }

            int kind = left.Kind.CompareTo(right.Kind);
            return kind != 0 ? kind : left.Index.CompareTo(right.Index);
        });
        return result;
    }
}

internal static class PaletteSearch
{
    public const int MaxVisibleItems = 80;

    public static readonly PaletteScope[] Scopes =
    [
        PaletteScope.All,
        PaletteScope.Pages,
        PaletteScope.Actions,
        PaletteScope.Settings,
        PaletteScope.Resources,
        PaletteScope.Processes,
        PaletteScope.Services,
        PaletteScope.Startup,
        PaletteScope.Connections,
        PaletteScope.History,
        PaletteScope.Rules,
    ];

    public static readonly PaletteGroup[] Groups =
    [
        PaletteGroup.Pages,
        PaletteGroup.Actions,
        PaletteGroup.Settings,
        PaletteGroup.Resources,
        PaletteGroup.Processes,
        PaletteGroup.Services,
        PaletteGroup.Startup,
        PaletteGroup.Connections,
        PaletteGroup.History,
        PaletteGroup.Rules,
    ];

    public static PaletteScope ScopeOf(PaletteGroup group) => group switch
    {
        PaletteGroup.Pages => PaletteScope.Pages,
        PaletteGroup.Actions => PaletteScope.Actions,
        PaletteGroup.Settings => PaletteScope.Settings,
        PaletteGroup.Resources => PaletteScope.Resources,
        PaletteGroup.Processes => PaletteScope.Processes,
        PaletteGroup.Services => PaletteScope.Services,
        PaletteGroup.Startup => PaletteScope.Startup,
        PaletteGroup.Connections => PaletteScope.Connections,
        PaletteGroup.History => PaletteScope.History,
        _ => PaletteScope.Rules,
    };

    public static PaletteGroup GroupOf(PaletteScope scope) => scope switch
    {
        PaletteScope.Pages => PaletteGroup.Pages,
        PaletteScope.Actions => PaletteGroup.Actions,
        PaletteScope.Settings => PaletteGroup.Settings,
        PaletteScope.Resources => PaletteGroup.Resources,
        PaletteScope.Processes => PaletteGroup.Processes,
        PaletteScope.Services => PaletteGroup.Services,
        PaletteScope.Startup => PaletteGroup.Startup,
        PaletteScope.Connections => PaletteGroup.Connections,
        PaletteScope.History => PaletteGroup.History,
        _ => PaletteGroup.Rules,
    };

    public static string ScopeLabel(PaletteScope scope) => scope switch
    {
        PaletteScope.All => "全部",
        PaletteScope.Pages => "页面",
        PaletteScope.Actions => "操作",
        PaletteScope.Settings => "设置",
        PaletteScope.Resources => "性能",
        PaletteScope.Processes => "进程",
        PaletteScope.Services => "服务",
        PaletteScope.Startup => "启动项",
        PaletteScope.Connections => "连接",
        PaletteScope.History => "历史",
        _ => "规则",
    };

    public static string GroupLabel(PaletteGroup group) => ScopeLabel(ScopeOf(group));

    public static int ScopeOrder(PaletteScope scope) => (int)scope;

    public static PaletteScope NextScope(PaletteScope current, int delta)
    {
        int count = Scopes.Length;
        int index = (int)current;
        if (index < 0 || index >= count)
        {
            index = 0;
        }

        return Scopes[((index + delta) % count + count) % count];
    }

    public static PaletteScope ScopeFromIndex(int index) =>
        index >= 0 && index < Scopes.Length ? Scopes[index] : PaletteScope.All;

    public static bool InScope(PaletteScope selected, PaletteScope itemScope) =>
        selected == PaletteScope.All || selected == itemScope;

    /// <summary>
    /// Scores one candidate against every query term (AND semantics). Higher weights are used for the
    /// title and primary identity fields, with exact/prefix/word-boundary matches ranked above contains.
    /// Returns -1 when any term is missing.
    /// </summary>
    public static int Score(
        in PaletteQuery query,
        string? title,
        string? primary = null,
        string? secondary = null,
        string? tertiary = null,
        string? quaternary = null,
        string? quinary = null,
        string? senary = null,
        string? septenary = null,
        string? octonary = null,
        string? nonary = null,
        string? denary = null,
        string? undenary = null)
    {
        if (query.IsEmpty)
        {
            return 0;
        }

        string[] terms = query.Terms;
        int total = 0;
        for (int i = 0; i < terms.Length; i++)
        {
            string term = terms[i];
            int best = BestFieldScore(term, title, primary, secondary, tertiary, quaternary, quinary, senary, septenary, octonary, nonary, denary, undenary);
            if (best < 0)
            {
                return -1;
            }

            total += best;
        }

        if (terms.Length > 1)
        {
            int phrase = BestFieldScore(query.Raw, title, primary, secondary, tertiary, quaternary, quinary, senary, septenary, octonary, nonary, denary, undenary);
            if (phrase > 0)
            {
                total += phrase / 2;
            }
        }

        return total;
    }

    private static int BestFieldScore(
        string term,
        string? title,
        string? primary,
        string? secondary,
        string? tertiary,
        string? quaternary,
        string? quinary,
        string? senary,
        string? septenary,
        string? octonary,
        string? nonary,
        string? denary,
        string? undenary)
    {
        int best = FieldScore(term, title, 10);
        best = Math.Max(best, FieldScore(term, primary, 8));
        best = Math.Max(best, FieldScore(term, secondary, 7));
        best = Math.Max(best, FieldScore(term, tertiary, 6));
        best = Math.Max(best, FieldScore(term, quaternary, 5));
        best = Math.Max(best, FieldScore(term, quinary, 5));
        best = Math.Max(best, FieldScore(term, senary, 4));
        best = Math.Max(best, FieldScore(term, septenary, 4));
        best = Math.Max(best, FieldScore(term, octonary, 3));
        best = Math.Max(best, FieldScore(term, nonary, 3));
        best = Math.Max(best, FieldScore(term, denary, 2));
        best = Math.Max(best, FieldScore(term, undenary, 1));
        return best;
    }

    private static int FieldScore(string term, string? value, int weight)
    {
        if (string.IsNullOrEmpty(value))
        {
            return -1;
        }

        int index = value.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return -1;
        }

        if (index == 0)
        {
            return value.Length == term.Length ? 200 * weight : 150 * weight;
        }

        return IsBoundary(value[index - 1]) ? 110 * weight : 80 * weight;
    }

    private static bool IsBoundary(char value) => !char.IsLetterOrDigit(value);
}
