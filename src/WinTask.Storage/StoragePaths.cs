using System;
using System.IO;

namespace WinTask.Storage;

/// <summary>Reserved local data layout. History/SQLite implementation is scheduled for 0.3.0.</summary>
public static class StoragePaths
{
    public static string RootDirectory
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "WinTask");
        }
    }

    public static string SettingsFile => Path.Combine(RootDirectory, "settings.json");

    public static string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public static string HistoryDirectory => Path.Combine(RootDirectory, "history");
}
