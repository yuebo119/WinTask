using System;
using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

/// <summary>Source-generated P/Invoke declarations for Win32/NT APIs used by WinTask.Windows.</summary>
internal static unsafe partial class NativeMethods
{
    // ---- kernel32 ----
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint desiredAccess, int inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int TerminateProcess(nint process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetProcessTimes(nint process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [LibraryImport("kernel32.dll")]
    internal static partial int QueryPerformanceCounter(out long counter);

    [LibraryImport("kernel32.dll")]
    internal static partial int QueryPerformanceFrequency(out long frequency);

    [LibraryImport("kernel32.dll")]
    internal static partial void GetSystemTimePreciseAsFileTime(out long fileTime);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int SetPriorityClass(nint process, uint priorityClass);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint GetPriorityClass(nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetProcessInformation(nint process, int infoClass, void* info, uint infoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int SetProcessInformation(nint process, int infoClass, void* info, uint infoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int QueryFullProcessImageNameW(nint process, uint flags, char* exeName, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [LibraryImport("kernel32.dll", SetLastError = true, EntryPoint = "K32GetPerformanceInfo")]
    internal static partial int GetPerformanceInfo(ref PerformanceInformation info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetActiveProcessorCount(ushort groupNumber);

    [LibraryImport("kernel32.dll")]
    internal static partial ulong GetTickCount64();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetSystemFirmwareTable(uint firmwareTableProviderSignature, uint firmwareTableId, byte* buffer, uint bufferSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int EnumSystemFirmwareTables(uint firmwareTableProviderSignature, byte* buffer, uint bufferSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetFirmwareType(int* firmwareType);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetFirmwareEnvironmentVariableExW(string name, string guid, byte* buffer, uint size, uint* attributes);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int DeviceIoControl(nint device, uint ioControlCode, void* inBuffer, uint inBufferSize, void* outBuffer, uint outBufferSize, out uint bytesReturned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint SearchPathW(string? path, string fileName, string? extension, uint bufferLength, char* buffer, char** filePart);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16, EntryPoint = "CreateProcessW")]
    internal static partial int CreateProcessW(string? applicationName, char* commandLine, nint processAttributes, nint threadAttributes, int inheritHandles, uint creationFlags, nint environment, string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetNamedPipeClientProcessId(nint pipe, out uint clientPid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetNamedPipeServerProcessId(nint pipe, out uint serverPid);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentProcessId();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int ProcessIdToSessionId(uint processId, out uint sessionId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetExitCodeProcess(nint process, out uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetVolumePathNameW(string fileName, char* volumePathName, uint bufferLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetLogicalProcessorInformationEx(int relationshipType, void* buffer, ref uint returnedLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetNumaHighestNodeNumber(out uint highestNodeNumber);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int GetNumaNodeProcessorMask(ushort node, out ulong processorMask);

    [LibraryImport("kernel32.dll")]
    internal static partial void GetNativeSystemInfo(out SystemInfo info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int IsWow64Process2(nint process, out ushort processMachine, out ushort nativeMachine);

    [LibraryImport("kernel32.dll")]
    internal static partial int GetSystemPowerStatus(out SystemPowerStatus status);

    [LibraryImport("kernel32.dll")]
    internal static partial int IsProcessorFeaturePresent(uint processorFeature);

    // ---- ntdll ----
    [LibraryImport("ntdll.dll")]
    internal static partial int NtQuerySystemInformation(int systemInformationClass, void* systemInformation, int systemInformationLength, out int returnLength);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtQueryInformationProcess(nint processHandle, int processInformationClass, void* processInformation, int processInformationLength, out int returnLength);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtSuspendProcess(nint processHandle);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtResumeProcess(nint processHandle);

    [LibraryImport("ntdll.dll")]
    internal static partial int RtlGetVersion(ref OsVersionInfoW versionInfo);

    // ---- powrprof ----
    [LibraryImport("powrprof.dll", SetLastError = true)]
    internal static partial uint CallNtPowerInformation(int informationLevel, void* inputBuffer, uint inputBufferLength, void* outputBuffer, uint outputBufferLength);

    // ---- user32 ----
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowVisible(nint window);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    internal static partial int InvalidateRect(nint window, Rect32* rect, int erase);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsHungAppWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowW(string? className, string windowName);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetWinEventHook(
        uint eventMin,
        uint eventMax,
        nint hmodWinEventProc,
        delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void> lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int UnhookWinEvent(nint hWinEventHook);

    [LibraryImport("user32.dll", SetLastError = true, EntryPoint = "GetMessageW")]
    internal static partial int GetMessageW(out Msg msg, nint hwnd, uint msgFilterMin, uint msgFilterMax);

    [LibraryImport("user32.dll")]
    internal static partial int TranslateMessage(ref Msg msg);

    [LibraryImport("user32.dll")]
    internal static partial nint DispatchMessageW(ref Msg msg);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int PointX;
        public int PointY;
        public uint LPrivate;
    }

    // ---- advapi32 ----
    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int GetTokenInformation(nint tokenHandle, int tokenInformationClass, void* tokenInformation, uint tokenInformationLength, out uint returnLength);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int LookupAccountSidW(string? systemName, nint sid, char* name, ref uint nameSize, char* domainName, ref uint domainNameSize, out int sidType);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int ConvertSidToStringSidW(nint sid, out nint stringSid);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int ConvertStringSecurityDescriptorToSecurityDescriptorW(string stringSecurityDescriptor, uint revision, out nint securityDescriptor, out uint securityDescriptorSize);

    // ---- iphlpapi ----
    [LibraryImport("iphlpapi.dll")]
    internal static partial uint GetIfTable2(out nint table);

    [LibraryImport("iphlpapi.dll")]
    internal static partial void FreeMibTable(nint table);

    [LibraryImport("iphlpapi.dll")]
    internal static partial uint GetAdaptersAddresses(uint family, uint flags, nint reserved, nint adapterAddresses, ref uint size);

    // ---- setupapi ----
    [LibraryImport("setupapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint SetupDiGetClassDevsW(Guid* classGuid, string? enumerator, nint parentWindow, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, Guid* interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData, void* detailData, uint detailDataSize, out uint requiredSize, nint deviceInfoData);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    // ---- pdh ----
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhOpenQueryW(string? dataSource, nuint userData, out nint query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhAddEnglishCounterW(nint query, string fullCounterPath, nuint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, ref uint itemCount, nint buffer);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint counterType, out PdhFmtCounterValue value);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCloseQuery(nint query);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhRemoveCounter(nint counter);

    // ---- wintrust ----
    [LibraryImport("wintrust.dll")]
    internal static partial int WinVerifyTrust(nint window, Guid* actionId, void* data);

    // ---- advapi32 ETW ----
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint StartTraceW(out ulong traceHandle, string loggerName, byte* properties);

    [LibraryImport("advapi32.dll")]
    internal static partial ulong OpenTraceW(byte* logfile);

    [LibraryImport("advapi32.dll")]
    internal static partial uint ProcessTrace(ulong* handleArray, uint handleCount, nint startTime, nint endTime);

    [LibraryImport("advapi32.dll")]
    internal static partial uint CloseTrace(ulong traceHandle);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint ControlTraceW(ulong traceHandle, string? instanceName, byte* properties, uint controlCode);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial uint EnableTraceEx2(ulong traceHandle, Guid* providerId, uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, nint enableParameters);

    // ---- dxgi ----
    [LibraryImport("dxgi.dll")]
    internal static partial int CreateDXGIFactory1(Guid* riid, out nint factory);

    // ---- d3dkmt (GPU performance data: temperature / memory clock / node clock) ----
    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTOpenAdapterFromLuid(ref D3dkmtOpenAdapterFromLuid data);

    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTCloseAdapter(ref uint adapter);

    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTQueryAdapterInfo(ref D3dkmtQueryAdapterInfo data);

    // ---- direct3d feature level detection (hardware info, background thread) ----
    [LibraryImport("d3d12.dll")]
    internal static partial int D3D12CreateDevice(nint adapter, int minimumFeatureLevel, Guid* iid, out nint device);

    [LibraryImport("d3d11.dll")]
    internal static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, int* featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out int featureLevel, out nint immediateContext);

    // ---- process icons (direct PE icon resources; no shell extension stack) ----
    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PrivateExtractIconsW(string file, int iconIndex, int cxIcon, int cyIcon, nint* icons, uint* iconIds, uint iconsCount, uint flags);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint ExtractIconExW(string file, int iconIndex, out nint iconLarge, out nint iconSmall, uint icons);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint SHGetFileInfoW(string path, uint fileAttributes, ref ShFileInfo info, uint cbFileInfo, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetIconInfo(nint icon, out IconInfo info);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll", SetLastError = true, EntryPoint = "GetObjectW")]
    internal static partial int GetObject(nint obj, int size, void* buffer);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, ref BitmapInfo info, uint usage);

    [LibraryImport("gdi32.dll", SetLastError = true, EntryPoint = "GetDIBits")]
    internal static partial int GetDIBitsMono(nint dc, nint bitmap, uint start, uint lines, void* bits, ref BitmapInfo1Bpp info, uint usage);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial int DeleteObject(nint obj);

    // ---- Native Wifi (WLAN API) ----
    [LibraryImport("wlanapi.dll")]
    internal static partial uint WlanOpenHandle(uint clientVersion, nint reserved, out uint negotiatedVersion, out nint clientHandle);

    [LibraryImport("wlanapi.dll")]
    internal static partial uint WlanCloseHandle(nint clientHandle, nint reserved);

    [LibraryImport("wlanapi.dll")]
    internal static partial uint WlanQueryInterface(nint clientHandle, ref Guid interfaceGuid, int opCode, nint reserved, out uint dataSize, out nint data, out int opcodeValueType);

    [LibraryImport("wlanapi.dll")]
    internal static partial void WlanFreeMemory(nint memory);
}
