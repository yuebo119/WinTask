using System;
using System.Text;

namespace WinTask.Domain;

/// <summary>
/// Privacy helpers shared by history lifecycle capture, .wtrace export and CLI output.
/// Redaction never throws and preserves the executable name plus non-sensitive flags.
/// </summary>
public static class SensitiveDataRedactor
{
    private static readonly string[] s_sensitiveTokens =
    [
        "password", "passwd", "pwd", "token", "secret", "apikey", "api-key", "api_key", "key", "credential",
        "authorization", "cookie", "session", "auth", "access_token", "refresh_token",
    ];

    /// <summary>
    /// Redacts argument values that follow sensitive switches (--password=..., --token ...),
    /// inline connection-string secrets and URL query values. The executable path is kept.
    /// </summary>
    public static string RedactCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return string.Empty;
        }

        var result = new StringBuilder(commandLine.Length);
        int i = 0;
        while (i < commandLine.Length)
        {
            if (char.IsWhiteSpace(commandLine[i]))
            {
                result.Append(commandLine[i]);
                i++;
                continue;
            }

            int start = i;
            bool inQuotes = false;
            while (i < commandLine.Length)
            {
                char c = commandLine[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (char.IsWhiteSpace(c) && !inQuotes)
                {
                    break;
                }

                i++;
            }

            string token = commandLine[start..i];
            if (token.StartsWith('-') || token.StartsWith('/'))
            {
                int equals = token.IndexOf('=');
                if (equals > 0)
                {
                    string key = token[..equals];
                    if (IsSensitiveKey(key))
                    {
                        result.Append(key).Append("=***");
                    }
                    else if (token.Contains("://", StringComparison.Ordinal) || token.StartsWith("--url", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Append(RedactUrl(token));
                    }
                    else
                    {
                        result.Append(token);
                    }
                }
                else if (IsSensitiveConnectionString(token))
                {
                    result.Append(RedactConnectionString(token));
                }
                else
                {
                    result.Append(token);
                    int next = SkipWhitespace(commandLine, i);
                    if (next < commandLine.Length && IsSensitiveKey(token) && commandLine[next] != '-')
                    {
                        int valueEnd = ReadTokenEnd(commandLine, next);
                        result.Append(commandLine[i..next]).Append("***");
                        i = valueEnd;
                        continue;
                    }
                }
            }
            else if (token.StartsWith("--", StringComparison.Ordinal) && IsSensitiveKey(token))
            {
                result.Append(token);
            }
            else if (token.Contains("://", StringComparison.Ordinal))
            {
                result.Append(RedactUrl(token));
            }
            else if (token.StartsWith("Password=", StringComparison.OrdinalIgnoreCase) || IsSensitiveConnectionString(token))
            {
                result.Append(RedactConnectionString(token));
            }
            else
            {
                result.Append(token);
            }
        }

        return result.ToString();
    }

    /// <summary>Strips user name, path and command line from a redacted lifecycle copy.</summary>
    public static HistoryProcessLifecycle Redact(HistoryProcessLifecycle lifecycle) =>
        lifecycle with { Path = null, CommandLine = null, UserName = null, IsRedacted = true };

    private static bool IsSensitiveKey(string token)
    {
        string key = token.TrimStart('-', '/');
        for (int i = 0; i < s_sensitiveTokens.Length; i++)
        {
            if (key.Contains(s_sensitiveTokens[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSensitiveConnectionString(string token)
    {
        foreach (string marker in new[] { "password=", "pwd=", "user id=", "uid=", "server=", "data source=" })
        {
            if (token.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string RedactConnectionString(string token)
    {
        var parts = token.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var builder = new StringBuilder(token.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(';');
            }

            string part = parts[i];
            int equals = part.IndexOf('=');
            if (equals > 0 && IsSensitiveKey(part[..equals]))
            {
                builder.Append(part[..equals]).Append("=***");
            }
            else
            {
                builder.Append(part);
            }
        }

        return builder.ToString();
    }

    private static string RedactUrl(string token)
    {
        int scheme = token.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0)
        {
            return token;
        }

        int authorityStart = scheme + 3;
        int pathStart = token.IndexOfAny(['/', '?', '#'], authorityStart);
        if (pathStart < 0)
        {
            return token;
        }

        string prefix = token[..pathStart];
        int at = prefix.LastIndexOf('@');
        if (at > authorityStart)
        {
            int colon = prefix.IndexOf(':', authorityStart, at - authorityStart);
            prefix = colon >= 0
                ? prefix[..(colon + 1)] + "***@" + prefix[(at + 1)..]
                : prefix[..authorityStart] + "***@" + prefix[(at + 1)..];
        }

        string rest = token[pathStart..];
        int query = rest.IndexOf('?');
        if (query < 0)
        {
            return prefix + rest;
        }

        var builder = new StringBuilder(prefix + rest[..query]);
        string queryPart = rest[(query + 1)..];
        int hash = queryPart.IndexOf('#');
        string hashPart = hash >= 0 ? queryPart[hash..] : string.Empty;
        if (hash >= 0)
        {
            queryPart = queryPart[..hash];
        }

        builder.Append('?');
        string[] pairs = queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < pairs.Length; i++)
        {
            if (i > 0)
            {
                builder.Append('&');
            }

            int equals = pairs[i].IndexOf('=');
            if (equals > 0 && IsSensitiveKey(pairs[i][..equals]))
            {
                builder.Append(pairs[i][..equals]).Append("=***");
            }
            else
            {
                builder.Append(pairs[i]);
            }
        }

        builder.Append(hashPart);
        return builder.ToString();
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static int ReadTokenEnd(string text, int start)
    {
        bool inQuotes = false;
        int i = start;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                break;
            }

            i++;
        }

        return i;
    }
}
