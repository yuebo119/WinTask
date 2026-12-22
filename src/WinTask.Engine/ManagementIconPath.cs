using System;
using System.IO;

namespace WinTask.Engine;

/// <summary>Best-effort executable path extraction for service ImagePath and startup command lines (pure string logic).</summary>
public static class ManagementIconPath
{
    public static string? Resolve(string? explicitPath, string? commandLine)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string? normalized = Normalize(explicitPath);
            if (!string.IsNullOrEmpty(normalized))
            {
                return normalized;
            }
        }

        return FromCommandLine(commandLine);
    }

    public static string? FromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        string text = commandLine.Trim();
        string candidate;
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            candidate = end > 1 ? text[1..end] : text.Trim('"');
        }
        else
        {
            // Prefer the first .exe token so unquoted paths containing spaces still resolve.
            int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe > 0)
            {
                candidate = text[..(exe + 4)];
            }
            else
            {
                int space = text.IndexOf(' ');
                candidate = space > 0 ? text[..space] : text;
            }
        }

        return Normalize(candidate);
    }

    private static string? Normalize(string raw)
    {
        string text = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
        if (text.Length == 0)
        {
            return null;
        }

        if (text.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            text = text[4..];
        }
        else if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (windows.Length > 0)
            {
                text = Path.Combine(windows, text[@"\SystemRoot\".Length..]);
            }
        }

        text = text.Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (!Path.IsPathRooted(text))
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (system.Length > 0)
            {
                text = Path.Combine(system, text);
            }
        }

        return text;
    }
}
