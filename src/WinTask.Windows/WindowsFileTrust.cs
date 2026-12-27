using System;
using System.IO;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal enum FileTrustKind
{
    None = 0,
    Embedded = 1,
    Catalog = 2,
    Unknown = 3,
}

internal readonly record struct FileTrustResult(
    bool? IsSigned,
    bool IsValid,
    string? Signer,
    string? Reason,
    FileTrustKind Kind)
{
    public static FileTrustResult Unsigned { get; } = new(false, false, null, null, FileTrustKind.None);

    public static FileTrustResult Unknown(string reason) => new(null, false, null, reason, FileTrustKind.Unknown);
}

/// <summary>
/// Shared offline file signature verification used by process metadata, detail signature/hash,
/// startup entries, services and explicitly strict security callers. Embedded Authenticode is
/// always verified first; only a missing embedded signature may fall back to a Windows Catalog,
/// and callers such as update/IFEO/elevation verification can keep the stricter embedded-only policy.
/// </summary>
internal static unsafe class WindowsFileTrust
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);
    private const int ErrorInsufficientBuffer = 122;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWriteDelete = 0x00000007;
    private const uint OpenExisting = 3;
    private const uint FileFlagSequentialScan = 0x08000000;
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdChoiceCatalog = 2;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdProvFlags = 0x00001000 | 0x00000010;
    private const int MaxHashLength = 256;
    private const int CatalogPathChars = 260;
    private static readonly Guid ActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    // WinVerifyTrust requires a mutable GUID pointer; callers copy this template to a local.

    internal static FileTrustResult Verify(string? filePath, bool allowCatalog = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return FileTrustResult.Unknown("文件不存在或不可访问");
        }

        FileTrustResult embedded = VerifyEmbedded(filePath);
        if (embedded.Kind != FileTrustKind.None || !allowCatalog)
        {
            return embedded;
        }

        return VerifyCatalog(filePath);
    }

    private static FileTrustResult VerifyEmbedded(string filePath)
    {
        fixed (char* pathPtr = filePath)
        {
            var fileInfo = new WintrustFileInfo
            {
                CbStruct = (uint)sizeof(WintrustFileInfo),
                FilePath = pathPtr,
                FileHandle = 0,
                KnownSubject = 0,
            };
            var data = new WintrustData
            {
                CbStruct = (uint)sizeof(WintrustData),
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                StateAction = WtdStateActionVerify,
                ProvFlags = WtdProvFlags,
            };
            data.Union.File = &fileInfo;
            Guid action = ActionGenericVerifyV2;
            int hr = 0;
            string? signer = null;
            try
            {
                hr = NativeMethods.WinVerifyTrust(0, &action, &data);
                if (data.WvtStateData != 0)
                {
                    signer = TryReadSigner(data.WvtStateData);
                }
            }
            finally
            {
                CloseTrustState(&data, &action);
            }

            if (hr == 0)
            {
                return new FileTrustResult(true, true, signer, null, FileTrustKind.Embedded);
            }

            if (hr == TrustENoSignature)
            {
                // Missing embedded signature: allow catalog fallback unless the caller is strict.
                return FileTrustResult.Unsigned;
            }

            if (hr == TrustESubjectFormUnknown || hr == TrustEProviderUnknown)
            {
                return FileTrustResult.Unsigned;
            }

            return new FileTrustResult(
                null,
                false,
                signer,
                "签名无效或不受信任（0x" + hr.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "）",
                FileTrustKind.Embedded);
        }
    }

    private static FileTrustResult VerifyCatalog(string filePath)
    {
        string? unavailableReason = null;
        bool sawNoCatalog = false;
        foreach (string hashAlgorithm in new[] { "SHA256", "SHA1" })
        {
            (CatalogAttempt Outcome, FileTrustResult Result, string? Reason) attempt = VerifyCatalogWithAlgorithm(filePath, hashAlgorithm);
            if (attempt.Outcome == CatalogAttempt.Valid || attempt.Outcome == CatalogAttempt.Invalid)
            {
                return attempt.Result;
            }

            if (attempt.Outcome == CatalogAttempt.NoCatalog)
            {
                sawNoCatalog = true;
            }
            else
            {
                unavailableReason ??= attempt.Reason;
            }
        }

        if (sawNoCatalog)
        {
            return FileTrustResult.Unsigned;
        }

        return FileTrustResult.Unknown(unavailableReason ?? "无法验证 Catalog 签名");
    }

    private static (CatalogAttempt Outcome, FileTrustResult Result, string? Reason) VerifyCatalogWithAlgorithm(string filePath, string hashAlgorithm)
    {
        nint catAdmin = 0;
        try
        {
            if (NativeMethods.CryptCATAdminAcquireContext2(out catAdmin, null, hashAlgorithm, 0, 0) == 0 || catAdmin == 0)
            {
                int error = Marshal.GetLastWin32Error();
                return (CatalogAttempt.Unavailable, default, "无法创建 Catalog 校验上下文（" + error.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "）");
            }

            if (!ComputeCatalogHash(filePath, catAdmin, out byte[] hash, out string? hashError))
            {
                return (CatalogAttempt.Unavailable, default, hashError);
            }

            nint fileHandle = OpenReadHandle(filePath);
            if (fileHandle == 0)
            {
                return (CatalogAttempt.Unavailable, default, "无法打开文件以校验 Catalog 签名");
            }

            try
            {
                nint previousCatalog = 0;
                fixed (byte* hashPtr = hash)
                {
                    nint catalogInfoHandle = NativeMethods.CryptCATAdminEnumCatalogFromHash(
                        catAdmin,
                        hashPtr,
                        (uint)hash.Length,
                        0,
                        ref previousCatalog);
                    if (catalogInfoHandle == 0)
                    {
                        return (CatalogAttempt.NoCatalog, default, null);
                    }

                    try
                    {
                        var catalogInfo = new CatalogInfo { CbStruct = (uint)sizeof(CatalogInfo) };
                        if (NativeMethods.CryptCATCatalogInfoFromContext(catalogInfoHandle, ref catalogInfo, 0) == 0)
                        {
                            return (CatalogAttempt.Unavailable, default, "无法读取匹配的 Catalog 信息");
                        }

                        string catalogPath = FixedUtf16(catalogInfo.CatalogFile, CatalogPathChars);
                        if (string.IsNullOrWhiteSpace(catalogPath))
                        {
                            return (CatalogAttempt.Unavailable, default, "Catalog 路径为空");
                        }

                        int hr = VerifyCatalogMember(catalogPath, filePath, fileHandle, hash, catAdmin, out string? signer);
                        if (hr == 0)
                        {
                            return (
                                CatalogAttempt.Valid,
                                new FileTrustResult(true, true, signer, null, FileTrustKind.Catalog),
                                null);
                        }

                        return (
                            CatalogAttempt.Invalid,
                            new FileTrustResult(
                                null,
                                false,
                                signer,
                                "Catalog 签名无效或不受信任（0x" + hr.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "）",
                                FileTrustKind.Catalog),
                            null);
                    }
                    finally
                    {
                        _ = NativeMethods.CryptCATAdminReleaseCatalogContext(catAdmin, catalogInfoHandle, 0);
                    }
                }
            }
            finally
            {
                _ = NativeMethods.CloseHandle(fileHandle);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or IOException or UnauthorizedAccessException or SEHException)
        {
            return (CatalogAttempt.Unavailable, default, "Catalog 校验不可用（" + ex.GetType().Name + "）");
        }
        finally
        {
            if (catAdmin != 0)
            {
                _ = NativeMethods.CryptCATAdminReleaseContext(catAdmin, 0);
            }
        }
    }

    private static bool ComputeCatalogHash(
        string filePath,
        nint catAdmin,
        out byte[] hash,
        out string? error)
    {
        hash = [];
        error = null;
        byte* firstBuffer = stackalloc byte[128];
        uint length = 128;
        nint handle = OpenReadHandle(filePath);
        if (handle == 0)
        {
            error = "无法打开文件以计算 Catalog 哈希";
            return false;
        }

        bool ok;
        int lastError;
        try
        {
            ok = NativeMethods.CryptCATAdminCalcHashFromFileHandle2(catAdmin, handle, ref length, firstBuffer, 0) != 0;
            lastError = ok ? 0 : Marshal.GetLastWin32Error();
        }
        finally
        {
            _ = NativeMethods.CloseHandle(handle);
        }

        if (ok && length > 0 && length <= 128)
        {
            hash = new byte[length];
            Marshal.Copy((nint)firstBuffer, hash, 0, (int)length);
            return true;
        }

        if (lastError == ErrorInsufficientBuffer && length > 128 && length <= MaxHashLength)
        {
            byte[] retryBuffer = new byte[length];
            nint retryHandle = OpenReadHandle(filePath);
            if (retryHandle == 0)
            {
                error = "无法重新打开文件以计算 Catalog 哈希";
                return false;
            }

            uint retryLength = length;
            try
            {
                fixed (byte* retryPtr = retryBuffer)
                {
                    ok = NativeMethods.CryptCATAdminCalcHashFromFileHandle2(catAdmin, retryHandle, ref retryLength, retryPtr, 0) != 0;
                }

                lastError = ok ? 0 : Marshal.GetLastWin32Error();
            }
            finally
            {
                _ = NativeMethods.CloseHandle(retryHandle);
            }

            if (ok && retryLength > 0 && retryLength <= retryBuffer.Length)
            {
                hash = new byte[retryLength];
                Array.Copy(retryBuffer, hash, (int)retryLength);
                return true;
            }
        }

        error = "无法计算 Catalog 文件哈希（" + lastError.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "）";
        return false;
    }

    private static nint OpenReadHandle(string filePath)
    {
        nint handle = NativeMethods.CreateFileW(
            filePath,
            GenericRead,
            FileShareReadWriteDelete,
            0,
            OpenExisting,
            FileFlagSequentialScan,
            0);
        return handle == new nint(-1) ? 0 : handle;
    }

    private static int VerifyCatalogMember(
        string catalogPath,
        string memberPath,
        nint memberHandle,
        byte[] hash,
        nint catAdmin,
        out string? signer)
    {
        signer = null;
        fixed (char* catalogPtr = catalogPath)
        fixed (char* memberPtr = memberPath)
        fixed (byte* hashPtr = hash)
        {
            var catalogInfo = new WintrustCatalogInfo
            {
                CbStruct = (uint)sizeof(WintrustCatalogInfo),
                CatalogVersion = 0,
                CatalogFilePath = catalogPtr,
                MemberTag = null,
                MemberFilePath = memberPtr,
                MemberFile = memberHandle,
                CalculatedFileHash = hashPtr,
                CalculatedFileHashLength = (uint)hash.Length,
                CatalogContext = 0,
                CatAdmin = catAdmin,
            };
            var data = new WintrustData
            {
                CbStruct = (uint)sizeof(WintrustData),
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceCatalog,
                StateAction = WtdStateActionVerify,
                ProvFlags = WtdProvFlags,
            };
            data.Union.Catalog = &catalogInfo;
            Guid action = ActionGenericVerifyV2;
            int hr = 0;
            try
            {
                hr = NativeMethods.WinVerifyTrust(0, &action, &data);
                if (data.WvtStateData != 0)
                {
                    signer = TryReadSigner(data.WvtStateData);
                }
            }
            finally
            {
                CloseTrustState(&data, &action);
            }

            return hr;
        }
    }

    private static void CloseTrustState(WintrustData* data, Guid* action)
    {
        if (data->WvtStateData == 0)
        {
            return;
        }

        data->StateAction = WtdStateActionClose;
        _ = NativeMethods.WinVerifyTrust(0, action, data);
        data->WvtStateData = 0;
    }

    private static string FixedUtf16(char* buffer, int maxChars)
    {
        int length = 0;
        while (length < maxChars && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? string.Empty : new string(buffer, 0, length);
    }

    private static string? TryReadSigner(nint stateData)
    {
        nint providerData = NativeMethods.WTHelperProvDataFromStateData(stateData);
        if (providerData == 0)
        {
            return null;
        }

        nint signer = NativeMethods.WTHelperGetProvSignerFromChain(providerData, 0, 0, 0);
        if (signer == 0)
        {
            return null;
        }

        // Use the documented provider accessor instead of hand-computed CRYPT_PROVIDER_SGNR
        // offsets; CRYPT_PROVIDER_CERT starts with cbStruct + pCert (pointer at offset 8 on x64).
        nint providerCert = NativeMethods.WTHelperGetProvCertFromChain(signer, 0);
        if (providerCert == 0)
        {
            return null;
        }

        var cert = (CryptProviderCert*)providerCert;
        nint certContext = cert->PCert;
        if (certContext == 0)
        {
            return null;
        }

        char* buffer = stackalloc char[256];
        int length = NativeMethods.CertGetNameStringW(certContext, 4, 0, 0, buffer, 256);
        if (length <= 1)
        {
            return null;
        }

        return new string(buffer, 0, length - 1);
    }

    private enum CatalogAttempt
    {
        Valid = 0,
        Invalid = 1,
        NoCatalog = 2,
        Unavailable = 3,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CryptProviderCert
    {
        public uint CbStruct;
        public nint PCert;
    }
}
