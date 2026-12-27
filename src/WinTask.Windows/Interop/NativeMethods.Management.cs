using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct ServiceStatus
{
    public uint ServiceType;
    public uint CurrentState;
    public uint ControlsAccepted;
    public uint Win32ExitCode;
    public uint ServiceSpecificExitCode;
    public uint CheckPoint;
    public uint WaitHint;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ServiceStatusProcess
{
    public ServiceStatus Status;
    public uint ProcessId;
    public uint ServiceFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EnumServiceStatusProcess
{
    public nint ServiceName;
    public nint DisplayName;
    public ServiceStatusProcess Status;
}

[StructLayout(LayoutKind.Sequential)]
internal struct QueryServiceConfigNative
{
    public uint ServiceType;
    public uint StartType;
    public uint ErrorControl;
    public nint BinaryPathName;
    public nint LoadOrderGroup;
    public uint TagId;
    public nint Dependencies;
    public nint ServiceStartName;
    public nint DisplayName;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ServiceDescriptionNative
{
    public nint Description;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ServiceDelayedAutoStartNative
{
    [MarshalAs(UnmanagedType.Bool)]
    public bool DelayedAutostart;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EnumDependentServiceNative
{
    public nint ServiceName;
    public nint DisplayName;
    public ServiceStatus Status;
}

internal static unsafe partial class NativeMethods
{
    internal const uint ScManagerConnect = 0x0001;
    internal const uint ScManagerEnumerateService = 0x0004;
    internal const uint ServiceQueryConfig = 0x0001;
    internal const uint ServiceChangeConfig = 0x0002;
    internal const uint ServiceStart = 0x0010;
    internal const uint ServiceStop = 0x0020;
    internal const uint ServicePauseContinue = 0x0040;
    internal const uint ServiceQueryStatus = 0x0004;
    internal const uint ServiceDelete = 0x00010000;
    internal const uint ServiceWin32 = 0x00000030;
    internal const uint ServiceStateAll = 0x00000003;
    internal const int ScEnumProcessInfo = 0;
    internal const int ScStatusProcessInfo = 0;
    internal const int ServiceConfigDescription = 1;
    internal const int ServiceConfigDelayedAutoStart = 2;
    internal const uint ServiceControlStop = 0x00000001;
    internal const uint ServiceControlPause = 0x00000002;
    internal const uint ServiceControlContinue = 0x00000003;
    internal const uint ServiceNoChange = 0xFFFFFFFF;
    internal const uint ServiceAutoStart = 2;
    internal const uint ServiceDemandStart = 3;
    internal const uint ServiceDisabled = 4;

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint OpenServiceW(nint scManager, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int CloseServiceHandle(nint handle);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int EnumServicesStatusExW(
        nint scManager,
        int infoLevel,
        uint serviceType,
        uint serviceState,
        byte* buffer,
        uint bufferSize,
        out uint bytesNeeded,
        out uint servicesReturned,
        ref uint resumeHandle,
        string? groupName);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int QueryServiceStatusEx(nint service, int infoLevel, byte* buffer, uint bufferSize, out uint bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int QueryServiceConfigW(nint service, byte* buffer, uint bufferSize, out uint bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int QueryServiceConfig2W(nint service, int infoLevel, byte* buffer, uint bufferSize, out uint bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int EnumDependentServicesW(nint service, uint serviceState, byte* buffer, uint bufferSize, out uint bytesNeeded, out uint servicesReturned);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int StartServiceW(nint service, uint numArgs, nint args);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int ControlService(nint service, uint control, out ServiceStatus status);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int ChangeServiceConfigW(
        nint service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        nint tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int ChangeServiceConfig2W(nint service, int infoLevel, byte* info);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int DeleteService(nint service);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ShFileOperationNative
    {
        public nint Hwnd;
        public uint Func;
        public nint From;
        public nint To;
        public ushort Flags;
        public ushort Padding;
        public int AnyOperationsAborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    internal static partial int SHFileOperationW(ShFileOperationNative* operation);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibTcpRow
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
    }

    // Matches MIB_TCP6ROW_OWNER_PID from tcpmib.h (56 bytes): LocalAddr, LocalScopeId,
    // LocalPort, RemoteAddr, RemoteScopeId, RemotePort, State, OwningPid.
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MibTcp6RowOwnerPid
    {
        public fixed byte LocalAddr[16];
        public uint LocalScopeId;
        public uint LocalPort;
        public fixed byte RemoteAddr[16];
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        public uint LocalPort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MibUdp6RowOwnerPid
    {
        public fixed byte LocalAddr[16];
        public uint LocalScopeId;
        public uint LocalPort;
        public uint OwningPid;
    }

    internal const uint AfInet = 2;
    internal const uint AfInet6 = 23;
    internal const int TcpTableOwnerPidAll = 5;
    internal const int UdpTableOwnerPid = 1;

    [LibraryImport("iphlpapi.dll")]
    internal static partial uint GetExtendedTcpTable(nint tcpTable, ref int size, int order, uint addressFamily, int tableClass, uint reserved);

    [LibraryImport("iphlpapi.dll")]
    internal static partial uint GetExtendedUdpTable(nint udpTable, ref int size, int order, uint addressFamily, int tableClass, uint reserved);

    [LibraryImport("iphlpapi.dll")]
    internal static partial uint SetTcpEntry(MibTcpRow* row);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetFileInformationByHandle(nint file, out ByHandleFileInformation info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint GetFileType(nint file);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int DuplicateHandle(nint sourceProcess, nint sourceHandle, nint targetProcess, out nint targetHandle, uint desiredAccess, int inheritHandle, uint options);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtQueryObject(nint handle, int objectInformationClass, void* objectInformation, uint objectInformationLength, out uint returnLength);

    /// <summary>FILETIME as two DWORDs (4-byte alignment), matching the Win32 definition.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FileTimeNative
    {
        public uint LowDateTime;
        public uint HighDateTime;

        public long ToInt64() => ((long)HighDateTime << 32) | LowDateTime;
    }

    /// <summary>RM_UNIQUE_PROCESS (12 bytes): DWORD ProcessId + FILETIME ProcessStartTime.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RmUniqueProcess
    {
        public uint ProcessId;
        public FileTimeNative ProcessStartTime;
    }

    /// <summary>RM_PROCESS_INFO (668 bytes): unique process + 256-char app name + 64-char service name + 4 DWORDs.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        public fixed char ApplicationName[256];
        public fixed char ServiceShortName[64];
        public uint ApplicationType;
        public uint ApplicationStatus;
        public uint TsSessionId;
        public int Restartable;
    }

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RmStartSession(out uint sessionHandle, uint flags, char* sessionKey);

    [LibraryImport("rstrtmgr.dll")]
    internal static partial int RmEndSession(uint sessionHandle);

    [LibraryImport("rstrtmgr.dll")]
    internal static partial int RmRegisterResources(uint sessionHandle, uint nFiles, nint* fileNames, uint nApplications, nint applications, uint nServices, nint serviceNames);

    [LibraryImport("rstrtmgr.dll")]
    internal static partial int RmGetList(uint sessionHandle, out uint needed, ref uint count, RmProcessInfo* processInfo, out uint rebootReasons);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PointNative
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RectNative
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MsgNative
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public PointNative Point;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WndClassExNative
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        public nint ClassName;
        public nint SmallIcon;
    }

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetWindowTextW(nint hwnd, char* buffer, int maxCount);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetWindowTextLengthW(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsZoomed(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial int BringWindowToTop(nint hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindow(nint hwnd, uint command);

    [LibraryImport("user32.dll")]
    internal static partial int GetWindowRect(nint hwnd, out RectNative rect);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial nint GetWindowLongPtrW(nint hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    internal static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint hwnd, uint attribute, out int value, uint size);

    [LibraryImport("user32.dll")]
    internal static partial int GetCursorPos(out PointNative point);

    [LibraryImport("user32.dll")]
    internal static partial nint WindowFromPoint(PointNative point);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial ushort RegisterClassExW(WndClassExNative* windowClass);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowExW(
        uint exStyle,
        string className,
        string? windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint param);

    [LibraryImport("user32.dll")]
    internal static partial nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint LoadCursorW(nint instance, nint cursorName);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll")]
    internal static partial int GetMessageW(out MsgNative message, nint hwnd, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    internal static partial int TranslateMessage(in MsgNative message);

    [LibraryImport("user32.dll")]
    internal static partial nint DispatchMessageW(in MsgNative message);

    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetProcessAffinityMask(nint process, out nuint processAffinityMask, out nuint systemAffinityMask);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int SetProcessAffinityMask(nint process, nuint processAffinityMask);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtSetInformationProcess(nint process, int infoClass, void* info, uint infoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetSystemCpuSetInformation(nint information, uint bufferLength, out uint returnedLength, nint process, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetProcessDefaultCpuSets(nint process, uint* cpuSetIds, uint cpuSetIdCount, out uint requiredIdCount);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int SetProcessDefaultCpuSets(nint process, uint* cpuSetIds, uint cpuSetIdCount);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetModuleHandleW(string? moduleName);
}
