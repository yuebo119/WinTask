using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Pure local, deterministic Why Slow engine. Rules run in a fixed order under a 20 ms budget;
/// rules that do not get budget are reported as skipped and the report is marked partial.
/// </summary>
public sealed class DiagnosisEngine
{
    private readonly IReadOnlyList<IDiagnosisRule> _rules;

    public DiagnosisEngine(IEnumerable<IDiagnosisRule>? rules = null)
    {
        _rules = rules is null ? DefaultRules() : new List<IDiagnosisRule>(rules);
    }

    public IReadOnlyList<IDiagnosisRule> Rules => _rules;

    public static IReadOnlyList<IDiagnosisRule> DefaultRules() =>
    [
        new CpuSaturationRule(),
        new MemoryPressureRule(),
        new DiskSlowRule(),
        new GpuBottleneckRule(),
        new AppHangRule(),
        new LeakDiagnosisRule(),
        new NetworkBandwidthRule(),
    ];

    public DiagnosisReport Analyze(DiagnosisInput input, double budgetMs = DiagnosisThresholds.RuleTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(input);
        long started = Stopwatch.GetTimestamp();
        var diagnoses = new List<Diagnosis>();
        List<string>? skipped = null;
        bool partial = false;
        for (int i = 0; i < _rules.Count; i++)
        {
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (elapsed >= budgetMs)
            {
                partial = true;
                (skipped ??= []).Add(_rules[i].Id);
                for (int j = i + 1; j < _rules.Count; j++)
                {
                    skipped.Add(_rules[j].Id);
                }

                break;
            }

            try
            {
                Diagnosis? diagnosis = _rules[i].Evaluate(input);
                if (diagnosis is not null)
                {
                    diagnoses.Add(diagnosis);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                partial = true;
                (skipped ??= []).Add(_rules[i].Id);
            }

            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > budgetMs)
            {
                partial = true;
            }
        }

        diagnoses.Sort(static (a, b) =>
        {
            int cmp = b.Severity.CompareTo(a.Severity);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = b.Confidence.CompareTo(a.Confidence);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.RuleId, b.RuleId);
        });
        double totalMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return new DiagnosisReport(diagnoses, partial, totalMs, input.TimestampUnixMs, skipped);
    }

    internal static ProcessRow? TopBy(IReadOnlyList<ProcessRow> processes, Func<ProcessRow, double?> selector)
    {
        ProcessRow? best = null;
        double bestValue = double.NegativeInfinity;
        for (int i = 0; i < processes.Count; i++)
        {
            double? value = selector(processes[i]);
            if (value is { } v && v > bestValue)
            {
                best = processes[i];
                bestValue = v;
            }
        }

        return best;
    }

    internal static string Format(double value, string format = "0.0") =>
        value.ToString(format, CultureInfo.InvariantCulture);
}

internal sealed class CpuSaturationRule : IDiagnosisRule
{
    public string Id => "cpu.saturation";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        CpuSystemMetrics cpu = input.System.Cpu;
        if (!cpu.TotalPercent.HasValue)
        {
            return null;
        }

        double total = cpu.TotalPercent.Value;
        if (total < DiagnosisThresholds.CpuSaturationPercent)
        {
            return null;
        }

        int highFrames = 0;
        for (int i = 0; i < input.HistoryFrames.Count; i++)
        {
            HistoryFramePoint frame = input.HistoryFrames[i];
            if (frame.CpuPercent is { } value && value >= DiagnosisThresholds.CpuSaturationPercent)
            {
                highFrames++;
            }
        }

        bool sustained = highFrames >= 3;
        ProcessRow? top = DiagnosisEngine.TopBy(input.Processes, static p => p.CpuPercent);
        double topCpu = top?.CpuPercent ?? 0;
        double sumCpu = 0;
        for (int i = 0; i < input.Processes.Count; i++)
        {
            sumCpu += input.Processes[i].CpuPercent ?? 0;
        }

        double share = sumCpu > 0 ? topCpu / sumCpu : 0;
        int hotCores = 0;
        for (int i = 0; i < cpu.Cores.Count; i++)
        {
            if (cpu.Cores[i].UtilizationPercent is { } coreUtilization
                && coreUtilization >= DiagnosisThresholds.SingleCoreSaturationPercent)
            {
                hotCores++;
            }
        }

