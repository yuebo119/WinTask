using System.Runtime.InteropServices;

namespace WinTask.Windows;

/// <summary>Phase 0 platform placeholder. Real NT/PDH/ETW adapters land behind Engine ports in 0.1.0.</summary>
public static class WindowsEnvironment
{
    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    public static string Describe() =>
        $"Windows adapter placeholder ({(IsWindows ? "Windows" : "non-Windows")}, {RuntimeInformation.ProcessArchitecture})";
}
