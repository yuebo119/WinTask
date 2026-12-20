using System;
using System.IO;
using System.Security.AccessControl;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Restricts WinTask local data (settings/logs) to the current user, SYSTEM and Administrators.</summary>
public static class LocalDataSecurity
{
    public static Result<bool> EnsureUserOnlyDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string? userSid = WindowsNative.GetCurrentUserSidString();
            if (string.IsNullOrEmpty(userSid))
            {
                return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "无法确定当前用户 SID", "acl");
            }

            var info = new DirectoryInfo(directory);
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm($"D:P(A;OICI;FA;;;{userSid})(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)");
            info.SetAccessControl(security);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or PrivilegeNotHeldException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.AccessDenied, "无法设置目录 ACL", "acl");
        }
    }

    public static Result<bool> EnsureUserOnlyFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return Result<bool>.Failure(WinTaskErrorCodes.InvalidArgument, "文件不存在", "acl");
            }

            string? userSid = WindowsNative.GetCurrentUserSidString();
            if (string.IsNullOrEmpty(userSid))
            {
                return Result<bool>.Failure(WinTaskErrorCodes.SourceFailed, "无法确定当前用户 SID", "acl");
            }

            var info = new FileInfo(filePath);
            var security = new FileSecurity();
            security.SetSecurityDescriptorSddlForm($"D:P(A;;FA;;;{userSid})(A;;FA;;;SY)(A;;FA;;;BA)");
            info.SetAccessControl(security);
            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or PrivilegeNotHeldException)
        {
            return Result<bool>.Failure(WinTaskErrorCodes.AccessDenied, "无法设置文件 ACL", "acl");
        }
    }
}
