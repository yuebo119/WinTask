using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Resolves a process image path from the live process first, then from well-known system
/// directories, service configuration (SCM) and exact service-directory matches for
/// access-protected processes. Metadata and icons share the same resolver so both expose
/// the same real path without fabricating values.
/// </summary>
internal sealed class ProcessImagePathResolver
{
    private readonly ServiceImagePathIndex _servicePaths = new();

    internal string? Resolve(ProcessKey key, string? processName, string? knownPath = null)
    {
        string? existing = NormalizeExistingFile(knownPath);
        if (existing is not null)
        {
            return existing;
        }

        if (key.Pid is not 0 and not 4)
        {
            string? live = TryResolveLivePath(key, out bool identityMismatch);
            if (live is not null)
            {
                return live;
            }

            if (identityMismatch)
            {
                return null;
            }
        }

        return ResolveFallback(key.Pid, processName);
    }

    internal string? ResolveFallback(uint pid, string? processName)
    {
        string? imageName = NormalizeImageName(processName);
        if (pid > 4)
        {
            string? byPid = _servicePaths.LookupByPid(pid, imageName);
            if (byPid is not null)
            {
                return byPid;
            }
        }

        if (imageName is not null)
        {
            string? systemPath = ResolveSystemCandidate(imageName);
            if (systemPath is not null)
            {
                return systemPath;
            }

            string? byName = _servicePaths.LookupByImageName(imageName);
            if (byName is not null)
            {
                return byName;
            }

            string? byDirectory = _servicePaths.LookupInServiceDirectories(imageName);
            if (byDirectory is not null)
            {
                return byDirectory;
            }
        }

        return null;
    }

    /// <summary>
    /// Maps Windows virtual processes that have no executable image to the real system binary
    /// that represents them, for icon extraction only. Metadata paths stay null for these.
    /// </summary>
    internal string? ResolveVirtualIconPath(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return null;
        }

