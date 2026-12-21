using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Context the shared policy needs to judge a command consistently across all UI entry points.</summary>
public sealed record CommandPolicyContext(
    uint SelfPid,
    bool IsElevated,
    int TargetCount = 1,
    bool TreeContainsProtected = false);

/// <summary>
/// Shared command policy from docs/wintask-security-ipc-design.md §1.2/§1.3/§3.
/// Every UI entry point (context menu, palette, shortcuts, sheet) uses this single policy.
/// </summary>
public static class CommandPolicy
{
    public const string NoVisibleWindowCode = "E_NO_VISIBLE_WINDOW";

    private static readonly HashSet<string> s_systemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost.exe",
        "explorer.exe",
        "taskhostw.exe",
        "conhost.exe",
        "dllhost.exe",
        "sihost.exe",
        "fontdrvhost.exe",
        "SearchIndexer.exe",
        "spoolsv.exe",
        "WmiPrvSE.exe",
        "RuntimeBroker.exe",
    };

    public static CommandPolicyDecision Evaluate(ProcessCommand command, ProcessRow? target, CommandPolicyContext context)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        switch (command.Kind)
        {
            case ProcessCommandKind.RunNewTask:
                return string.IsNullOrWhiteSpace(command.ExecutablePath)
                    ? CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "请输入要运行的程序")
                    : CommandPolicyDecision.Allow();

            case ProcessCommandKind.Copy:
                return CommandPolicyDecision.Allow();

            case ProcessCommandKind.RestartExplorer:
                if (target is not null && !ProcessProtectionPolicy.IsExplorer(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "仅资源管理器支持重新启动");
                }

                bool explorerElevated = target?.IsElevated == true && !context.IsElevated;
                return CommandPolicyDecision.Confirm(needsAdministrator: explorerElevated);

            case ProcessCommandKind.EndProcessTree:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                if (context.TreeContainsProtected || ProcessProtectionPolicy.IsHardProtected(target!, context.SelfPid))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.ProtectedProcess, "进程树包含受保护进程，无法结束");
                }

                return CommandPolicyDecision.Confirm(needsAdministrator: target!.IsElevated && !context.IsElevated);

            case ProcessCommandKind.EndProcess:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                if (ProcessProtectionPolicy.IsHardProtected(target!, context.SelfPid))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法结束");
                }

                bool needsAdmin = target!.IsElevated && !context.IsElevated;
                if (context.TargetCount > 1 || IsSystemProcess(target))
                {
                    return CommandPolicyDecision.Confirm(needsAdministrator: needsAdmin);
                }

                return CommandPolicyDecision.Allow(needsAdministrator: needsAdmin, destructive: true);

            case ProcessCommandKind.SetPriority:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                if (ProcessProtectionPolicy.IsHardProtected(target!, context.SelfPid))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法修改优先级");
                }

                if (command.Priority is null)
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "缺少优先级参数");
                }

                bool priorityAdmin = target!.IsElevated && !context.IsElevated;
                return command.Priority == ProcessPriorityLevel.Realtime || context.TargetCount > 1
                    ? CommandPolicyDecision.Confirm(needsAdministrator: priorityAdmin)
                    : CommandPolicyDecision.Allow(needsAdministrator: priorityAdmin);

            case ProcessCommandKind.SetEfficiencyMode:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                if (ProcessProtectionPolicy.IsHardProtected(target!, context.SelfPid))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法切换效率模式");
                }

                if (context.TargetCount > 1)
                {
                    return CommandPolicyDecision.Confirm(needsAdministrator: target!.IsElevated && !context.IsElevated);
                }

                return CommandPolicyDecision.Allow(needsAdministrator: target!.IsElevated && !context.IsElevated);

            case ProcessCommandKind.Suspend:
            case ProcessCommandKind.Resume:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                if (ProcessProtectionPolicy.IsHardProtected(target!, context.SelfPid))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.ProtectedProcess, "受保护进程，无法暂停或恢复");
                }

                if (command.IsFrozen || target!.Flags.HasFlag(ProcessFlags.Frozen))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.FrozenProcess, "进程已冻结，拒绝暂停或恢复");
                }

                if (context.TargetCount > 1)
                {
                    return CommandPolicyDecision.Confirm(needsAdministrator: target.IsElevated && !context.IsElevated);
                }

                return CommandPolicyDecision.Allow(needsAdministrator: target.IsElevated && !context.IsElevated);

            case ProcessCommandKind.SwitchToWindow:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                // Window activation is never routed through the elevated helper whitelist.
                return target!.HasVisibleWindow
                    ? CommandPolicyDecision.Allow()
                    : CommandPolicyDecision.Deny(NoVisibleWindowCode, "该进程没有可见窗口");

            case ProcessCommandKind.OpenFileLocation:
                if (!HasTarget(target))
                {
                    return CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "目标进程已退出");
                }

                return string.IsNullOrWhiteSpace(target!.Path)
                    ? CommandPolicyDecision.Deny(WinTaskErrorCodes.InvalidArgument, "缺少可执行文件路径")
                    : CommandPolicyDecision.Allow();

            default:
                return CommandPolicyDecision.Deny(WinTaskErrorCodes.NotSupported, "不支持的命令");
        }
    }

    public static bool IsSystemProcess(ProcessRow row) => s_systemProcessNames.Contains(row.Name);

    private static bool HasTarget(ProcessRow? target) => target is not null && !target.Key.IsEmpty;
}

