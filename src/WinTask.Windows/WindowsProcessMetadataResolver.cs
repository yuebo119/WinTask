using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>On-demand process metadata: image path, command line, user/SID/elevation, window, publisher and signature.</summary>
public sealed unsafe class WindowsProcessMetadataResolver : IProcessMetadataResolver
{
    private const int ProcessCommandLineInformationClass = 60;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private readonly Lock _fileMetadataGate = new();
    private readonly Dictionary<string, (string? Publisher, string Signature)> _fileMetadataCache = new(StringComparer.OrdinalIgnoreCase);

    public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(ResolveCore(key));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "metadata"));
        }
    }

    private Result<ProcessMetadata> ResolveCore(ProcessKey key)
    {
        if (key.Pid is 0 or 4)
        {
            return Result<ProcessMetadata>.Success(new ProcessMetadata(
                key,
                UserName: "NT AUTHORITY\\SYSTEM",
                Signature: null,
                IsElevated: true,
                HasVisibleWindow: false));
        }

        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            return Result<ProcessMetadata>.Failure(
                error == WindowsNative.ErrorAccessDenied ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.ProcessGone,
                "无法打开目标进程",
                "metadata-open");
        }

        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (creation != 0 && key.CreationTime100ns != 0 && creation != key.CreationTime100ns)
            {
                return Result<ProcessMetadata>.Failure(WinTaskErrorCodes.IdentityMismatch, "PID 已被复用，目标身份不匹配", "metadata-verify");
            }

            string? path = WindowsNative.GetImagePathFromHandle(handle);
            string? commandLine = ReadCommandLine(handle);
            string? userName = null;
            string? userSid = null;
            bool isElevated = false;
            if (NativeMethods.OpenProcessToken(handle, WindowsNative.TokenQuery, out nint token) != 0)
            {
                try
                {
                    userName = WindowsNative.QueryTokenUserName(token);
                    userSid = WindowsNative.GetTokenSidString(token);
                    isElevated = WindowsNative.QueryTokenElevation(token);
                }
                finally
                {
                    NativeMethods.CloseHandle(token);
                }
            }

            (string? publisher, string signature) = GetFileMetadata(path);
            // Visible-window status comes from the NT snapshot's EnumWindows pass; do not run a
            // per-process window enumeration during background metadata prefetch.
            return Result<ProcessMetadata>.Success(new ProcessMetadata(
                key,
                path,
                commandLine,
                userName,
                userSid,
                publisher,
                signature,
                isElevated,
                HasVisibleWindow: null));
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private (string? Publisher, string Signature) GetFileMetadata(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (null, WindowsNative.GetSignatureStatus(path));
        }

        lock (_fileMetadataGate)
        {
            if (_fileMetadataCache.TryGetValue(path, out (string? Publisher, string Signature) cached))
            {
                return cached;
            }
        }

        string? publisher = null;
        if (File.Exists(path))
        {
            try
            {
                publisher = FileVersionInfo.GetVersionInfo(path).CompanyName;
                if (string.IsNullOrWhiteSpace(publisher))
                {
                    publisher = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                publisher = null;
            }
        }

        string signature = WindowsNative.GetSignatureStatus(path);
        var result = (publisher, signature);
        lock (_fileMetadataGate)
        {
            if (_fileMetadataCache.Count >= 256 && !_fileMetadataCache.ContainsKey(path))
            {
                _fileMetadataCache.Clear();
            }

            _fileMetadataCache[path] = result;
        }

        return result;
    }

    private static string? ReadCommandLine(nint processHandle)
    {
        int status = NativeMethods.NtQueryInformationProcess(processHandle, ProcessCommandLineInformationClass, null, 0, out int needed);
        if (status != StatusInfoLengthMismatch || needed <= 0 || needed > 1024 * 1024)
        {
            return null;
        }

        byte[] buffer = new byte[needed];
        fixed (byte* ptr = buffer)
        {
            status = NativeMethods.NtQueryInformationProcess(processHandle, ProcessCommandLineInformationClass, ptr, needed, out _);
            if (status != 0)
            {
                return null;
            }

            var value = (UnicodeString*)ptr;
            if (value->Buffer == 0 || value->Length == 0)
            {
                return null;
            }

            return new string((char*)value->Buffer, 0, value->Length / 2);
        }
    }
}
