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
    /// inline connection-string secrets and URL credentials/query values. Handles quoted tokens
    /// and values beginning with '-' without dropping the surrounding tokenizer state.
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
            char quote = token.Length >= 2 && (token[0] == '"' || token[0] == '\'') && token[^1] == token[0]
                ? token[0]
                : '\0';
            string inner = quote != '\0' ? token[1..^1] : token;
            string redacted = RedactToken(inner);
            result.Append(quote != '\0' ? quote + redacted + quote : redacted);

            // A sensitive switch followed by a separate value token redacts that value even when
            // the value itself starts with '-' (e.g. `--password -secret`).
            if (IsOptionToken(inner) && inner.IndexOf('=') < 0 && IsSensitiveKey(inner))
            {
                int next = SkipWhitespace(commandLine, i);
                if (next < commandLine.Length)
                {
                    int valueEnd = ReadTokenEnd(commandLine, next);
                    result.Append(commandLine[i..next]).Append("***");
                    i = valueEnd;
                }
            }
        }

        return result.ToString();
    }

    /// <summary>Strips user name, path and command line from a redacted lifecycle copy.</summary>
    public static HistoryProcessLifecycle Redact(HistoryProcessLifecycle lifecycle) =>
        lifecycle with { Path = null, CommandLine = null, UserName = null, IsRedacted = true };

    private static string RedactToken(string token)
    {
        if (IsOptionToken(token))
        {
            int equals = token.IndexOf('=');
            if (equals > 0)
            {
                string key = token[..equals];
                string value = token[(equals + 1)..];
                if (IsSensitiveKey(key))
                {
                    return key + "=***";
                }

                if (value.Contains("://", StringComparison.Ordinal))
                {
                    return key + "=" + RedactUrl(value);
                }

                return token;
            }

            return IsSensitiveConnectionString(token) ? RedactConnectionString(token) : token;
        }

        if (token.Contains("://", StringComparison.Ordinal))
        {
            return RedactUrl(token);
        }

        return IsSensitiveConnectionString(token) ? RedactConnectionString(token) : token;
    }

    private static bool IsOptionToken(string token) => token.StartsWith('-') || token.StartsWith('/');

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
        var builder = new StringBuilder(token.Length);
        int i = 0;
        while (i < token.Length)
        {
            int keyStart = i;
            int equals = token.IndexOf('=', i);
            if (equals < 0)
            {
                builder.Append(token, i, token.Length - i);
                break;
            }

            int semicolon = token.IndexOf(';', i);
            if (semicolon >= 0 && semicolon < equals)
            {
                builder.Append(token, i, semicolon - i + 1);
                i = semicolon + 1;
                continue;
            }

            string key = token[keyStart..equals].Trim().Trim('"', '\'');
            builder.Append(token, keyStart, equals - keyStart + 1);
            int valueStart = equals + 1;
            int valueEnd = FindSegmentEnd(token, valueStart);
            if (IsSensitiveKey(key))
            {
                builder.Append("***");
            }
            else
            {
                builder.Append(token, valueStart, valueEnd - valueStart);
            }

            i = valueEnd;
            if (i < token.Length && token[i] == ';')
            {
                builder.Append(';');
                i++;
            }
        }

        return builder.ToString();
    }

    private static int FindSegmentEnd(string text, int start)
    {
        bool inQuotes = false;
        char quote = '\0';
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == quote)
                {
                    inQuotes = false;
                }
            }
            else if (c == '"' || c == '\'')
            {
                inQuotes = true;
                quote = c;
            }
            else if (c == ';')
            {
                return i;
            }
        }

        return text.Length;
    }

    private static string RedactUrl(string token)
    {
        int scheme = token.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0)
        {
            return token;
        }

        int authorityStart = scheme + 3;
        int authorityEnd = token.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0)
        {
            authorityEnd = token.Length;
        }

        string authority = token[authorityStart..authorityEnd];
        int at = authority.LastIndexOf('@');
        string redactedAuthority = authority;
        if (at >= 0)
        {
            string userInfo = authority[..at];
            int colon = userInfo.IndexOf(':');
            redactedAuthority = (colon >= 0 ? userInfo[..(colon + 1)] + "***" : "***") + "@" + authority[(at + 1)..];
        }

        string prefix = token[..authorityStart] + redactedAuthority;
        string rest = token[authorityEnd..];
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
