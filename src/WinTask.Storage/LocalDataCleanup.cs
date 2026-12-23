using System;
using System.IO;

namespace WinTask.Storage;

/// <summary>
/// Startup housekeeping for bounded local data: removes stale atomic-write temp files and obsolete
/// extracted SQLite native library directories. Best effort; failures never block startup.
/// </summary>
public static class LocalDataCleanup
{
    /// <summary>Temp files younger than this may belong to an in-flight write and are kept.</summary>
    public static readonly TimeSpan StaleTempFileAge = TimeSpan.FromHours(1);

    public static (int TempFilesRemoved, int NativeVersionsRemoved) RunOnStartup() =>
        RunOnStartup(StoragePaths.RootDirectory, DateTime.UtcNow);

    internal static (int TempFilesRemoved, int NativeVersionsRemoved) RunOnStartup(string rootDirectory, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return (0, 0);
        }

        DateTime cutoff = utcNow - StaleTempFileAge;
        int tempFiles = CleanupStaleTempFiles(rootDirectory, cutoff);
        int nativeVersions = CleanupObsoleteNativeVersions(rootDirectory);
        return (tempFiles, nativeVersions);
    }

    private static int CleanupStaleTempFiles(string rootDirectory, DateTime cutoff)
    {
        int removed = 0;
        try
        {
            foreach (string path in Directory.EnumerateFiles(rootDirectory, "*.tmp-*", SearchOption.TopDirectoryOnly))
            {
                if (TryDeleteIfOlder(path, cutoff))
                {
                    removed++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; startup must continue.
        }

        string nativeRoot = Path.Combine(rootDirectory, "native");
        try
        {
            if (!Directory.Exists(nativeRoot))
            {
                return removed;
            }

            foreach (string directory in Directory.EnumerateDirectories(nativeRoot))
            {
                if (IsReparsePoint(directory))
                {
                    continue;
                }

                foreach (string path in Directory.EnumerateFiles(directory, "*.tmp", SearchOption.TopDirectoryOnly))
                {
                    if (TryDeleteIfOlder(path, cutoff))
                    {
                        removed++;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; startup must continue.
        }

        return removed;
    }

    private static int CleanupObsoleteNativeVersions(string rootDirectory)
    {
        string nativeRoot = Path.Combine(rootDirectory, "native");
        if (!Directory.Exists(nativeRoot))
        {
            return 0;
        }

        string currentHash;
        try
        {
            currentHash = SqliteNativeLoader.GetEmbeddedHashHex();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        int removed = 0;
        try
        {
            foreach (string directory in Directory.EnumerateDirectories(nativeRoot))
            {
                string name = Path.GetFileName(directory);
                if (name.Length != 64 || !IsHex(name) || string.Equals(name, currentHash, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (IsReparsePoint(directory))
                {
                    continue;
                }

                try
                {
                    Directory.Delete(directory, recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Another process may still have the old native library loaded; retry on a later startup.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; startup must continue.
        }

        return removed;
    }

    private static bool TryDeleteIfOlder(string path, DateTime cutoff)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(path) >= cutoff)
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsReparsePoint(string directory)
    {
        try
        {
            return (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsHex(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F')))
            {
                return false;
            }
        }

        return true;
    }
}
