using System;
using System.IO;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Display naming shared by the process table, detail sheet, clipboard exports and connections page.
/// Raw executable names stay intact in ProcessRow.Name for identity/rules/commands; friendly names
/// are presentation only and fall back to the raw name when metadata is unavailable.
/// </summary>
internal static class ProcessNameUi
{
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
            exe = Path.GetFileName(path);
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

    public static string ConnectionTitle(ConnectionInfo connection) =>
        !string.IsNullOrWhiteSpace(connection.ProcessApplicationName)
            ? connection.ProcessApplicationName!
            : !string.IsNullOrWhiteSpace(connection.ProcessDisplayName)
                ? connection.ProcessDisplayName!
                : connection.ProcessName;

    public static string? ConnectionSubtitle(ConnectionInfo connection)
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
            return exe + " · " + connection.ProcessPath;
        }

        if (showExe)
        {
            return exe;
        }

        return string.IsNullOrWhiteSpace(connection.ProcessPath) ? null : connection.ProcessPath;
    }
}
