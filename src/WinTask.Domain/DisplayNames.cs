using System;
using System.Collections.Generic;
using System.Globalization;

namespace WinTask.Domain;

/// <summary>
/// Builds human-friendly application/component names from executable version resources
/// (localized FileDescription/ProductName), service-host ownership and Chromium/Electron child
/// process command-line roles. Raw process names remain intact for identity, rules and commands.
/// </summary>
public static class ProcessFriendlyName
{
    private static readonly HashSet<string> s_knownChromiumNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedge.exe", "chrome.exe", "msedgewebview2.exe", "brave.exe", "vivaldi.exe", "opera.exe",
        "chromium.exe", "electron.exe", "Code.exe", "ZCode.exe", "Cursor.exe", "Discord.exe",
        "Slack.exe", "Teams.exe", "ms-teams.exe", "Windsurf.exe", "Spotify.exe", "msedge_proxy.exe",
    };

    private static readonly string[] s_chromiumMarkers =
    [
        "--field-trial-handle=", "--renderer-client-id=", "--mojo-platform-channel-handle=",
        "--service-sandbox-type=", "--utility-sub-type=", "--extension-process", "--gpu-preferences=",
    ];

    public static string? Resolve(
        string processName,
        string? fileDescription,
        string? productName,
        string? commandLine,
        string? serviceHostName = null,
        int serviceHostCount = 0,
        bool chinese = false)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return null;
        }

        if (IsServiceHost(processName) && !string.IsNullOrWhiteSpace(serviceHostName))
        {
            string hostName = serviceHostName.Trim();
            if (chinese)
            {
                return serviceHostCount > 1
                    ? string.Create(CultureInfo.InvariantCulture, $"服务主机: {hostName} 等 {serviceHostCount} 个服务")
                    : "服务主机: " + hostName;
            }

            return serviceHostCount > 1
                ? string.Create(CultureInfo.InvariantCulture, $"Service Host: {hostName} (+{serviceHostCount - 1})")
                : "Service Host: " + hostName;
        }

        if (!string.IsNullOrWhiteSpace(commandLine)
            && TryResolveBrowserChildRole(processName, commandLine, chinese, out string? role))
        {
            return role;
        }

        string? description = Clean(fileDescription, processName);
        if (description is not null)
        {
            return description;
        }

        string? product = Clean(productName, processName);
        if (product is not null && !IsGenericProductName(product))
        {
            return product;
        }

        return null;
    }

    public static bool IsServiceHost(string processName) =>
        processName.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)
        || processName.Equals("svchost", StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? value, string processName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        string stem = StripExe(processName);
        if (trimmed.Length == 0
            || trimmed.Equals(processName, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(stem, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Application", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    private static bool IsGenericProductName(string productName) =>
        productName.Contains("Operating System", StringComparison.OrdinalIgnoreCase)
        || productName.Equals("Microsoft Windows", StringComparison.OrdinalIgnoreCase);

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static bool TryResolveBrowserChildRole(string processName, string commandLine, bool chinese, out string? role)
    {
        role = null;
        if (!TryGetSwitchValue(commandLine, "--type=", out string? processType) || string.IsNullOrEmpty(processType))
        {
            return false;
        }

        bool chromiumProcess = s_knownChromiumNames.Contains(processName);
        if (!chromiumProcess)
        {
            for (int i = 0; i < s_chromiumMarkers.Length; i++)
            {
                if (commandLine.Contains(s_chromiumMarkers[i], StringComparison.OrdinalIgnoreCase))
                {
                    chromiumProcess = true;
                    break;
                }
            }
        }

        if (!chromiumProcess)
        {
            return false;
        }

        if (processType.Equals("renderer", StringComparison.OrdinalIgnoreCase))
        {
            if (commandLine.Contains("--extension-process", StringComparison.OrdinalIgnoreCase))
            {
                role = chinese ? "扩展进程" : "Extension process";
            }
            else if (commandLine.Contains("--service-worker", StringComparison.OrdinalIgnoreCase))
            {
                role = chinese ? "服务工作进程" : "Service worker";
            }
            else
            {
                role = chinese ? "页面渲染器" : "Page renderer";
            }

            return true;
        }

        if (processType.Equals("gpu-process", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "GPU 进程" : "GPU process";
            return true;
        }

        if (processType.Equals("utility", StringComparison.OrdinalIgnoreCase))
        {
            TryGetSwitchValue(commandLine, "--utility-sub-type=", out string? utilityType);
            role = ResolveUtilityRole(utilityType, chinese);
            return true;
        }

        if (processType.Equals("service-worker", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "服务工作进程" : "Service worker";
            return true;
        }

        if (processType.Equals("crashpad-handler", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "崩溃处理程序" : "Crash handler";
            return true;
        }

        if (processType.Equals("zygote", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "沙箱进程" : "Sandbox process";
            return true;
        }

        if (processType.Equals("ppapi", StringComparison.OrdinalIgnoreCase)
            || processType.Equals("ppapi-broker", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "插件进程" : "Plugin process";
            return true;
        }

        if (processType.Equals("broker", StringComparison.OrdinalIgnoreCase))
        {
            role = chinese ? "Broker 进程" : "Broker process";
            return true;
        }

        if (processType.Equals("browser", StringComparison.OrdinalIgnoreCase))
        {
            // Main browser process keeps its localized application name.
            return false;
        }

        role = chinese ? "子进程" : "Child process";
        return true;
    }

    private static string ResolveUtilityRole(string? utilityType, bool chinese)
    {
        if (string.IsNullOrEmpty(utilityType))
        {
            return chinese ? "实用工具" : "Utility";
        }

        (string Key, string Chinese, string English)[] known =
        [
            ("network", "网络服务", "Network service"),
            ("storage", "存储服务", "Storage service"),
            ("audio", "音频服务", "Audio service"),
            ("video_capture", "视频捕获服务", "Video capture service"),
            ("data_decoder", "数据解码服务", "Data decoder service"),
            ("tracing", "跟踪服务", "Tracing service"),
            ("proxy_resolver", "代理解析服务", "Proxy resolver service"),
            ("print", "打印服务", "Print service"),
            ("cert", "证书验证服务", "Certificate verifier service"),
            ("media", "媒体服务", "Media service"),
        ];
        for (int i = 0; i < known.Length; i++)
        {
            if (utilityType.Contains(known[i].Key, StringComparison.OrdinalIgnoreCase))
            {
                return chinese ? known[i].Chinese : known[i].English;
            }
        }

        return chinese ? "实用工具" : "Utility";
    }

    internal static bool TryGetSwitchValue(string commandLine, string prefix, out string? value)
    {
        value = null;
        int index = 0;
        while (index < commandLine.Length)
        {
            while (index < commandLine.Length && char.IsWhiteSpace(commandLine[index]))
            {
                index++;
            }

            if (index >= commandLine.Length)
            {
                break;
            }

            int start = index;
            bool quoted = commandLine[index] == '"';
            if (quoted)
            {
                start = ++index;
                while (index < commandLine.Length && commandLine[index] != '"')
                {
                    index++;
                }

                int end = index;
                if (index < commandLine.Length)
                {
                    index++;
                }

                if (IsSwitch(commandLine, start, end, prefix, out int valueStart))
                {
                    value = commandLine[valueStart..end];
                    return true;
                }

                continue;
            }

            while (index < commandLine.Length && !char.IsWhiteSpace(commandLine[index]))
            {
                index++;
            }

            if (IsSwitch(commandLine, start, index, prefix, out int bareValueStart))
            {
                value = commandLine[bareValueStart..index];
                return true;
            }
        }

        return false;
    }

    private static bool IsSwitch(string commandLine, int start, int end, string prefix, out int valueStart)
    {
        valueStart = start + prefix.Length;
        if (end - start < prefix.Length)
        {
            return false;
        }

        return commandLine.AsSpan(start, prefix.Length).Equals(prefix.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }
}
