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
/// On-demand Authenticode verification (embedded first, then Windows Catalog fallback) plus SHA-256
/// file hash and signer display name. Runs off the UI/sampling threads; missing files and unsigned
/// binaries return structured data.
/// </summary>
public sealed unsafe class WindowsSignatureService : ISignatureService
{
    public ValueTask<Result<SignatureInfo>> GetAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunAsync(WorkDomain.Management, () => Resolve(key, cancellationToken), cancellationToken));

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

        FileTrustResult trust = WindowsFileTrust.Verify(path, allowCatalog: true);
        return Result<SignatureInfo>.Success(new SignatureInfo(
            key,
            path,
            trust.IsSigned,
            trust.IsValid,
            trust.Signer,
            hash,
            hashError,
            HashComputed: hash is not null,
            Reason: trust.Reason));
    }
}
