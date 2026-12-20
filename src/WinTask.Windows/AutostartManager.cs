using System;
using System.IO;
using Microsoft.Win32;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Login startup is opt-in and writes only to HKCU Run (user-visible and removable).</summary>
public static class AutostartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WinTask";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static Result<bool> SetEnabled(bool enabled, string? executablePath = null)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                string? exePath = executablePath ?? Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "无法确定程序路径", "autostart");
                }

                key.SetValue(ValueName, $"\"{exePath}\" --background", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return Result<bool>.Success(enabled);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.AccessDenied, "无法写入当前用户启动项", "autostart");
        }
    }
}