        bool critical = total >= DiagnosisThresholds.CpuCriticalPercent;
        DiagnosisSeverity severity = critical ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning;
        string summary = sustained
            ? string.Create(CultureInfo.InvariantCulture, $"CPU 持续处于高负载（{total:0.0}%），最近历史中有 {highFrames} 个采样高于 {DiagnosisThresholds.CpuSaturationPercent:0}%。")
            : string.Create(CultureInfo.InvariantCulture, $"CPU 短时升高到 {total:0.0}%，可能是编译、扫描或安装等短时任务；若持续存在请查看 Top 进程。");
        var evidence = new List<DiagnosisEvidence>
        {
            new("总 CPU 利用率", MetricFormatter.FormatPercent(total), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu),
        };
        if (hotCores > 0)
        {
            evidence.Add(new DiagnosisEvidence("满载逻辑处理器", hotCores.ToString(CultureInfo.InvariantCulture) + " 个", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Cpu));
        }

        if (top is not null && top.CpuPercent.HasValue)
        {
            evidence.Add(new DiagnosisEvidence(
                "Top CPU 进程",
                top.Name + " · " + MetricFormatter.FormatPercent(top.CpuPercent.Value),
                DiagnosisEvidenceKind.Process,
                top.Key,
                top.Name));
        }

        var actions = new List<SuggestedAction>();
        if (top is not null)
        {
            actions.Add(new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, Description: "跳转到进程页并打开详情", RequiresConfirmation: false));
        }

        actions.Add(new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对每个逻辑处理器的负载", RequiresConfirmation: false));
        if (input.HistoryAvailable)
        {
            actions.Add(new SuggestedAction("回放该时刻", DiagnosisActionKind.OpenHistoryMoment, TimestampUnixMs: input.TimestampUnixMs, Description: "在历史页回放当前时刻", RequiresConfirmation: false));
        }

        double confidence = sustained ? 0.85 : 0.55;
        if (top is not null && share >= DiagnosisThresholds.CpuDominantProcessShare)
        {
            confidence = Math.Min(0.95, confidence + 0.08);
        }

        string? explanation = top is not null && share >= DiagnosisThresholds.CpuDominantProcessShare
            ? string.Create(CultureInfo.InvariantCulture, $"{top.Name} 占当前进程 CPU 合计的 {share * 100:0}%，是主要贡献者。")
            : "没有单个进程占据绝对多数，可能是多进程并发负载。";
        return new Diagnosis(Id, Version, "CPU 高负载", summary, severity, confidence, DiagnosisStatus.Available, evidence, actions, explanation);
    }
}

internal sealed class MemoryPressureRule : IDiagnosisRule
{
    public string Id => "memory.pressure";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        MemorySystemMetrics memory = input.System.Memory;
        double? usedPercent = memory.UsedPercent;
        double availableRatio = memory.TotalBytes.HasValue && memory.TotalBytes.Value > 0 && memory.AvailableBytes.HasValue
            ? memory.AvailableBytes.Value / (double)memory.TotalBytes.Value
            : 1;
        double commitRatio = memory.CommitLimitBytes.HasValue && memory.CommitLimitBytes.Value > 0 && memory.CommitTotalBytes.HasValue
            ? memory.CommitTotalBytes.Value / (double)memory.CommitLimitBytes.Value
            : 0;
        bool highUsed = usedPercent is { } used && used >= DiagnosisThresholds.MemoryUsedHighPercent;
        bool lowAvailable = availableRatio <= DiagnosisThresholds.MemoryAvailableLowRatio;
        bool highCommit = commitRatio >= DiagnosisThresholds.MemoryCommitHighRatio;
        if (!highUsed && !lowAvailable && !highCommit)
        {
            return null;
        }

        if (!memory.TotalBytes.HasValue && !memory.CommitTotalBytes.HasValue)
        {
            return null;
        }

        ProcessRow? top = DiagnosisEngine.TopBy(input.Processes, static p => p.MemoryBytes);
        DiagnosisSeverity severity = (usedPercent ?? 0) >= 95 || availableRatio <= 0.04 || commitRatio >= 0.98
            ? DiagnosisSeverity.Critical
            : DiagnosisSeverity.Warning;
        var evidence = new List<DiagnosisEvidence>();
        if (usedPercent is { } u)
        {
            evidence.Add(new DiagnosisEvidence("物理内存使用率", MetricFormatter.FormatPercent(u), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Memory));
        }

        if (memory.AvailableBytes.HasValue)
        {
            evidence.Add(new DiagnosisEvidence("可用物理内存", MetricFormatter.FormatBytes(memory.AvailableBytes.Value), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Memory));
        }

