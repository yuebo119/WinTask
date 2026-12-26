using System;
using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

internal static unsafe partial class NativeMethods
{
    // ---- user32 window ownership helpers ----
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetClassNameW(nint window, char* buffer, int maxCount);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

    // ---- kernel32 package identity ----
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetPackageFullName(nint processHandle, ref uint packageFullNameLength, char* packageFullName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetPackageFamilyName(nint processHandle, ref uint packageFamilyNameLength, char* packageFamilyName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetApplicationUserModelId(nint processHandle, ref uint applicationUserModelIdLength, char* applicationUserModelId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int IsProcessCritical(nint processHandle, out int critical);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetPackagePathByFullName(string packageFullName, ref uint pathLength, char* path);

    // ---- wintrust catalog verification ----
    [LibraryImport("wintrust.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int CryptCATAdminAcquireContext2(out nint hCatAdmin, Guid* pgSubsystem, string? hashAlgorithm, nint strongHashPolicy, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    internal static partial int CryptCATAdminReleaseContext(nint hCatAdmin, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    internal static partial int CryptCATAdminCalcHashFromFileHandle2(nint hCatAdmin, nint hFile, ref uint hashLength, byte* hash, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    internal static partial nint CryptCATAdminEnumCatalogFromHash(nint hCatAdmin, byte* hash, uint hashLength, uint flags, ref nint previousCatalogInfo);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    internal static partial int CryptCATCatalogInfoFromContext(nint hCatInfo, ref CatalogInfo catalogInfo, uint flags);

    [LibraryImport("wintrust.dll", SetLastError = true)]
    internal static partial int CryptCATAdminReleaseCatalogContext(nint hCatAdmin, nint hCatInfo, uint flags);
}