/// <summary>Process tree helpers for grouping and tree termination.</summary>
public static class ProcessTreeLogic
{
    /// <summary>Returns the root process followed by all descendants (parents before children), cycle-safe.</summary>
    public static List<ProcessRow> CollectTree(IReadOnlyList<ProcessRow> rows, ProcessKey rootKey)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var byPid = new Dictionary<uint, List<ProcessRow>>();
        ProcessRow? root = null;
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRow row = rows[i];
            if (row.Key.Equals(rootKey))
            {
                root = row;
            }

            if (!byPid.TryGetValue(row.ParentPid, out List<ProcessRow>? children))
            {
                children = [];
                byPid.Add(row.ParentPid, children);
            }

            children.Add(row);
        }

        var result = new List<ProcessRow>();
        if (root is null)
        {
            return result;
        }

        var visited = new HashSet<ProcessKey>();
        var stack = new Stack<ProcessRow>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ProcessRow current = stack.Pop();
            if (!visited.Add(current.Key))
            {
                continue;
            }

            result.Add(current);
            if (!byPid.TryGetValue(current.Key.Pid, out List<ProcessRow>? children))
            {
                continue;
            }

            for (int i = children.Count - 1; i >= 0; i--)
            {
                ProcessRow child = children[i];
                if (!child.Key.Equals(current.Key) && !visited.Contains(child.Key))
                {
                    stack.Push(child);
                }
            }
        }

        return result;
    }

    public static bool ContainsProtected(IReadOnlyList<ProcessRow> rows, uint selfPid)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (ProcessProtectionPolicy.IsHardProtected(rows[i], selfPid))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Columnar tree collection for command boundaries (rows materialized only when needed).</summary>
    public static List<ProcessRowView> CollectTreeViews(IReadOnlyList<ProcessRowView> rows, ProcessKey rootKey)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var byPid = new Dictionary<uint, List<ProcessRowView>>();
        ProcessRowView root = default;
        bool hasRoot = false;
        for (int i = 0; i < rows.Count; i++)
        {
            ProcessRowView row = rows[i];
            if (row.Key.Equals(rootKey))
            {
                root = row;
                hasRoot = true;
            }

            if (!byPid.TryGetValue(row.ParentPid, out List<ProcessRowView>? children))
            {
                children = [];
                byPid.Add(row.ParentPid, children);
            }

            children.Add(row);
        }

        var result = new List<ProcessRowView>();
        if (!hasRoot)
        {
            return result;
        }

        var visited = new HashSet<ProcessKey>();
        var stack = new Stack<ProcessRowView>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ProcessRowView current = stack.Pop();
            if (!visited.Add(current.Key))
            {
                continue;
            }

            result.Add(current);
            if (!byPid.TryGetValue(current.Key.Pid, out List<ProcessRowView>? children))
            {
                continue;
            }

            for (int i = children.Count - 1; i >= 0; i--)
            {
                ProcessRowView child = children[i];
                if (!child.Key.Equals(current.Key) && !visited.Contains(child.Key))
                {
                    stack.Push(child);
                }
            }
        }

        return result;
    }

    public static bool ContainsProtectedViews(IReadOnlyList<ProcessRowView> rows, uint selfPid)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (ProcessProtectionPolicy.IsHardProtected(rows[i], selfPid))
            {
                return true;
            }
        }

        return false;
    }
}