        if (highCommit && memory.CommitTotalBytes.HasValue && memory.CommitLimitBytes.HasValue)
        {
            evidence.Add(new DiagnosisEvidence("提交内存", MetricFormatter.FormatBytes(memory.CommitTotalBytes.Value) + " / " + MetricFormatter.FormatBytes(memory.CommitLimitBytes.Value), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Memory));
        }

        if (top is not null && top.MemoryBytes.HasValue)
        {
            evidence.Add(new DiagnosisEvidence("Top 私有工作集进程", top.Name + " · " + MetricFormatter.FormatProcessMemory(top.MemoryBytes.Value), DiagnosisEvidenceKind.Process, top.Key, top.Name));
        }

        var actions = new List<SuggestedAction>();
        if (top is not null)
        {
            actions.Add(new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, Description: "检查该进程的内存占用", RequiresConfirmation: false));
        }

        actions.Add(new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "确认可用内存与提交内存", RequiresConfirmation: false));
        string summary = "物理内存压力偏高，可用内存或提交空间紧张；系统可能开始压缩内存或使用页面文件。";
        string explanation = "内存使用率按“物理总量 − 可用”计算，不把缓存当作已用；如需确认是否出现硬缺页或频繁换页，请结合内存详情判断。";
        return new Diagnosis(Id, Version, "内存压力", summary, severity, 0.8, DiagnosisStatus.Available, evidence, actions, explanation);
    }
}

internal sealed class DiskSlowRule : IDiagnosisRule
{
    public string Id => "disk.slow";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        DiskDeviceMetrics? slowest = null;
        double worstLatency = 0;
        for (int i = 0; i < input.System.Disks.Count; i++)
        {
            DiskDeviceMetrics disk = input.System.Disks[i];
            double latency = disk.AverageResponseMs.HasValue ? disk.AverageResponseMs.Value : 0;
            double queue = disk.QueueLength.HasValue ? disk.QueueLength.Value : 0;
            double activity = disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : 0;
            bool slow = latency >= DiagnosisThresholds.DiskLatencySlowMs
                && (queue >= DiagnosisThresholds.DiskQueueSlow || activity >= DiagnosisThresholds.DiskBusyPercent || latency >= DiagnosisThresholds.DiskLatencyCriticalMs);
            if (slow && latency > worstLatency)
            {
                slowest = disk;
                worstLatency = latency;
            }
        }

        if (slowest is null)
        {
            return null;
        }

        ProcessRow? top = DiagnosisEngine.TopBy(input.Processes, static p => p.DiskBytesPerSecond);
        bool critical = worstLatency >= DiagnosisThresholds.DiskLatencyCriticalMs;
        double activityValue = slowest.ActivityPercent.HasValue ? slowest.ActivityPercent.Value : 0;
        double queueValue = slowest.QueueLength.HasValue ? slowest.QueueLength.Value : 0;
        string summary = string.Create(
            CultureInfo.InvariantCulture,
            $"磁盘 {(string.IsNullOrEmpty(slowest.Name) ? "—" : slowest.Name)} 响应变慢：平均响应 {worstLatency:0.0} ms，活动时间 {activityValue:0.0}%，队列 {queueValue:0.0}。活动时间高不等于已跑满接口带宽。");
        var evidence = new List<DiagnosisEvidence>
        {
            new("平均响应", worstLatency.ToString("0.0", CultureInfo.InvariantCulture) + " ms", DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk),
            new("活动时间 / 队列", activityValue.ToString("0.0", CultureInfo.InvariantCulture) + "% / " + queueValue.ToString("0.0", CultureInfo.InvariantCulture), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk),
        };
        if (slowest.ReadBytesPerSecond.HasValue && slowest.WriteBytesPerSecond.HasValue)
        {
            double totalBytes = slowest.ReadBytesPerSecond.Value + slowest.WriteBytesPerSecond.Value;
            evidence.Add(new DiagnosisEvidence("吞吐", MetricFormatter.FormatBytesPerSecond(totalBytes), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Disk));
        }

        string explanation = "延迟升高且队列积压通常意味着磁盘或存储路径繁忙；请结合吞吐判断，而不是只把 100% 活动时间当作满速。";
        if (top is not null && top.DiskBytesPerSecond.HasValue)
        {
            evidence.Add(new DiagnosisEvidence("Top I/O 进程", top.Name + " · " + MetricFormatter.FormatBytesPerSecond(top.DiskBytesPerSecond.Value), DiagnosisEvidenceKind.Process, top.Key, top.Name));
        }

