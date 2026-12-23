using System;
using System.Collections.Generic;
using System.IO;

namespace WinTask.Storage;

/// <summary>
/// Startup housekeeping for bounded local data: removes stale atomic-write temp files and obsolete
/// extracted SQLite native library directories. Only exact WinTask-owned names are touched; failures
/// never block startup.
/// </summary>
public static class LocalDataCleanup
{
    /// <summary>Temp files younger than this may belong to an in-flight write and are kept.</summary>
    public static readonly TimeSpan StaleTempFileAge = TimeSpan.FromHours(1);

    private const int GuidHexLength = 32;
    private const int Sha256HexLength = 64;
    private static readonly string[] s_atomicWriteTargets = ["settings.json", "rules.json"];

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
            foreach (string path in Directory.EnumerateFiles(rootDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                if (IsAtomicWriteTempFile(Path.GetFileName(path)) && !IsReparsePoint(path) && TryDeleteIfOlder(path, cutoff))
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
        if (!IsRealDirectory(nativeRoot))
        {
            return removed;
        }

        try
        {
            foreach (string directory in Directory.EnumerateDirectories(nativeRoot, "*", SearchOption.TopDirectoryOnly))
            {
                if (IsReparsePoint(directory))
                {
                    continue;
                }

                foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (IsNativeTempFile(Path.GetFileName(path)) && !IsReparsePoint(path) && TryDeleteIfOlder(path, cutoff))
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
        if (!IsRealDirectory(nativeRoot))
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
            foreach (string directory in Directory.EnumerateDirectories(nativeRoot, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(directory);
                if (name.Length != Sha256HexLength || !IsLowerHex(name) || string.Equals(name, currentHash, StringComparison.Ordinal) || IsReparsePoint(directory))
                {
                    continue;
                }

                if (TryDeleteNativeVersionDirectory(directory))
                {
                    removed++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; startup must continue.
        }

        return removed;
    }

    private static bool TryDeleteNativeVersionDirectory(string directory)
    {
        try
        {
            var files = new List<string>();
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if (Directory.Exists(entry) || IsReparsePoint(entry))
                {
                    return false;
                }

                string fileName = Path.GetFileName(entry);
                if (!string.Equals(fileName, SqliteNativeLoader.NativeFileName, StringComparison.Ordinal) && !IsNativeTempFile(fileName))
                {
                    return false;
                }

                files.Add(entry);
            }

            foreach (string file in files)
            {
                File.Delete(file);
            }

            Directory.Delete(directory, recursive: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsAtomicWriteTempFile(string fileName)
    {
        for (int i = 0; i < s_atomicWriteTargets.Length; i++)
        {
            string prefix = s_atomicWriteTargets[i] + ".tmp-";
            if (fileName.Length == prefix.Length + GuidHexLength
                && fileName.StartsWith(prefix, StringComparison.Ordinal)
                && IsLowerHex(fileName.AsSpan(prefix.Length)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNativeTempFile(string fileName)
    {
        string prefix = SqliteNativeLoader.NativeFileName + ".";
        const string suffix = ".tmp";
        return fileName.Length == prefix.Length + GuidHexLength + suffix.Length
            && fileName.StartsWith(prefix, StringComparison.Ordinal)
            && fileName.EndsWith(suffix, StringComparison.Ordinal)
            && IsLowerHex(fileName.AsSpan(prefix.Length, GuidHexLength));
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

    private static bool IsRealDirectory(string path)
    {
        try
        {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsLowerHex(ReadOnlySpan<char> value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
