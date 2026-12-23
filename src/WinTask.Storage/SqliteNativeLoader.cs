using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace WinTask.Storage;

/// <summary>
/// Loads the embedded e_sqlite3 native library so the NativeAOT single-file exe does not depend on a
/// side-by-side DLL. Development and test runs use the copy produced by the package next to the app.
/// </summary>
internal static class SqliteNativeLoader
{
    internal const string ResourceName = "WinTask.Storage.Native.e_sqlite3.dll";
    internal const string NativeFileName = "e_sqlite3.dll";
    private static readonly object s_gate = new();
    private static nint s_libraryHandle;
    private static bool s_loaded;

    private static byte[]? s_embeddedHash;

    internal static nint LibraryHandle => Volatile.Read(ref s_libraryHandle);

    internal static string GetEmbeddedHashHex() => Convert.ToHexStringLower(GetEmbeddedHash());

    private static byte[] GetEmbeddedHash()
    {
        byte[]? cached = Volatile.Read(ref s_embeddedHash);
        if (cached is not null)
        {
            return cached;
        }

        using Stream? resource = typeof(SqliteNativeLoader).Assembly.GetManifestResourceStream(ResourceName);
        if (resource is null)
        {
            throw new InvalidOperationException("未找到内嵌的 SQLite 原生库");
        }

        byte[] hash = SHA256.HashData(resource);
        return Interlocked.CompareExchange(ref s_embeddedHash, hash, null) ?? hash;
    }

    public static void EnsureLoaded()
    {
        if (Volatile.Read(ref s_loaded))
        {
            return;
        }

        lock (s_gate)
        {
            if (s_loaded)
            {
                return;
            }

            string? sideBySide = FindSideBySide();
            s_libraryHandle = sideBySide is not null
                ? NativeLibrary.Load(sideBySide)
                : NativeLibrary.Load(ExtractEmbedded());
            s_loaded = true;
        }
    }

    private static string? FindSideBySide()
    {
        string baseDirectory = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDirectory, NativeFileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        string ridPath = Path.Combine(baseDirectory, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", NativeFileName);
        return File.Exists(ridPath) ? ridPath : null;
    }

    private static string ExtractEmbedded()
    {
        Assembly assembly = typeof(SqliteNativeLoader).Assembly;
        byte[] expectedHash = GetEmbeddedHash();
        string directory = Path.Combine(StoragePaths.RootDirectory, "native", Convert.ToHexStringLower(expectedHash));
        string target = Path.Combine(directory, NativeFileName);
        if (HashMatches(target, expectedHash))
        {
            return target;
        }

        Directory.CreateDirectory(directory);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (Stream? resource = assembly.GetManifestResourceStream(ResourceName))
            {
                if (resource is null)
                {
                    throw new InvalidOperationException("未找到内嵌的 SQLite 原生库");
                }

                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    resource.CopyTo(output);
                }
            }

            if (!HashMatches(temp, expectedHash))
            {
                throw new InvalidOperationException("内嵌的 SQLite 原生库校验失败");
            }

            try
            {
                File.Move(temp, target, overwrite: true);
            }
            catch (IOException) when (HashMatches(target, expectedHash))
            {
                // Another process extracted the same verified file concurrently.
            }

            return target;
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A leftover temp file is harmless; the verified target is already in place.
                }
            }
        }
    }

    private static bool HashMatches(string path, byte[] expectedHash)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] actualHash = SHA256.HashData(stream);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