        if (top is not null && string.Equals(top.Name, "System", StringComparison.OrdinalIgnoreCase))
        {
            explanation += " 当前 Top 为 System，可能主要是文件系统元数据 I/O 或分页，应单独核查。";
        }

        var actions = new List<SuggestedAction>();
        if (top is not null)
        {
            actions.Add(new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, RequiresConfirmation: false));
        }

        actions.Add(new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对磁盘延迟与吞吐", RequiresConfirmation: false));
        return new Diagnosis(Id, Version, "磁盘响应慢", summary, critical ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning, 0.78, DiagnosisStatus.Available, evidence, actions, explanation);
    }
}

internal sealed class GpuBottleneckRule : IDiagnosisRule
{
    public string Id => "gpu.bottleneck";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        GpuAdapterMetrics? busiest = null;
        double bestUtil = 0;
        for (int i = 0; i < input.System.Gpus.Count; i++)
        {
            GpuAdapterMetrics adapter = input.System.Gpus[i];
            if (adapter.IsSoftware)
            {
                continue;
            }

            double util = adapter.UtilizationPercent.HasValue ? adapter.UtilizationPercent.Value : 0;
            if (util >= DiagnosisThresholds.GpuBusyPercent && util > bestUtil)
            {
                busiest = adapter;
                bestUtil = util;
            }
        }

        bool vramHigh = false;
        GpuAdapterMetrics? target = busiest;
        if (target is null)
        {
            for (int i = 0; i < input.System.Gpus.Count; i++)
            {
                GpuAdapterMetrics adapter = input.System.Gpus[i];
                if (adapter.IsSoftware || adapter.DedicatedMemoryBytes <= 0 || !adapter.DedicatedMemoryUsedBytes.HasValue)
                {
                    continue;
                }

                double ratio = adapter.DedicatedMemoryUsedBytes.Value / (double)adapter.DedicatedMemoryBytes;
                if (ratio * 100 >= DiagnosisThresholds.VramHighPercent)
                {
                    vramHigh = true;
                    target = adapter;
                    break;
                }
            }
        }

        if (target is null)
        {
            return null;
        }

        ProcessRow? top = DiagnosisEngine.TopBy(input.Processes, static p => p.GpuPercent);
        string engine = target.BusiestEngine ?? "未知引擎";
        string engineType = ClassifyEngine(engine);
        double? utilization = target.UtilizationPercent.HasValue ? target.UtilizationPercent.Value : null;
        string utilizationText = utilization.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{utilization.Value:0.0}% · {engine}（{engineType}）")
            : "N/A · " + engine + "（" + engineType + "）";
        var evidence = new List<DiagnosisEvidence>
        {
            new("GPU 适配器", target.Name, DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Gpu),
            new("GPU 利用率 / 最忙引擎", utilizationText, DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Gpu),
        };
        if (target.DedicatedMemoryUsedBytes.HasValue && target.DedicatedMemoryBytes > 0)
        {
            evidence.Add(new DiagnosisEvidence(
                "专用显存",
                MetricFormatter.FormatBytes(target.DedicatedMemoryUsedBytes.Value) + " / " + MetricFormatter.FormatBytes(target.DedicatedMemoryBytes),
                DiagnosisEvidenceKind.Metric,
                Metric: HistoryMetricKind.Gpu));
        }

        if (top is not null && top.GpuPercent.HasValue)
        {
            evidence.Add(new DiagnosisEvidence("Top GPU 进程", top.Name + " · " + MetricFormatter.FormatPercent(top.GpuPercent.Value), DiagnosisEvidenceKind.Process, top.Key, top.Name));
        }

