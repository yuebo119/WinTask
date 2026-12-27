using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

internal static unsafe partial class NativeMethods
{
    // ---- advapi32 wait chain traversal ----
    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial nint OpenThreadWaitChainSession(uint flags, nint callback);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int GetThreadWaitChain(
        nint waitChainHandle,
        nuint context,
        uint flags,
        uint threadId,
        ref uint nodeCount,
        WaitChainNodeInfo* nodes,
        out int isCycle);

    [LibraryImport("advapi32.dll")]
    internal static partial void CloseThreadWaitChainSession(nint handle);

    // ---- toolhelp thread enumeration ----
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int Thread32First(nint snapshot, ref ThreadEntry32 entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial int Thread32Next(nint snapshot, ref ThreadEntry32 entry);

    // ---- crypt32 certificate names ----
    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int CertGetNameStringW(nint certContext, uint type, uint flags, nint typeParameter, char* buffer, int bufferLength);

    // ---- wintrust provider helpers ----
    [LibraryImport("wintrust.dll")]
    internal static partial nint WTHelperProvDataFromStateData(nint stateData);

    [LibraryImport("wintrust.dll")]
    internal static partial nint WTHelperGetProvSignerFromChain(nint providerData, uint signerIndex, int counterSigner, uint counterSignerIndex);

    [LibraryImport("wintrust.dll")]
    internal static partial nint WTHelperGetProvCertFromChain(nint signer, uint certIndex);
}

[StructLayout(LayoutKind.Sequential)]
internal struct ThreadEntry32
{
    public uint Size;
    public uint UsageCount;
    public uint ThreadId;
    public uint OwnerProcessId;
    public int BasePriority;
    public int DeltaPriority;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WctThreadInfo
{
    public uint ProcessId;
    public uint ThreadId;
    public uint WaitTime;
    public uint ContextSwitches;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WctLockInfo
{
    public fixed char ObjectName[128];
    public long Timeout;
    public int Alertable;
}

[StructLayout(LayoutKind.Explicit, Size = 272)]
internal unsafe struct WctNodeUnion
{
    [FieldOffset(0)]
    public WctLockInfo LockObject;

    [FieldOffset(0)]
    public WctThreadInfo ThreadObject;
}

[StructLayout(LayoutKind.Explicit, Size = 280)]
internal unsafe struct WaitChainNodeInfo
{
    [FieldOffset(0)]
    public int ObjectType;

    [FieldOffset(4)]
    public int ObjectStatus;

    [FieldOffset(8)]
    public WctNodeUnion Union;
}
