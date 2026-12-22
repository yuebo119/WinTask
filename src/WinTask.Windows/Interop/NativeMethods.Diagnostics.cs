using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

internal static unsafe partial class NativeMethods
{
    [LibraryImport("advapi32.dll", SetLastError = true)]
    internal static partial int SetTokenInformation(nint tokenHandle, int tokenInformationClass, void* tokenInformation, uint tokenInformationLength);

    [LibraryImport("dbghelp.dll", SetLastError = true)]
    internal static partial int MiniDumpWriteDump(
        nint processHandle,
        uint processId,
        nint fileHandle,
        uint dumpType,
        nint exceptionParam,
        nint userStreamParam,
        nint callbackParam);
}
