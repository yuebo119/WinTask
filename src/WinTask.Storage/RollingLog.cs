using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WinTask.Storage;

public enum LogLevel
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// Redacts sensitive fragments before they reach local logs or diagnostics exports:
/// file paths, URL query strings, credentials and command-line secret switches.
/// </summary>
public static partial class LogRedactor
{
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = s_windowsPath.Replace(text, "<path>");
        result = s_uncPath.Replace(result, "<path>");
        result = s_urlQuery.Replace(result, "$1?<redacted>");
        result = s_secretSwitch.Replace(result, "$1<redacted>");
        result = s_passwordAssignment.Replace(result, "$1<redacted>");
        return result;
    }

    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\\\s""']+\\)*[^\\\s""']*", RegexOptions.CultureInvariant)]
    private static partial Regex s_windowsPath { get; }

    [GeneratedRegex(@"\\\\[A-Za-z0-9_.-]+\\[^\s""']*", RegexOptions.CultureInvariant)]
    private static partial Regex s_uncPath { get; }

    [GeneratedRegex(@"(https?://[^\s?]+)\?[^\s]*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex s_urlQuery { get; }

    [GeneratedRegex(@"(--(?:password|token|secret|apikey|api-key|key)\s+)(\S+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex s_secretSwitch { get; }

    [GeneratedRegex(@"((?:password|pwd|token|secret|apikey)\s*=\s*)(\S+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex s_passwordAssignment { get; }
}

/// <summary>
/// Local rolling log: 10 MB per file, three files total, current-user directory, redacted lines only.
/// Never records command lines, user names, URL parameters or full file paths.
/// </summary>
public sealed class RollingLog
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxFiles = 3;

    private readonly Lock _gate = new();
    private readonly string _logFilePath;
    private readonly long _maxBytes;
    private readonly int _maxFiles;

    public RollingLog(string? logFilePath = null, long maxBytes = MaxFileBytes, int maxFiles = MaxFiles)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFiles, 1);
        _logFilePath = logFilePath ?? StoragePaths.LogFile;
        _maxBytes = maxBytes;
        _maxFiles = maxFiles;
    }

    public string FilePath => _logFilePath;

    public void Info(string category, string message, string? errorCode = null) =>
        Write(LogLevel.Info, category, message, errorCode);

    public void Warning(string category, string message, string? errorCode = null) =>
        Write(LogLevel.Warning, category, message, errorCode);

    public void Error(string category, string message, string? errorCode = null) =>
        Write(LogLevel.Error, category, message, errorCode);

    public void Write(LogLevel level, string category, string message, string? errorCode = null)
    {
        string line = Format(DateTimeOffset.UtcNow, level, category, message, errorCode);
        lock (_gate)
        {
            try
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(_logFilePath));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                RotateIfNeeded();
                File.AppendAllText(_logFilePath, line, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging failures must never crash the app.
            }
        }
    }

    public string Format(DateTimeOffset timestamp, LogLevel level, string category, string message, string? errorCode)
    {
        string safeCategory = SanitizeToken(category);
        string safeMessage = LogRedactor.Redact(message).Replace('\r', ' ').Replace('\n', ' ');
        string suffix = string.IsNullOrEmpty(errorCode) ? string.Empty : " code=" + SanitizeToken(errorCode);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{timestamp.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ} [{level}] {safeCategory}: {safeMessage}{suffix}\n");
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath))
        {
            return;
        }

        var info = new FileInfo(_logFilePath);
        if (info.Length < _maxBytes)
        {
            return;
        }

        for (int i = _maxFiles - 1; i >= 1; i--)
        {
            string from = i == 1 ? _logFilePath : ArchivePath(i - 1);
            string to = ArchivePath(i);
            if (File.Exists(to))
            {
                File.Delete(to);
            }

            if (File.Exists(from))
            {
                File.Move(from, to);
            }
        }
    }

    private string ArchivePath(int index) => _logFilePath + "." + index.ToString(CultureInfo.InvariantCulture);

    private static string SanitizeToken(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "general";
        }

        foreach (char c in value)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('.' or '-' or '_'))
            {
                return "invalid";
            }
        }

        return value;
    }
}