        string summary = vramHigh && busiest is null
            ? "GPU 专用显存接近上限，可能出现分配失败或性能下降。"
            : utilization.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $"GPU 持续繁忙（{utilization.Value:0.0}%），最忙引擎为 {engine}（{engineType}）。")
                : "GPU 显存占用接近上限，当前利用率 N/A。";
        var actions = new List<SuggestedAction>
        {
            new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, Description: "核对 GPU 引擎表与显存", RequiresConfirmation: false),
        };
        if (top is not null)
        {
            actions.Add(new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, RequiresConfirmation: false));
        }

        string explanation = "GPU 利用率取最忙引擎并显示引擎名；NPU 不可用或系统未提供时显示 N/A。";
        DiagnosisSeverity severity = utilization is { } utilizationValue && utilizationValue >= DiagnosisThresholds.GpuCriticalPercent
            ? DiagnosisSeverity.Critical
            : DiagnosisSeverity.Warning;
        return new Diagnosis(Id, Version, "GPU 瓶颈", summary, severity, 0.75, DiagnosisStatus.Available, evidence, actions, explanation);
    }

    private static string ClassifyEngine(string engine)
    {
        if (engine.Contains("3D", StringComparison.OrdinalIgnoreCase))
        {
            return "3D";
        }

        if (engine.Contains("Compute", StringComparison.OrdinalIgnoreCase) || engine.Contains("CUDA", StringComparison.OrdinalIgnoreCase))
        {
            return "计算";
        }

        if (engine.Contains("Video", StringComparison.OrdinalIgnoreCase))
        {
            return "视频";
        }

        if (engine.Contains("Neural", StringComparison.OrdinalIgnoreCase) || engine.Contains("NPU", StringComparison.OrdinalIgnoreCase))
        {
            return "Neural";
        }

        return "其他";
    }
}

internal sealed class AppHangRule : IDiagnosisRule
{
    public string Id => "app.hang";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        if (input.WaitChains is null || input.WaitChains.Count == 0)
        {
            return null;
        }

        WaitChainResult? best = null;
        foreach (KeyValuePair<ProcessKey, WaitChainResult> pair in input.WaitChains)
        {
            WaitChainResult result = pair.Value;
            if (result.Error is not null || result.Nodes.Count == 0)
            {
                continue;
            }

            bool interesting = result.HasCycle || result.Nodes.Count > 1;
            if (interesting && (best is null || result.Nodes.Count > best.Nodes.Count))
            {
                best = result;
            }
        }

        if (best is null)
        {
            return null;
        }

        var evidence = new List<DiagnosisEvidence>();
        string chainText = string.Empty;
        for (int i = 0; i < best.Nodes.Count; i++)
        {
            WaitChainNode node = best.Nodes[i];
            string label = node.Kind switch
            {
                WaitChainNodeKind.Thread => "线程",
                WaitChainNodeKind.Process => "进程",
                WaitChainNodeKind.CriticalSection => "临界区",
                WaitChainNodeKind.Mutex => "互斥体",
                WaitChainNodeKind.Semaphore => "信号量",
                WaitChainNodeKind.Event => "事件",
                WaitChainNodeKind.Alpc => "ALPC",
                WaitChainNodeKind.Com => "COM",
                _ => "对象",
            };
            evidence.Add(new DiagnosisEvidence(
                string.Create(CultureInfo.InvariantCulture, $"等待链 #{node.Index + 1} {label}"),
                node.Name + (string.IsNullOrEmpty(node.ObjectName) ? string.Empty : " · " + node.ObjectName) + (node.IsDeadlock ? "（死锁）" : string.Empty),
                DiagnosisEvidenceKind.WaitChain,
                ProcessKey: node.Pid != 0 ? new ProcessKey(node.Pid, 0) : null,
                WaitNode: node));
            chainText += (i == 0 ? string.Empty : " → ") + node.Name;
        }

        string processName = best.Nodes[0].Name;
        string summary = string.Create(CultureInfo.InvariantCulture, $"{processName} 的等待链被阻塞：") + chainText;
        var actions = new List<SuggestedAction>
        {
            new SuggestedAction("查看等待链", DiagnosisActionKind.ShowWaitChain, best.Key, Description: "在进程详情中展开等待链", RequiresConfirmation: false),
        };
        string explanation = best.IsComplete
            ? "等待链遍历完整；可点击节点跳转到对应进程/线程。"
            : "等待链遍历只返回了部分结果（权限不足或超时），请以详情中的提示为准。";
        return new Diagnosis(Id, Version, "应用挂起或等待链阻塞", summary, best.HasCycle ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning, 0.82, best.IsComplete ? DiagnosisStatus.Available : DiagnosisStatus.Partial, evidence, actions, explanation);
    }
}

internal sealed class LeakDiagnosisRule : IDiagnosisRule
{
    public string Id => "leak.detector";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        if (input.LeakHints is null || input.LeakHints.Count == 0)
        {
            return null;
        }

