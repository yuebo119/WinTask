using System;
using System.IO;

namespace WinTask.Storage;

/// <summary>Local data layout under %LOCALAPPDATA%\WinTask. History/SQLite implementation is scheduled for 0.3.0.</summary>
public static class StoragePaths
{
    public static string RootDirectory
    {
        get
        {
            // Prefer the environment variable on Windows: GetFolderPath loads shell32/windows.storage.
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(local))
            {
                local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }

            return Path.Combine(local, "WinTask");
        }
    }

    public static string SettingsFile => Path.Combine(RootDirectory, "settings.json");

    public static string SettingsCorruptBackupFile => Path.Combine(RootDirectory, "settings.json.corrupt");

    public static string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public static string LogFile => Path.Combine(LogsDirectory, "wintask.log");

    public static string HistoryDirectory => Path.Combine(RootDirectory, "history");

    public static string HistoryDatabaseFile => Path.Combine(HistoryDirectory, "history.sqlite");

    public static void EnsureRootDirectory()
    {
        Directory.CreateDirectory(RootDirectory);
    }

    public static void EnsureLogsDirectory()
    {
        Directory.CreateDirectory(LogsDirectory);
    }
}
