using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// On-demand Authenticode verification (WinVerifyTrust) plus SHA-256 file hash and signer display
/// name. Runs off the UI/sampling threads; missing files and unsigned binaries return structured data.
/// </summary>
public sealed unsafe class WindowsSignatureService : ISignatureService
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);

    public ValueTask<Result<SignatureInfo>> GetAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        new(Task.Run(() => Resolve(key, cancellationToken), cancellationToken));

    private static Result<SignatureInfo> Resolve(ProcessKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            int openError = Marshal.GetLastWin32Error();
            return Result<SignatureInfo>.Failure(
                openError == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.ProcessGone,
                "无法打开目标进程以读取签名信息",
                "signature-open");
        }

        string? path;
        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (creation != 0 && key.CreationTime100ns != 0 && creation != key.CreationTime100ns)
            {
                return Result<SignatureInfo>.Failure(WinTaskErrorCodes.IdentityMismatch, "PID 已被复用，目标身份不匹配", "signature-verify");
            }

            path = WindowsNative.GetImagePathFromHandle(handle);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Result<SignatureInfo>.Success(new SignatureInfo(
                key,
                path,
                IsSigned: null,
                IsValid: false,
                Signer: null,
                HashSha256: null,
                Error: null,
                HashComputed: false,
                Reason: "无文件路径或文件不可访问，签名/哈希显示 —"));
        }

        cancellationToken.ThrowIfCancellationRequested();
        string? hash = null;
        string? hashError = null;
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hashError = "无法读取文件哈希";
        }

        (bool? isSigned, bool isValid, string? signer, string? reason) = VerifyAuthenticode(path);
        return Result<SignatureInfo>.Success(new SignatureInfo(
            key,
            path,
            isSigned,
            isValid,
            signer,
            hash,
            hashError,
            HashComputed: hash is not null,
            Reason: reason));
    }

    private static (bool? IsSigned, bool IsValid, string? Signer, string? Reason) VerifyAuthenticode(string path)
    {
        Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        fixed (char* filePath = path)
        {
            var fileInfo = new WintrustFileInfo
            {
                CbStruct = (uint)sizeof(WintrustFileInfo),
                FilePath = filePath,
                FileHandle = 0,
                KnownSubject = 0,
            };
            var data = new WintrustData
            {
                CbStruct = (uint)sizeof(WintrustData),
                UiChoice = 2,
                RevocationChecks = 0,
                UnionChoice = 1,
                File = &fileInfo,
                StateAction = 1, // WTD_STATEACTION_VERIFY
                ProvFlags = 0x00001000 | 0x00000010,
            };
            int hr = NativeMethods.WinVerifyTrust(0, &action, &data);
            string? signer = null;
            if (data.WvtStateData != 0)
            {
                signer = TryReadSigner(data.WvtStateData);
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                _ = NativeMethods.WinVerifyTrust(0, &action, &data);
            }

            if (hr == 0)
            {
                return (true, true, signer, null);
            }

            if (hr == TrustENoSignature || hr == TrustESubjectFormUnknown || hr == TrustEProviderUnknown)
            {
                return (false, false, null, null);
            }

            return (null, false, signer, "签名无效或不受信任（0x" + hr.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "）");
        }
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

        // CRYPT_PROVIDER_SGNR.pasCertChain is at offset 24; CRYPT_PROVIDER_CERT.pCert is at offset 8.
        nint certChain = *(nint*)(signer + 24);
        if (certChain == 0)
        {
            return null;
        }

        nint providerCert = *(nint*)certChain;
        if (providerCert == 0)
        {
            return null;
        }

        nint certContext = *(nint*)(providerCert + 8);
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
}
