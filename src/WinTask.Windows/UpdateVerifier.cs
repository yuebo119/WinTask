using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Shared update helpers: SHA-256, package signature policy, version comparison and portable exe replacement.</summary>
public static class UpdateVerifier
{
    public static bool IsValidSha256(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    public static string ComputeSha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string ComputeSha256Hex(string filePath)
    {
        using FileStream stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static bool VerifyFileHash(string filePath, string? expectedSha256) =>
        IsValidSha256(expectedSha256)
        && string.Equals(ComputeSha256Hex(filePath), expectedSha256, StringComparison.OrdinalIgnoreCase);

    public static bool HasPeHeader(string filePath)
    {
        try
        {
            using FileStream stream = File.OpenRead(filePath);
            int first = stream.ReadByte();
            int second = stream.ReadByte();
            return first == 'M' && second == 'Z';
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool VerifyAuthenticode(string filePath) =>
        File.Exists(filePath) && WindowsNative.GetSignatureStatus(filePath, allowCatalog: false) == "有效";

    /// <summary>Parses a stable SemVer x.y.z (optional leading v and build metadata; prerelease is rejected).</summary>
    public static bool TryParseStableVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
        {
            value = value[1..];
        }

        int plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        if (value.IndexOf('-') >= 0)
        {
            return false;
        }

        return TryParseNumericVersion(value, out version);
    }

    /// <summary>
    /// Parses the running application version. Prerelease labels such as "-dev" are accepted for
    /// the current build (a matching stable release is considered newer), while update candidates
    /// must still be stable versions parsed by <see cref="TryParseStableVersion"/>.
    /// </summary>
    public static bool TryParseCurrentVersion(string? text, out Version version, out bool isPrerelease)
    {
        version = new Version(0, 0, 0);
        isPrerelease = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
        {
            value = value[1..];
        }

        int plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        int dash = value.IndexOf('-');
        if (dash >= 0)
        {
            isPrerelease = true;
            value = value[..dash];
        }

        return TryParseNumericVersion(value, out version);
    }

    public static bool IsAllowedUpgrade(string currentVersion, string? candidateVersion)
    {
        if (!TryParseCurrentVersion(currentVersion, out Version? current, out bool currentPrerelease)
            || !TryParseStableVersion(candidateVersion, out Version? candidate))
        {
            return false;
        }

        return currentPrerelease ? candidate >= current : candidate > current;
    }

    private static bool TryParseNumericVersion(string value, out Version version)
    {
        version = new Version(0, 0, 0);
        string[] parts = value.Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        version = new Version(major, minor, patch);
        return true;
    }
}

/// <summary>Portable-exe swap with .old backup and rollback; the running process is never replaced in place.</summary>
public static class UpdateInstaller
{
    public static Result<bool> Apply(string newExecutablePath, string targetExecutablePath)
    {
        if (!File.Exists(newExecutablePath) || string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "更新包或目标路径无效", "update-apply");
        }

        string backupPath = targetExecutablePath + ".old";
        string stagingPath = targetExecutablePath + ".new";
        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(targetExecutablePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(newExecutablePath, stagingPath, overwrite: true);
            if (File.Exists(targetExecutablePath))
            {
                File.Copy(targetExecutablePath, backupPath, overwrite: true);
            }

            File.Move(stagingPath, targetExecutablePath, overwrite: true);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(stagingPath);
            return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "应用更新失败，已保留旧版本", "update-apply");
        }
    }

    public static Result<bool> Rollback(string targetExecutablePath)
    {
        string backupPath = targetExecutablePath + ".old";
        if (!File.Exists(backupPath))
        {
            return Result<bool>.Failure(WinTaskErrorCodes.InvalidState, "没有可回滚的旧版本备份", "update-rollback");
        }

        try
        {
            File.Move(backupPath, targetExecutablePath, overwrite: true);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "回滚旧版本失败", "update-rollback");
        }
    }

    internal static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}

/// <summary>
/// Runs from a temporary copy of the current exe. It waits for the old process to exit, verifies the
/// downloaded package hash/signature, swaps the target exe with .old backup and relaunches it.
/// </summary>
public static class UpdaterRunner
{
    private const int ParentWaitMs = 15000;
    private const int LaunchHealthCheckMs = 5000;

    public static int Run(string packagePath, string targetPath, string expectedSha256, int waitPid) =>
        Apply(packagePath, targetPath, expectedSha256, waitPid, launchTarget: true);

    public static int Apply(string packagePath, string targetPath, string expectedSha256, int waitPid, bool launchTarget)
    {
        if (waitPid > 0 && !WaitForProcessExit(waitPid, ParentWaitMs))
        {
            return 5;
        }

        if (!UpdateVerifier.IsValidSha256(expectedSha256) || !UpdateVerifier.VerifyFileHash(packagePath, expectedSha256))
        {
            RestartTarget(targetPath, launchTarget);
            return 4;
        }

        string signature = WindowsNative.GetSignatureStatus(packagePath, allowCatalog: false);
        if (signature is not ("有效" or "未签名"))
        {
            RestartTarget(targetPath, launchTarget);
            return 3;
        }

        Result<bool> applied = UpdateInstaller.Apply(packagePath, targetPath);
        if (!applied.IsSuccess)
        {
            RestartTarget(targetPath, launchTarget);
            return 1;
        }

        UpdateInstaller.TryDelete(packagePath);
        if (!launchTarget)
        {
            return 0;
        }

        using Process? started = TryStartProcess(targetPath);
        if (started is null)
        {
            UpdateInstaller.Rollback(targetPath);
            using Process? failedFallback = TryStartProcess(targetPath);
            return 1;
        }

        if (!started.WaitForExit(LaunchHealthCheckMs))
        {
            // New version stayed alive for the whole health window; keep it and drop the backup.
            UpdateInstaller.TryDelete(targetPath + ".old");
            return 0;
        }

        // Exiting before the health window ends (even with code 0, e.g. single-instance forwarding or
        // a crash handler) is not proof of a healthy update: roll back and relaunch the old version.
        UpdateInstaller.Rollback(targetPath);
        using Process? fallback = TryStartProcess(targetPath);
        return 1;
    }

    private static bool WaitForProcessExit(int pid, int timeoutMs)
    {
        try
        {
            using Process parent = Process.GetProcessById(pid);
            return parent.HasExited || parent.WaitForExit(timeoutMs);
        }
        catch (ArgumentException)
        {
            // Parent already exited.
            return true;
        }
        catch (InvalidOperationException)
        {
            // Parent exited between lookup and wait.
            return true;
        }
    }

    private static void RestartTarget(string targetPath, bool launchTarget)
    {
        if (!launchTarget || !File.Exists(targetPath))
        {
            return;
        }

        using Process? restarted = TryStartProcess(targetPath);
    }

    private static Process? TryStartProcess(string path)
    {
        try
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
