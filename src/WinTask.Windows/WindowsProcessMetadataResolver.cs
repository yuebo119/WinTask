using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// On-demand and background-prefetched process metadata: image path, command line, user/SID/elevation,
/// publisher/signature, localized file description and friendly display name.
/// </summary>
public sealed unsafe class WindowsProcessMetadataResolver : IProcessMetadataResolver
{
    private const int ProcessCommandLineInformationClass = 60;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private static readonly bool s_chineseOs = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);
    private readonly Lock _fileMetadataGate = new();
    private readonly Dictionary<string, FileResourceMetadata> _fileMetadataCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly PackageManifestCache _packageManifests = new();
    private readonly ServicePidNameIndex _serviceNames = new();

    /// <summary>Redacted manifest cache counters (no package paths or names) for local probe output.</summary>
    public string ManifestCacheSummary => _packageManifests.Describe();

    internal PackageManifestCache PackageManifestCache => _packageManifests;

    public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        ResolveAsync(key, null, cancellationToken);

    public ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(ResolveCore(key, processName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "metadata"));
        }
    }

    private Result<ProcessMetadata> ResolveCore(ProcessKey key, string? processName)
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
            Result<ProcessMetadata>? fallback = TryResolveAccessDeniedFallback(key, processName);
            if (fallback is { IsSuccess: true } resolved)
            {
                return resolved;
            }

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

            FileResourceMetadata fileMetadata = GetFileMetadata(path);
            string? exeName = string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);
            string? serviceName = null;
            int serviceCount = 0;
            if (exeName is not null && ProcessFriendlyName.IsServiceHost(exeName))
            {
                (serviceName, serviceCount) = _serviceNames.Lookup(key.Pid);
            }

            PackageProcessIdentity package = PackageIdentityProbe.Read(handle);
            PackageManifestInfo manifest = string.IsNullOrEmpty(package.FullName)
                ? default
                : _packageManifests.Get(package.FullName!, package.AppUserModelId);
            bool? isCritical = WindowsNative.IsProcessCritical(handle);
            string? applicationName = manifest.DisplayName ?? ProcessFriendlyName.Resolve(
                exeName ?? string.Empty,
                fileMetadata.FileDescription,
                fileMetadata.ProductName,
                commandLine: null,
                serviceName,
                serviceCount,
                s_chineseOs);
            string? displayName = manifest.DisplayName ?? ProcessFriendlyName.Resolve(
                exeName ?? string.Empty,
                fileMetadata.FileDescription,
                fileMetadata.ProductName,
                commandLine,
                serviceName,
                serviceCount,
                s_chineseOs);
            // Visible-window status comes from the NT snapshot's EnumWindows pass; do not run a
            // per-process window enumeration during background metadata prefetch.
            return Result<ProcessMetadata>.Success(new ProcessMetadata(
                key,
                path,
                commandLine,
                userName,
                userSid,
                fileMetadata.Publisher,
                fileMetadata.Signature,
                isElevated,
                HasVisibleWindow: null,
                FileDescription: fileMetadata.FileDescription,
                ProductName: fileMetadata.ProductName,
                DisplayName: displayName,
                ApplicationName: applicationName,
                PackageFullName: package.FullName,
                PackageFamilyName: package.FamilyName,
                ApplicationUserModelId: package.AppUserModelId,
                PackageIsMultiApp: manifest.IsMultiApp,
                PackageDisplayName: manifest.DisplayName,
                PackageLogoPath: manifest.LogoPath,
                IsCritical: isCritical,
                PackageManifestKnown: manifest.IsKnown));
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private Result<ProcessMetadata>? TryResolveAccessDeniedFallback(ProcessKey key, string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return null;
        }

        string? path = ResolveFallbackSystemPath(processName);
        FileResourceMetadata fileMetadata = path is null
            ? new FileResourceMetadata(null, null, null, null)
            : GetFileMetadata(path);
        string? serviceName = null;
        int serviceCount = 0;
        if (ProcessFriendlyName.IsServiceHost(processName))
        {
            (serviceName, serviceCount) = _serviceNames.Lookup(key.Pid);
        }

        string? applicationName = ProcessFriendlyName.Resolve(
            processName,
            fileMetadata.FileDescription,
            fileMetadata.ProductName,
            commandLine: null,
            serviceName,
            serviceCount,
            s_chineseOs);
        string? displayName = applicationName;
        if (string.IsNullOrEmpty(displayName) && path is null)
        {
            return null;
        }

        return Result<ProcessMetadata>.Success(new ProcessMetadata(
            key,
            Path: path,
            Signature: fileMetadata.Signature,
            FileDescription: fileMetadata.FileDescription,
            ProductName: fileMetadata.ProductName,
            DisplayName: displayName,
            ApplicationName: applicationName));
    }

    private static string? ResolveFallbackSystemPath(string processName)
    {
        if (processName.IndexOf('\\') >= 0 || processName.IndexOf('/') >= 0 || processName.IndexOf(':') >= 0)
        {
            return null;
        }

        string systemDirectory = Environment.SystemDirectory;
        string candidate = Path.Combine(systemDirectory, processName);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        string windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windowsDirectory) && !string.Equals(windowsDirectory, systemDirectory, StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(windowsDirectory, processName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private FileResourceMetadata GetFileMetadata(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new FileResourceMetadata(null, WindowsNative.GetSignatureStatus(path, allowCatalog: true), null, null);
        }

        lock (_fileMetadataGate)
        {
            if (_fileMetadataCache.TryGetValue(path, out FileResourceMetadata cached))
            {
                return cached;
            }
        }

        string? publisher = null;
        string? fileDescription = null;
        string? productName = null;
        if (File.Exists(path))
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                publisher = Clean(info.CompanyName);
                fileDescription = Clean(info.FileDescription);
                productName = Clean(info.ProductName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                publisher = null;
                fileDescription = null;
                productName = null;
            }
        }

        var result = new FileResourceMetadata(publisher, WindowsNative.GetSignatureStatus(path, allowCatalog: true), fileDescription, productName);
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

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private readonly record struct FileResourceMetadata(string? Publisher, string? Signature, string? FileDescription, string? ProductName);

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
