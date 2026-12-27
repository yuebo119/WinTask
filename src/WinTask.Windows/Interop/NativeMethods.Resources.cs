using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

internal static unsafe partial class NativeMethods
{
    /// <summary>
    /// PROCESS_MEMORY_COUNTERS_EX2 (96 bytes on x64): extends EX with PrivateWorkingSetSize and
    /// SharedCommitUsage so probes can report private working set without a performance counter.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessMemoryCountersEx2
    {
        internal uint Size;
        internal uint PageFaultCount;
        internal nuint PeakWorkingSetSize;
        internal nuint WorkingSetSize;
        internal nuint QuotaPeakPagedPoolUsage;
        internal nuint QuotaPagedPoolUsage;
        internal nuint QuotaPeakNonPagedPoolUsage;
        internal nuint QuotaNonPagedPoolUsage;
        internal nuint PagefileUsage;
        internal nuint PeakPagefileUsage;
        internal nuint PrivateUsage;
        internal nuint PrivateWorkingSetSize;
        internal ulong SharedCommitUsage;
    }

    [LibraryImport("psapi.dll", SetLastError = true, EntryPoint = "GetProcessMemoryInfo")]
    internal static partial int GetProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx2 counters, uint size);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetGuiResources(nint process, uint flags);
}
