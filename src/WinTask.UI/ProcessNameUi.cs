using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>
/// Display naming shared by the process table, detail sheet, clipboard exports and connections page.
/// Raw executable names stay intact in ProcessRow.Name for identity/rules/commands; friendly names
/// are presentation only and fall back to the raw name when metadata is unavailable.
/// </summary>
internal static class ProcessNameUi
{
    private const int FileNameCacheLimit = 1024;
    private static readonly Lock s_fileNameGate = new();
    private static readonly Dictionary<string, string> s_fileNameByPath = new(StringComparer.OrdinalIgnoreCase);

    private static string? CachedFileName(string path)
    {
        lock (s_fileNameGate)
        {
            if (s_fileNameByPath.TryGetValue(path, out string? cached))
            {
                return cached.Length == 0 ? null : cached;
            }
        }

        string? name = Path.GetFileName(path);
        string stored = string.IsNullOrWhiteSpace(name) ? string.Empty : name;
        lock (s_fileNameGate)
        {
            if (s_fileNameByPath.Count >= FileNameCacheLimit)
            {
                s_fileNameByPath.Clear();
            }

            s_fileNameByPath[path] = stored;
        }

        return stored.Length == 0 ? null : stored;
    }

    public static string Title(ProcessRowView row) => Title(row.DisplayName, row.Name);

    public static string Title(ProcessRow row) => Title(row.DisplayName, row.Name);

    public static string Title(string? displayName, string rawName) =>
        !string.IsNullOrWhiteSpace(displayName) ? displayName! : rawName;

    public static string? ExeHint(ProcessRowView row) => ExeHint(row.Path, row.Name, Title(row));

    public static string? ExeHint(ProcessRow row) => ExeHint(row.Path, row.Name, Title(row));

    public static string? ExeHint(string? path, string rawName, string title)
    {
        string? exe = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            exe = CachedFileName(path);
        }

        if (string.IsNullOrWhiteSpace(exe)
            && rawName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exe = rawName;
        }

        if (string.IsNullOrWhiteSpace(exe)
            || string.Equals(exe, title, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return exe;
    }

    public static string AccessibleName(ProcessRowView row)
    {
        string title = Title(row);
        string? hint = ExeHint(row);
        return string.IsNullOrEmpty(hint) ? title : title + " (" + hint + ")";
    }

    public static string AccessibleName(ProcessRow row)
    {
        string title = Title(row);
        string? hint = ExeHint(row);
        return string.IsNullOrEmpty(hint) ? title : title + " (" + hint + ")";
    }

    /// <summary>
    /// Explains non-obvious search hits (for example a group whose main process matched through its
    /// command line). Name hits are omitted because the visible title already shows the match.
    /// </summary>
    public static string? SearchHint(ProcessViewRow viewRow, string? search)
    {
        if (viewRow.SearchMatchField is ProcessSearchMatchField.None or ProcessSearchMatchField.Name)
        {
            return null;
        }

        string query = (search ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            return null;
        }

        return viewRow.SearchMatchField switch
        {
            ProcessSearchMatchField.Status => Loc.T(string.Create(CultureInfo.InvariantCulture, $"状态包含 {query}")),
            ProcessSearchMatchField.Pid => Loc.T(string.Create(CultureInfo.InvariantCulture, $"PID 包含 {query}")),
            ProcessSearchMatchField.Path => Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径包含 {query}")),
            ProcessSearchMatchField.CommandLine => Loc.T(string.Create(CultureInfo.InvariantCulture, $"命令行包含 {query}")),
            ProcessSearchMatchField.UserName => Loc.T(string.Create(CultureInfo.InvariantCulture, $"用户名包含 {query}")),
            ProcessSearchMatchField.Publisher => Loc.T(string.Create(CultureInfo.InvariantCulture, $"发布者包含 {query}")),
            ProcessSearchMatchField.GpuEngine => Loc.T(string.Create(CultureInfo.InvariantCulture, $"GPU 引擎包含 {query}")),
            _ => null,
        };
    }

    public static string ConnectionTitle(ConnectionInfo connection) =>
        !string.IsNullOrWhiteSpace(connection.ProcessApplicationName)
            ? connection.ProcessApplicationName!
            : !string.IsNullOrWhiteSpace(connection.ProcessDisplayName)
                ? connection.ProcessDisplayName!
                : connection.ProcessName;

    public static string? ConnectionSubtitle(ConnectionInfo connection, bool showSensitive = true)
    {
        string title = ConnectionTitle(connection);
        string? exe = !string.IsNullOrWhiteSpace(connection.ProcessPath) ? Path.GetFileName(connection.ProcessPath) : null;
        if (string.IsNullOrWhiteSpace(exe) && connection.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exe = connection.ProcessName;
        }

        bool showExe = !string.IsNullOrWhiteSpace(exe) && !string.Equals(exe, title, StringComparison.OrdinalIgnoreCase);
        if (showExe && !string.IsNullOrWhiteSpace(connection.ProcessPath))
        {
            return showSensitive ? exe + " · " + connection.ProcessPath : exe;
        }

        if (showExe)
        {
            return exe;
        }

        return string.IsNullOrWhiteSpace(connection.ProcessPath) ? null : SensitiveDisplay.Text(showSensitive, connection.ProcessPath);
    }
}
