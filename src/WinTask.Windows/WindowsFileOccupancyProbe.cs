using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// File occupancy probe: Restart Manager first (with binary isolation for failures), then an
/// optional out-of-process handle scan fallback for files RM cannot attribute (and directories).
/// </summary>
public sealed unsafe class WindowsFileOccupancyProbe : IFileOccupancyProbe
{
    private const int ErrorMoreData = 234;
    private const int FileReadAttributes = 0x0080;
    private const int FileShareAll = 0x00000007;
    private const int OpenExisting = 3;
    private const int FileFlagBackupSemantics = 0x02000000;
    private const int MaxDirectoryFiles = 256;
    private readonly string? _helperPath;

    public WindowsFileOccupancyProbe(string? helperExecutablePath = null)
    {
        _helperPath = helperExecutablePath;
    }

    public async ValueTask<Result<FileOccupancyResult>> QueryAsync(
        string path,
        bool includeChildren,
        bool allowHandleScan,
        IProgress<FileOccupancyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Path probing and directory enumeration are synchronous filesystem work; run the whole
        // preflight on the file-occupancy work domain before the caller can observe any blocking.
        ValueTask<Result<FileOccupancyResult>> pending = await DedicatedAsync.RunAsync(
            WorkDomain.FileOccupancy,
            () => QueryCoreAsync(path, includeChildren, allowHandleScan, progress, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        return await pending.ConfigureAwait(false);
    }

    private async ValueTask<Result<FileOccupancyResult>> QueryCoreAsync(
        string path,
        bool includeChildren,
        bool allowHandleScan,
        IProgress<FileOccupancyProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Result<FileOccupancyResult>.Failure(WinTaskErrorCodes.InvalidArgument, "缺少文件或目录路径", "occupancy");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Result<FileOccupancyResult>.Failure(WinTaskErrorCodes.InvalidArgument, "路径无效", "occupancy");
        }

        bool isDirectory = Directory.Exists(fullPath);
        if (!isDirectory && !File.Exists(fullPath))
        {
            return Result<FileOccupancyResult>.Failure(WinTaskErrorCodes.ProcessGone, "文件或目录不存在", "occupancy");
        }

        progress?.Report(new FileOccupancyProgress("restart-manager", 5, null));
        var occupants = new List<FileOccupant>();
        var unqueryable = new List<string>();
        bool partial = false;
        bool timedOut = false;
        string? note = null;
        var seenPids = new HashSet<(uint Pid, FileOccupancySource Source)>();

        string[] files = isDirectory
            ? EnumerateDirectoryFiles(fullPath, includeChildren, out bool truncated)
            : [fullPath];
        if (isDirectory && files.Length == 0)
        {
            note = "目录中没有可查询的文件";
        }

        if (isDirectory && files.Length == MaxDirectoryFiles)
        {
            partial = true;
        }

        if (files.Length > 0)
        {
            try
            {
                List<FileOccupant> rmOccupants = await DedicatedAsync.RunAsync(
                    WorkDomain.FileOccupancy,
                    () => QueryRestartManager(files, unqueryable, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                foreach (FileOccupant occupant in rmOccupants)
                {
                    if (seenPids.Add((occupant.Pid, occupant.Source)))
                    {
                        occupants.Add(occupant);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                partial = true;
                note = "Restart Manager 查询失败，已改用句柄扫描";
            }
        }

        if (unqueryable.Count > 0)
        {
            partial = true;
        }

        progress?.Report(new FileOccupancyProgress("restart-manager", 45, null, occupants));

        bool needHandleScan = allowHandleScan && (isDirectory || occupants.Count == 0 || partial);
        if (needHandleScan)
        {
            progress?.Report(new FileOccupancyProgress("handle-scan", 50, null));
            try
            {
                (List<FileOccupant> scanned, bool scanPartial, bool scanTimeout, string? scanNote) = await RunHandleScanAsync(
                    fullPath,
                    includeChildren,
                    progress,
                    cancellationToken).ConfigureAwait(false);
                partial |= scanPartial;
                timedOut |= scanTimeout;
                if (scanNote is not null)
                {
                    note = note is null ? scanNote : note + "；" + scanNote;
                }

                foreach (FileOccupant occupant in scanned)
                {
                    if (seenPids.Add((occupant.Pid, occupant.Source)))
                    {
                        occupants.Add(occupant);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                partial = true;
                note = note is null ? "句柄扫描不可用" : note + "；句柄扫描不可用";
            }
        }

        occupants.Sort(static (a, b) =>
        {
            int cmp = a.Pid.CompareTo(b.Pid);
            return cmp != 0 ? cmp : a.Source.CompareTo(b.Source);
        });
        progress?.Report(new FileOccupancyProgress("done", 100, null, occupants));
        return Result<FileOccupancyResult>.Success(new FileOccupancyResult(fullPath, occupants, partial, timedOut, unqueryable, note));
    }

    private static string[] EnumerateDirectoryFiles(string directory, bool recursive, out bool truncated)
    {
        var files = new List<string>();
        truncated = false;
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint,
                ReturnSpecialDirectories = false,
            };
            foreach (string file in Directory.EnumerateFiles(directory, "*", options))
            {
                files.Add(file);
                if (files.Count >= MaxDirectoryFiles)
                {
                    truncated = true;
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return files.ToArray();
    }

    private static List<FileOccupant> QueryRestartManager(string[] files, List<string> unqueryable, CancellationToken cancellationToken)
    {
        var found = new List<(uint Pid, long StartTime, string AppName)>();
        QueryBatchIsolated(files, found, unqueryable, cancellationToken);
        var occupants = new List<FileOccupant>();
        var seen = new HashSet<uint>();
        foreach ((uint pid, long startTime, string appName) in found)
        {
            if (!seen.Add(pid))
            {
                continue;
            }

            string? imagePath = WindowsNative.GetProcessImagePath(pid);
            string name = string.IsNullOrEmpty(imagePath) ? appName : Path.GetFileName(imagePath!);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "PID " + pid.ToString(CultureInfo.InvariantCulture);
            }

            ProcessKey? key = startTime > 0 ? new ProcessKey(pid, startTime) : null;
            occupants.Add(new FileOccupant(pid, key, name, imagePath, null, FileOccupancySource.RestartManager));
        }

        return occupants;
    }

    private static void QueryBatchIsolated(
        string[] paths,
        List<(uint Pid, long StartTime, string AppName)> found,
        List<string> unqueryable,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (paths.Length == 0)
        {
            return;
        }

        int result = TryQueryBatch(paths, out List<(uint Pid, long StartTime, string AppName)>? batch);
        if (result == 0)
        {
            if (batch is not null)
            {
                found.AddRange(batch);
            }

            return;
        }

        if (paths.Length == 1)
        {
            unqueryable.Add(paths[0]);
            return;
        }

        int mid = paths.Length / 2;
        QueryBatchIsolated(paths[..mid], found, unqueryable, cancellationToken);
        QueryBatchIsolated(paths[mid..], found, unqueryable, cancellationToken);
    }

    private static int TryQueryBatch(string[] paths, out List<(uint Pid, long StartTime, string AppName)>? occupants)
    {
        occupants = null;
        char* key = stackalloc char[64];
        for (int i = 0; i < 64; i++)
        {
            key[i] = '\0';
        }

        int status = NativeMethods.RmStartSession(out uint session, 0, key);
        if (status != 0)
        {
            return status;
        }

        try
        {
            nint* filePointers = (nint*)Marshal.AllocHGlobal(sizeof(nint) * paths.Length);
            nint[] allocated = new nint[paths.Length];
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    allocated[i] = Marshal.StringToCoTaskMemUni(paths[i]);
                    filePointers[i] = allocated[i];
                }

                status = NativeMethods.RmRegisterResources(session, (uint)paths.Length, filePointers, 0, 0, 0, 0);
            }
            finally
            {
                for (int i = 0; i < allocated.Length; i++)
                {
                    if (allocated[i] != 0)
                    {
                        Marshal.FreeCoTaskMem(allocated[i]);
                    }
                }

                Marshal.FreeHGlobal((nint)filePointers);
            }

            if (status != 0)
            {
                return status;
            }

            uint needed = 0;
            uint count = 0;
            uint rebootReasons = 0;
            status = NativeMethods.RmGetList(session, out needed, ref count, null, out rebootReasons);
            if (status == 0 && needed == 0)
            {
                occupants = [];
                return 0;
            }

            if (status != ErrorMoreData && status != 0)
            {
                return status;
            }

            if (needed == 0)
            {
                occupants = [];
                return 0;
            }

            var infos = new NativeMethods.RmProcessInfo[needed];
            count = needed;
            fixed (NativeMethods.RmProcessInfo* ptr = infos)
            {
                status = NativeMethods.RmGetList(session, out needed, ref count, ptr, out rebootReasons);
            }

            if (status != 0)
            {
                return status;
            }

            var list = new List<(uint, long, string)>((int)count);
            for (int i = 0; i < count && i < infos.Length; i++)
            {
                fixed (NativeMethods.RmProcessInfo* infoPtr = &infos[i])
                {
                    string appName = ReadFixedString(infoPtr->ApplicationName, 256);
                    list.Add((infoPtr->Process.ProcessId, infoPtr->Process.ProcessStartTime.ToInt64(), appName));
                }
            }

            occupants = list;
            return 0;
        }
        finally
        {
            NativeMethods.RmEndSession(session);
        }
    }

    private async Task<(List<FileOccupant> Occupants, bool Partial, bool TimedOut, string? Note)> RunHandleScanAsync(
        string path,
        bool includeChildren,
        IProgress<FileOccupancyProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? helper = ResolveHelperPath();
        if (helper is null)
        {
            return await DedicatedAsync.RunAsync(WorkDomain.FileOccupancy, () =>
            {
                var list = new List<FileOccupant>();
                bool partial = WindowsFileHandleScanner.Scan(path, includeChildren, occupant =>
                {
                    lock (list)
                    {
                        list.Add(occupant);
                    }
                }, cancellationToken);
                return (list, partial, false, (string?)null);
            }, cancellationToken).ConfigureAwait(false);
        }

        var occupants = new List<FileOccupant>();
        var seen = new HashSet<uint>();
        var startInfo = new ProcessStartInfo
        {
            FileName = helper,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add("--file-handle-scan");
        startInfo.ArgumentList.Add(path);
        if (includeChildren)
        {
            startInfo.ArgumentList.Add("--recursive");
        }

        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            return ([], true, false, "无法启动句柄扫描辅助进程");
        }

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(15), TimeProvider.System);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        bool timedOut = false;
        string? helperStatus = null;
        string? helperNote = null;
        try
        {
            while (true)
            {
                string? line = await process.StandardOutput.ReadLineAsync(linked.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                string[] parts = line.Split('\t');
                if (parts.Length >= 3 && parts[0] == "STATUS")
                {
                    helperStatus = parts[1];
                    helperNote = parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2] : null;
                    continue;
                }

                if (parts.Length < 5 || parts[0] != "OCC")
                {
                    continue;
                }

                if (!uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid))
                {
                    continue;
                }

                if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long creation))
                {
                    creation = 0;
                }

                string name = parts[3];
                string? imagePath = string.IsNullOrEmpty(parts[4]) ? null : parts[4];
                if (!seen.Add(pid))
                {
                    continue;
                }

                ProcessKey? key = creation > 0 ? new ProcessKey(pid, creation) : null;
                var occupant = new FileOccupant(pid, key, name, imagePath, null, FileOccupancySource.HandleScan, IsPartial: false);
                occupants.Add(occupant);
                progress?.Report(new FileOccupancyProgress("handle-scan", Math.Min(90, 55 + occupants.Count * 4), null, occupants));
            }

            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            bool partial = helperStatus == "partial" || helperStatus == "error" || process.ExitCode != 0;
            string? note = helperNote;
            if (helperStatus == "error" && string.IsNullOrEmpty(note))
            {
                note = "句柄扫描辅助进程失败";
            }

            return (occupants, partial, false, note);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            KillAndWait(process);
            return (occupants, true, false, "句柄扫描已取消，已终止辅助进程并返回部分结果");
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            KillAndWait(process);
            return (occupants, true, timedOut, "句柄扫描超时，已终止辅助进程并返回部分结果");
        }
    }

    private static void KillAndWait(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        try
        {
            process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private string? ResolveHelperPath()
    {
        if (string.IsNullOrWhiteSpace(_helperPath) || !File.Exists(_helperPath))
        {
            return null;
        }

        string fileName = Path.GetFileNameWithoutExtension(_helperPath);
        return fileName.Equals("WinTask", StringComparison.OrdinalIgnoreCase) ? _helperPath : null;
    }

    private static unsafe string ReadFixedString(char* buffer, int capacity)
    {
        int length = 0;
        while (length < capacity && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? string.Empty : new string(buffer, 0, length);
    }
}

/// <summary>
/// System handle table scanner used by the --file-handle-scan helper (and as in-process fallback).
/// Matches file objects by volume serial + file index so hard links and directory descendants work.
/// </summary>
public static unsafe class WindowsFileHandleScanner
{
    private const int SystemExtendedHandleInformation = 64;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const uint ProcessDupHandle = 0x0040;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint DuplicateSameAccess = 0x00000002;
    private const int FileReadAttributes = 0x0080;
    private const int FileShareAll = 0x00000007;
    private const int OpenExisting = 3;
    private const int FileFlagBackupSemantics = 0x02000000;
    private const int MaxDirectoryIdentities = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemHandleTableEntryInfoEx
    {
        public nint Object;
        public nuint UniqueProcessId;
        public nuint HandleValue;
        public uint GrantedAccess;
        public ushort CreatorBackTraceIndex;
        public ushort ObjectTypeIndex;
        public uint HandleAttributes;
        public uint Reserved;
    }

    private readonly record struct FileIdentity(uint VolumeSerial, ulong FileIndex);

    /// <summary>Entry point for `WinTask --file-handle-scan &lt;path&gt; [--recursive]`.</summary>
    public static int RunCli(string path, bool recursive)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch (IOException)
        {
        }

        try
        {
            bool partial = Scan(path, recursive, occupant =>
            {
                string image = occupant.Path ?? string.Empty;
                string creation = occupant.Key?.CreationTime100ns.ToString(CultureInfo.InvariantCulture) ?? "0";
                Console.Out.Write("OCC\t");
                Console.Out.Write(occupant.Pid.ToString(CultureInfo.InvariantCulture));
                Console.Out.Write('\t');
                Console.Out.Write(creation);
                Console.Out.Write('\t');
                Console.Out.Write(Sanitize(occupant.Name));
                Console.Out.Write('\t');
                Console.Out.WriteLine(Sanitize(image));
            }, CancellationToken.None);
            Console.Out.WriteLine("STATUS\t" + (partial ? "partial" : "complete") + "\t" + (partial ? "部分进程句柄不可读" : string.Empty));
            return partial ? 3 : 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Out.WriteLine("STATUS\terror\t" + Sanitize(ex.GetType().Name));
            Console.Error.WriteLine(ex.GetType().Name);
            return 1;
        }
    }

    /// <summary>Scans all processes' file handles for the target path; returns true when results are partial.</summary>
    public static bool Scan(string path, bool includeChildren, Action<FileOccupant> onFound, CancellationToken cancellationToken)
    {
        bool isDirectory = Directory.Exists(path);
        if (!isDirectory && !File.Exists(path))
        {
            return false;
        }

        var identities = new HashSet<FileIdentity>();
        nint targetHandle = NativeMethods.CreateFileW(path, FileReadAttributes, FileShareAll, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (targetHandle == 0 || targetHandle == -1)
        {
            return true;
        }

        try
        {
            if (NativeMethods.GetFileInformationByHandle(targetHandle, out NativeMethods.ByHandleFileInformation info) == 0)
            {
                return true;
            }

            identities.Add(new FileIdentity(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow));

            if (isDirectory && includeChildren)
            {
                AddDirectoryIdentities(path, identities, cancellationToken);
            }

            ushort fileTypeIndex = FindFileTypeIndex(targetHandle, NativeMethods.GetCurrentProcessId());
            if (fileTypeIndex == 0)
            {
                return true;
            }

            byte[] handlesBuffer = ReadSystemHandles(cancellationToken);
            if (handlesBuffer.Length == 0)
            {
                return true;
            }

            bool partial = false;
            var processHandles = new Dictionary<uint, nint>();
            var foundPids = new HashSet<uint>();
            nint currentProcess = NativeMethods.GetCurrentProcess();
            uint selfPid = NativeMethods.GetCurrentProcessId();
            try
            {
                fixed (byte* basePtr = handlesBuffer)
                {
                    ulong count = *(ulong*)basePtr;
                    var entries = (SystemHandleTableEntryInfoEx*)(basePtr + 16);
                    int entrySize = sizeof(SystemHandleTableEntryInfoEx);
                    if (entrySize != 40)
                    {
                        return true;
                    }

                    // Guard against corrupt/oversized counts in the native buffer.
                    ulong maxEntries = (ulong)((handlesBuffer.Length - 16) / entrySize);
                    if (count > maxEntries)
                    {
                        count = maxEntries;
                    }

                    for (ulong i = 0; i < count; i++)
                    {
                        if ((i & 0xFF) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        SystemHandleTableEntryInfoEx entry = entries[i];
                        if (entry.ObjectTypeIndex != fileTypeIndex)
                        {
                            continue;
                        }

                        uint pid = (uint)entry.UniqueProcessId;
                        if (pid == 0 || pid == selfPid)
                        {
                            continue;
                        }

                        if (!processHandles.TryGetValue(pid, out nint processHandle))
                        {
                            processHandle = NativeMethods.OpenProcess(ProcessDupHandle, 0, pid);
                            processHandles[pid] = processHandle;
                        }

                        if (processHandle == 0)
                        {
                            partial = true;
                            continue;
                        }

                        if (NativeMethods.DuplicateHandle(processHandle, (nint)entry.HandleValue, currentProcess, out nint duplicated, 0, 0, DuplicateSameAccess) == 0)
                        {
                            continue;
                        }

                        try
                        {
                            // Skip pipes, consoles and other non-disk file objects: querying their
                            // file information can block indefinitely on slow or broken endpoints.
                            if (NativeMethods.GetFileType(duplicated) == 1
                                && NativeMethods.GetFileInformationByHandle(duplicated, out NativeMethods.ByHandleFileInformation fileInfo) != 0)
                            {
                                var id = new FileIdentity(fileInfo.VolumeSerialNumber, ((ulong)fileInfo.FileIndexHigh << 32) | fileInfo.FileIndexLow);
                                if (identities.Contains(id) && foundPids.Add(pid))
                                {
                                    onFound(CreateOccupant(pid));
                                }
                            }
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(duplicated);
                        }
                    }
                }
            }
            finally
            {
                foreach (nint handle in processHandles.Values)
                {
                    if (handle != 0)
                    {
                        NativeMethods.CloseHandle(handle);
                    }
                }
            }

            return partial;
        }
        finally
        {
            NativeMethods.CloseHandle(targetHandle);
        }
    }

    private static void AddDirectoryIdentities(string directory, HashSet<FileIdentity> identities, CancellationToken cancellationToken)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint,
            };
            int count = 0;
            foreach (string file in Directory.EnumerateFiles(directory, "*", options))
            {
                if (++count > MaxDirectoryIdentities)
                {
                    break;
                }

                if ((count & 0x3F) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                nint handle = NativeMethods.CreateFileW(file, FileReadAttributes, FileShareAll, 0, OpenExisting, 0, 0);
                if (handle == 0 || handle == -1)
                {
                    continue;
                }

                try
                {
                    if (NativeMethods.GetFileInformationByHandle(handle, out NativeMethods.ByHandleFileInformation info) != 0)
                    {
                        identities.Add(new FileIdentity(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow));
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(handle);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static ushort FindFileTypeIndex(nint fileHandle, uint selfPid)
    {
        byte[] buffer = ReadSystemHandles(CancellationToken.None);
        if (buffer.Length == 0)
        {
            return 0;
        }

        fixed (byte* basePtr = buffer)
        {
            ulong count = *(ulong*)basePtr;
            var entries = (SystemHandleTableEntryInfoEx*)(basePtr + 16);
            ulong maxEntries = (ulong)((buffer.Length - 16) / sizeof(SystemHandleTableEntryInfoEx));
            if (count > maxEntries)
            {
                count = maxEntries;
            }

            for (ulong i = 0; i < count; i++)
            {
                SystemHandleTableEntryInfoEx entry = entries[i];
                if ((uint)entry.UniqueProcessId == selfPid && entry.HandleValue == (nuint)fileHandle)
                {
                    return entry.ObjectTypeIndex;
                }
            }
        }

        return 0;
    }

    private static byte[] ReadSystemHandles(CancellationToken cancellationToken)
    {
        int size = 1024 * 1024;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] buffer = new byte[size];
            int status;
            fixed (byte* ptr = buffer)
            {
                status = NativeMethods.NtQuerySystemInformation(SystemExtendedHandleInformation, ptr, buffer.Length, out _);
            }

            if (status == 0)
            {
                return buffer;
            }

            if (status != StatusInfoLengthMismatch || size >= 128 * 1024 * 1024)
            {
                return [];
            }

            size *= 2;
        }

        return [];
    }

    private static FileOccupant CreateOccupant(uint pid)
    {
        string? imagePath = WindowsNative.GetProcessImagePath(pid);
        string name = string.IsNullOrEmpty(imagePath) ? "PID " + pid.ToString(CultureInfo.InvariantCulture) : Path.GetFileName(imagePath!);
        long creation = 0;
        nint handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, 0, pid);
        if (handle != 0)
        {
            try
            {
                if (NativeMethods.GetProcessTimes(handle, out long creationTime, out _, out _, out _) != 0)
                {
                    creation = creationTime;
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        ProcessKey? key = creation > 0 ? new ProcessKey(pid, creation) : null;
        return new FileOccupant(pid, key, name, imagePath, null, FileOccupancySource.HandleScan);
    }

    private static string Sanitize(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