        LeakHint top = input.LeakHints[0];
        for (int i = 1; i < input.LeakHints.Count; i++)
        {
            if (input.LeakHints[i].Severity > top.Severity)
            {
                top = input.LeakHints[i];
            }
        }

        string kindLabel = top.Kind switch
        {
            LeakKind.Handles => "句柄持续增长",
            LeakKind.ChildProcesses => "子进程数量持续增长",
            _ => "残留内存持续增长",
        };
        var evidence = new List<DiagnosisEvidence>
        {
            new("泄漏提示", top.Explanation, DiagnosisEvidenceKind.Process, top.Key, top.Name),
            new("增长 / 阈值", top.Growth.ToString("0.#", CultureInfo.InvariantCulture) + " / " + top.Threshold.ToString("0.#", CultureInfo.InvariantCulture), DiagnosisEvidenceKind.Metric),
        };
        var actions = new List<SuggestedAction>
        {
            new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, RequiresConfirmation: false),
        };
        return new Diagnosis(Id, Version, "疑似资源泄漏：" + kindLabel, top.Name + " 在样本窗口内持续增长，超过阈值；正常高峰也可能触发提示，可忽略或恢复。", top.Severity, 0.65, DiagnosisStatus.Available, evidence, actions, "泄漏提示基于有界样本窗口的相对增长，不是结论；可在提醒设置中关闭。");
    }
}

internal sealed class NetworkBandwidthRule : IDiagnosisRule
{
    public string Id => "network.bandwidth";

    public string Version => DiagnosisThresholds.Version;

    public Diagnosis? Evaluate(DiagnosisInput input)
    {
        NetworkAdapterMetrics? saturated = null;
        double bestRatio = 0;
        for (int i = 0; i < input.System.NetworkAdapters.Count; i++)
        {
            NetworkAdapterMetrics adapter = input.System.NetworkAdapters[i];
            if (!adapter.IsUp || adapter.LinkSpeedBitsPerSecond <= 0 || adapter.IsVirtual)
            {
                continue;
            }

            double bytesPerSecond = adapter.SendBytesPerSecond + adapter.ReceiveBytesPerSecond;
            double capacityBytes = adapter.LinkSpeedBitsPerSecond / 8d;
            if (capacityBytes <= 0)
            {
                continue;
            }

            double ratio = bytesPerSecond / capacityBytes;
            if (ratio >= 0.8 && ratio > bestRatio)
            {
                saturated = adapter;
                bestRatio = ratio;
            }
        }

        if (saturated is null)
        {
            return null;
        }

        ProcessRow? top = DiagnosisEngine.TopBy(input.Processes, static p => p.NetworkMbps);
        var evidence = new List<DiagnosisEvidence>
        {
            new("网络适配器", saturated.Name + " · 链路 " + MetricFormatter.FormatBytesPerSecond(saturated.LinkSpeedBitsPerSecond / 8d), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Network),
            new("当前吞吐", MetricFormatter.FormatNetworkRate((saturated.SendBytesPerSecond + saturated.ReceiveBytesPerSecond) * 8d / 1_000_000d), DiagnosisEvidenceKind.Metric, Metric: HistoryMetricKind.Network),
        };
        var actions = new List<SuggestedAction>
        {
            new SuggestedAction("查看性能页", DiagnosisActionKind.OpenPerformance, RequiresConfirmation: false),
        };
        string explanation;
        if (top is not null && top.NetworkMbps.HasValue && top.NetworkMbps.Value > 0)
        {
            evidence.Add(new DiagnosisEvidence("Top 网络进程", top.Name + " · " + MetricFormatter.FormatNetworkRate(top.NetworkMbps.Value), DiagnosisEvidenceKind.Process, top.Key, top.Name));
            actions.Add(new SuggestedAction("查看 " + top.Name, DiagnosisActionKind.OpenProcess, top.Key, RequiresConfirmation: false));
            explanation = "逐进程网络来自 ETW 按 PID 归属；无法归属的流量不计入具体进程。";
        }
        else
        {
            explanation = "逐进程网络无法归属时显示 —，此诊断仅反映适配器吞吐接近链路速率。";
        }

        return new Diagnosis(Id, Version, "网络带宽接近上限", string.Create(CultureInfo.InvariantCulture, $"适配器 {saturated.Name} 吞吐约为链路速率的 {bestRatio * 100:0}%。"), DiagnosisSeverity.Warning, 0.7, DiagnosisStatus.Available, evidence, actions, explanation);
    }
}