        string name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        string? windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrEmpty(windows))
        {
            return null;
        }

        if (name.Equals("System", StringComparison.OrdinalIgnoreCase)
            || name.Equals("System Idle Process", StringComparison.OrdinalIgnoreCase)
            || name.Equals("System Interrupts", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeExistingFile(Path.Combine(Environment.SystemDirectory, "ntoskrnl.exe"));
        }

        if (name.Equals("Secure System", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SecureSystem", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeExistingFile(Path.Combine(Environment.SystemDirectory, "securekernel.exe"))
                ?? NormalizeExistingFile(Path.Combine(Environment.SystemDirectory, "ntoskrnl.exe"));
        }

        if (name.Equals("Registry", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeExistingFile(Path.Combine(windows, "regedit.exe"));
        }

        return null;
    }

    private static string? TryResolveLivePath(ProcessKey key, out bool identityMismatch)
    {
        identityMismatch = false;
        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (key.CreationTime100ns != 0 && creation != 0 && creation != key.CreationTime100ns)
            {
                identityMismatch = true;
                return null;
            }

            return NormalizeExistingFile(WindowsNative.GetImagePathFromHandle(handle));
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static string? ResolveSystemCandidate(string imageName)
    {
        string? system = Environment.SystemDirectory;
        if (!string.IsNullOrEmpty(system))
        {
            string? candidate = NormalizeExistingFile(Path.Combine(system, imageName));
            if (candidate is not null)
            {
                return candidate;
            }

            candidate = NormalizeExistingFile(Path.Combine(system, "wbem", imageName));
            if (candidate is not null)
            {
                return candidate;
            }
        }

        string? systemX86 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        if (!string.IsNullOrEmpty(systemX86) && !string.Equals(systemX86, system, StringComparison.OrdinalIgnoreCase))
        {
            string? candidate = NormalizeExistingFile(Path.Combine(systemX86, imageName));
            if (candidate is not null)
            {
                return candidate;
            }
        }

        string? windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windows))
        {
            string? candidate = NormalizeExistingFile(Path.Combine(windows, imageName));
            if (candidate is not null)
            {
                return candidate;
            }
        }

        return null;
    }

    internal static string? NormalizeImageName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return null;
        }

        string name = processName.Trim();
        if (name.Length == 0 || name.Length > 255
            || name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0
            || name.IndexOf(':') >= 0 || name.IndexOf('"') >= 0)
        {
            return null;
        }

        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }

    internal static string? ParseExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        string text = commandLine.Trim();
        string candidate;
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            candidate = end > 1 ? text[1..end] : text.Trim('"');
        }
        else
        {
            int exeEnd = FindExecutableTokenEnd(text);
            if (exeEnd > 0)
            {
                candidate = text[..exeEnd];
            }
            else
            {
                int space = text.IndexOf(' ');
                candidate = space > 0 ? text[..space] : text;
            }
        }

        candidate = candidate.Trim().Trim('"').Trim();
        if (candidate.Length == 0)
        {
            return null;
        }

        if (candidate.Contains('%', StringComparison.Ordinal))
        {
            candidate = Environment.ExpandEnvironmentVariables(candidate);
        }

        if (candidate.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            candidate = candidate[4..];
        }
        else if (candidate.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (windows.Length == 0)
            {
                return null;
            }

            candidate = Path.Combine(windows, candidate[@"\SystemRoot\".Length..]);
        }

        if (!Path.IsPathRooted(candidate))
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (candidate.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(windows))
            {
                candidate = Path.Combine(windows, candidate);
            }
            else
            {
                string system = Environment.SystemDirectory;
                if (string.IsNullOrEmpty(system))
                {
                    return null;
                }

                candidate = Path.Combine(system, candidate);
            }
        }

        try
        {
            return Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    internal static string? NormalizeExistingFile(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string text = raw.Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            text = text[4..];
        }
        else if (text.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (windows.Length == 0)
            {
                return null;
            }

            text = Path.Combine(windows, text[@"\SystemRoot\".Length..]);
        }
        else if (text.Contains('%', StringComparison.Ordinal))
        {
            text = Environment.ExpandEnvironmentVariables(text);
        }

        if (!Path.IsPathRooted(text))
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (text.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(windows))
            {
                text = Path.Combine(windows, text);
            }
            else
            {
                string system = Environment.SystemDirectory;
                if (string.IsNullOrEmpty(system))
                {
                    return null;
                }

                text = Path.Combine(system, text);
            }
        }

        try
        {
            text = Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        return File.Exists(text) ? text : null;
    }

    private static int FindExecutableTokenEnd(string text)
    {
        const string Extension = ".exe";
        int search = 0;
        while (search < text.Length)
        {
            int index = text.IndexOf(Extension, search, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return -1;
            }

            int end = index + Extension.Length;
            if (end == text.Length || text[end] is ' ' or '\t' or '"' or ',')
            {
                return end;
            }

            search = end;
        }

        return -1;
    }
}

/// <summary>
/// Cached snapshot of running services: PID and executable-name to service image paths plus
/// distinct service directories. Built off the sampling/UI hot path and refreshed on a short TTL.
/// </summary>
internal sealed class ServiceImagePathIndex
{
    private const long RefreshTtlMs = 15000;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorMoreData = 234;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _directoryLookups = new(StringComparer.OrdinalIgnoreCase);
    private Snapshot _snapshot = Snapshot.Empty;
    private long _nextRefreshAtMs;

    internal string? LookupByPid(uint pid, string? imageName)
    {
        if (pid == 0)
        {
            return null;
        }

        Snapshot snapshot = GetSnapshot();
        if (!snapshot.ByPid.TryGetValue(pid, out List<string>? paths) || paths.Count == 0)
        {
            return null;
        }

        if (imageName is not null)
        {
            for (int i = 0; i < paths.Count; i++)
            {
                if (string.Equals(Path.GetFileName(paths[i]), imageName, StringComparison.OrdinalIgnoreCase))
                {
                    return paths[i];
                }
            }
        }

        return paths[0];
    }

    internal string? LookupByImageName(string imageName) =>
        GetSnapshot().ByImageName.TryGetValue(imageName, out string? path) ? path : null;

    internal string? LookupInServiceDirectories(string imageName)
    {
        Snapshot snapshot = GetSnapshot();
        lock (_gate)
        {
            if (_directoryLookups.TryGetValue(imageName, out string? cached))
            {
                return cached;
            }
        }

        string? found = null;
        for (int i = 0; i < snapshot.Directories.Length; i++)
        {
            string candidate = Path.Combine(snapshot.Directories[i], imageName);
            found = ProcessImagePathResolver.NormalizeExistingFile(candidate);
            if (found is not null)
            {
                break;
            }
        }

        lock (_gate)
        {
            if (_directoryLookups.Count >= 512 && !_directoryLookups.ContainsKey(imageName))
            {
                _directoryLookups.Clear();
            }

            _directoryLookups[imageName] = found;
        }

        return found;
    }

    private Snapshot GetSnapshot()
    {
        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (now < _nextRefreshAtMs)
            {
                return _snapshot;
            }

            _snapshot = Build();
            _nextRefreshAtMs = now + RefreshTtlMs;
            _directoryLookups.Clear();
            return _snapshot;
        }
    }

    private static unsafe Snapshot Build()
    {
        var snapshot = new Snapshot();
        nint scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.ScManagerConnect | NativeMethods.ScManagerEnumerateService);
        if (scm == 0)
        {
            return snapshot;
        }

        try
        {
            byte[] buffer = new byte[64 * 1024];
            for (int attempt = 0; attempt < 6; attempt++)
            {
                uint resume = 0;
                int ok;
                uint needed;
                uint returned;
                fixed (byte* ptr = buffer)
                {
                    ok = NativeMethods.EnumServicesStatusExW(
                        scm,
                        NativeMethods.ScEnumProcessInfo,
                        NativeMethods.ServiceWin32,
                        NativeMethods.ServiceStateAll,
                        ptr,
                        (uint)buffer.Length,
                        out needed,
                        out returned,
                        ref resume,
                        null);
                }

                if (ok == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if ((error == ErrorInsufficientBuffer || error == ErrorMoreData) && needed > buffer.Length && needed <= 16 * 1024 * 1024)
                    {
                        buffer = new byte[needed + 4096];
                        continue;
                    }

                    return snapshot;
                }

                var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var ambiguousNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int stride = sizeof(EnumServiceStatusProcess);
                fixed (byte* ptr = buffer)
                {
                    for (int i = 0; i < returned; i++)
                    {
                        var entry = (EnumServiceStatusProcess*)(ptr + i * stride);
                        uint pid = entry->Status.ProcessId;
                        if (pid == 0 || entry->ServiceName == 0)
                        {
                            continue;
                        }

                        string? serviceName = Marshal.PtrToStringUni(entry->ServiceName);
                        if (string.IsNullOrWhiteSpace(serviceName))
                        {
                            continue;
                        }

                        string? executablePath = QueryServiceExecutablePath(scm, serviceName!);
                        if (executablePath is null)
                        {
                            continue;
                        }

                        AddPath(snapshot.ByPid, pid, executablePath);
                        string exeName = Path.GetFileName(executablePath);
                        if (exeName.Length > 0 && !ambiguousNames.Contains(exeName))
                        {
                            if (!byName.TryGetValue(exeName, out string? existing))
                            {
                                byName[exeName] = executablePath;
                            }
                            else if (!string.Equals(existing, executablePath, StringComparison.OrdinalIgnoreCase))
                            {
                                byName.Remove(exeName);
                                ambiguousNames.Add(exeName);
                            }
                        }

                        string? directory = Path.GetDirectoryName(executablePath);
                        if (!string.IsNullOrEmpty(directory))
                        {
                            directories.Add(directory!);
                        }
                    }
                }

                foreach (KeyValuePair<string, string> pair in byName)
                {
                    snapshot.ByImageName[pair.Key] = pair.Value;
                }

                snapshot.Directories = [.. directories];
                return snapshot;
            }

            return snapshot;
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static void AddPath(Dictionary<uint, List<string>> byPid, uint pid, string path)
    {
        if (!byPid.TryGetValue(pid, out List<string>? paths))
        {
            paths = [];
            byPid[pid] = paths;
        }

        for (int i = 0; i < paths.Count; i++)
        {
            if (string.Equals(paths[i], path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        paths.Add(path);
    }

    private static unsafe string? QueryServiceExecutablePath(nint scm, string serviceName)
    {
        nint service = NativeMethods.OpenServiceW(scm, serviceName, NativeMethods.ServiceQueryConfig);
        if (service == 0)
        {
            return null;
        }

        try
        {
            byte[] buffer = new byte[2048];
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int error = 0;
                uint needed = 0;
                fixed (byte* ptr = buffer)
                {
                    if (NativeMethods.QueryServiceConfigW(service, ptr, (uint)buffer.Length, out needed) != 0)
                    {
                        var config = (QueryServiceConfigNative*)ptr;
                        string? commandLine = config->BinaryPathName == 0 ? null : Marshal.PtrToStringUni(config->BinaryPathName);
                        string? executable = ProcessImagePathResolver.ParseExecutablePath(commandLine);
                        return executable is null ? null : ProcessImagePathResolver.NormalizeExistingFile(executable);
                    }

                    error = Marshal.GetLastWin32Error();
                }

                if (error != ErrorInsufficientBuffer || needed <= buffer.Length || needed > 64 * 1024)
                {
                    return null;
                }

                buffer = new byte[needed + 16];
            }

            return null;
        }
        finally
        {
            NativeMethods.CloseServiceHandle(service);
        }
    }

    private sealed class Snapshot
    {
        public static readonly Snapshot Empty = new();

        public Dictionary<uint, List<string>> ByPid { get; } = [];

        public Dictionary<string, string> ByImageName { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string[] Directories { get; set; } = [];
    }
}
