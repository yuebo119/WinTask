using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class DiagnosisTests
{
    private static ProcessKey Key(uint pid) => new(pid, 1000 + pid);

    private static ProcessRow Row(uint pid, string name, double? cpu = null, double? mem = null, double? disk = null, double? net = null, double? gpu = null, bool suspended = false) =>
        new(Key(pid), name, suspended ? "已挂起" : "正在运行", cpu, mem, disk, net, gpu, ProcessPowerLevel.Medium, IsSuspended: suspended, HasVisibleWindow: true);

    private static SystemMetrics MakeSystem(
        double? cpu = 10,
        IReadOnlyList<CpuCoreSample>? cores = null,
        double? memUsed = 40,
        long? memAvail = 8_000,
        long? memTotal = 16_000,
        IReadOnlyList<DiskDeviceMetrics>? disks = null,
        IReadOnlyList<GpuAdapterMetrics>? gpus = null,
        IReadOnlyList<NetworkAdapterMetrics>? networks = null,
        NpuMetrics? npu = null) =>
        new()
        {
            Cpu = new CpuSystemMetrics
            {
                TotalPercent = cpu.HasValue ? MetricValue<double>.Valid(cpu.Value) : MetricValue<double>.Unavailable(),
                LogicalProcessorCount = 8,
                Cores = cores ?? Array.Empty<CpuCoreSample>(),
            },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = memTotal.HasValue ? MetricValue<long>.Valid(memTotal.Value) : MetricValue<long>.Unavailable(),
                AvailableBytes = memAvail.HasValue ? MetricValue<long>.Valid(memAvail.Value) : MetricValue<long>.Unavailable(),
                UsedBytes = memUsed.HasValue && memTotal.HasValue && memAvail.HasValue
                    ? MetricValue<long>.Valid(memTotal.Value - memAvail.Value)
                    : MetricValue<long>.Unavailable(),
            },
            Disks = disks ?? Array.Empty<DiskDeviceMetrics>(),
            Gpus = gpus ?? Array.Empty<GpuAdapterMetrics>(),
            NetworkAdapters = networks ?? Array.Empty<NetworkAdapterMetrics>(),
            Npu = npu ?? NpuMetrics.Unavailable,
        };

    private static DiagnosisInput Input(
        SystemMetrics system,
        IReadOnlyList<ProcessRow>? processes = null,
        IReadOnlyList<HistoryFramePoint>? frames = null,
        IReadOnlyList<HistoryProcessAggregate>? historyProcesses = null,
        IReadOnlyDictionary<ProcessKey, WaitChainResult>? waitChains = null,
        IReadOnlyList<LeakHint>? leaks = null,
        bool historyAvailable = false,
        long ts = 1_800_000_000_000) =>
        new(ts, system, processes ?? [], frames ?? [], historyProcesses ?? [], waitChains, leaks, historyAvailable);

    private static readonly DiagnosisEngine Engine = new();

    [Test]
    public async Task Cpu_saturation_rule_reports_dominant_process_and_sustained_history()
    {
        var frames = new List<HistoryFramePoint>
        {
            new(1_800_000_000_000, 88, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            new(1_800_000_001_000, 92, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
            new(1_800_000_002_000, 96, 40, 8000, 16000, 0, 0, 0, 0, 0, 0, 100),
        };
        var processes = new List<ProcessRow>
        {
            Row(1, "compiler", cpu: 75),
            Row(2, "bg", cpu: 10),
        };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(cpu: 96, cores: [new CpuCoreSample(0, 99)]), processes, frames, historyAvailable: true));
        Diagnosis? cpu = report.Diagnoses.FirstOrDefault(d => d.RuleId == "cpu.saturation");
        await Assert.That(cpu).IsNotNull();
        await Assert.That(cpu!.Severity).IsEqualTo(DiagnosisSeverity.Critical);
        await Assert.That(cpu.Summary).Contains("持续");
        await Assert.That(cpu.Confidence).IsGreaterThan(0.85);
        await Assert.That(cpu.Evidence!.Any(e => e.Kind == DiagnosisEvidenceKind.Process && e.ProcessKey == Key(1))).IsTrue();
        await Assert.That(cpu.Actions!.Any(a => a.Kind == DiagnosisActionKind.OpenProcess)).IsTrue();
        await Assert.That(report.ElapsedMs).IsLessThanOrEqualTo(DiagnosisThresholds.RuleTimeoutMs + 5).Because("single analysis stays within budget");
    }

    [Test]
    public async Task Gpu_vram_only_rule_keeps_utilization_na_and_does_not_show_fake_zero()
    {
        var gpus = new List<GpuAdapterMetrics>
        {
            new()
            {
                Index = 0,
                Name = "GPU 0",
                UtilizationPercent = MetricValue<double>.Unavailable(MetricSource.Pdh),
                DedicatedMemoryBytes = 1000,
                DedicatedMemoryUsedBytes = MetricValue<double>.Valid(960, MetricSource.Pdh),
            },
        };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(gpus: gpus), [Row(1, "app", gpu: null)]));
        Diagnosis? gpu = report.Diagnoses.FirstOrDefault(d => d.RuleId == "gpu.bottleneck");
        await Assert.That(gpu).IsNotNull();
        DiagnosisEvidence utilization = gpu!.Evidence!.Single(e => e.Label == "GPU 利用率 / 最忙引擎");
        await Assert.That(utilization.Value).Contains("N/A");
        await Assert.That(utilization.Value).DoesNotContain("0.0%");
        await Assert.That(gpu.Summary).DoesNotContain("0.0%");
        await Assert.That(gpu.Severity).IsEqualTo(DiagnosisSeverity.Warning);
    }

    [Test]
    public async Task Cpu_short_burst_is_distinguished_from_sustained_load()
    {
        var processes = new List<ProcessRow> { Row(1, "scanner", cpu: 60), Row(2, "other", cpu: 30) };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(cpu: 90), processes));
        Diagnosis? cpu = report.Diagnoses.FirstOrDefault(d => d.RuleId == "cpu.saturation");
        await Assert.That(cpu).IsNotNull();
        await Assert.That(cpu!.Summary).Contains("短时");
        await Assert.That(cpu.Confidence).IsLessThan(0.7);
    }

    [Test]
    public async Task Memory_pressure_rule_uses_available_and_commit_without_cache_shortcut()
    {
        var processes = new List<ProcessRow> { Row(1, "browser", mem: 4_000), Row(2, "editor", mem: 500) };
        var system = new SystemMetrics
        {
            Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(10), LogicalProcessorCount = 8 },
            Memory = new MemorySystemMetrics
            {
                TotalBytes = MetricValue<long>.Valid(16_000),
                AvailableBytes = MetricValue<long>.Valid(500),
                UsedBytes = MetricValue<long>.Valid(15_500),
                CachedBytes = MetricValue<long>.Valid(6_000),
                CommitTotalBytes = MetricValue<long>.Valid(15_000),
                CommitLimitBytes = MetricValue<long>.Valid(16_000),
            },
        };
        DiagnosisReport report = Engine.Analyze(Input(system, processes));
        Diagnosis? memory = report.Diagnoses.FirstOrDefault(d => d.RuleId == "memory.pressure");
        await Assert.That(memory).IsNotNull();
        await Assert.That(memory!.Summary).Contains("内存压力");
        await Assert.That(memory.Evidence!.Any(e => e.Label == "Top 私有工作集进程" && e.ProcessKey == Key(1))).IsTrue();
        await Assert.That(memory.Explanation!).Contains("不把缓存当作已用");

        // Low used percent with plenty of available memory produces no diagnosis even with cached bytes.
        DiagnosisReport healthy = Engine.Analyze(Input(MakeSystem(memUsed: 40), processes));
        await Assert.That(healthy.Diagnoses.Any(d => d.RuleId == "memory.pressure")).IsFalse();
    }

    [Test]
    public async Task Disk_slow_rule_uses_latency_and_queue_and_does_not_equate_busy_with_full_speed()
    {
        var disks = new List<DiskDeviceMetrics>
        {
            new()
            {
                Name = "Disk 0 (C:)",
                ActivityPercent = MetricValue<double>.Valid(100),
                AverageResponseMs = MetricValue<double>.Valid(35),
                QueueLength = MetricValue<double>.Valid(3),
                ReadBytesPerSecond = MetricValue<double>.Valid(100_000),
                WriteBytesPerSecond = MetricValue<double>.Valid(50_000),
            },
        };
        var processes = new List<ProcessRow> { Row(1, "System", disk: 2_000_000), Row(2, "app", disk: 10_000) };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(disks: disks), processes));
        Diagnosis? disk = report.Diagnoses.FirstOrDefault(d => d.RuleId == "disk.slow");
        await Assert.That(disk).IsNotNull();
        await Assert.That(disk!.Summary).Contains("活动时间高不等于");
        await Assert.That(disk.Explanation!).Contains("System");
        await Assert.That(disk.Explanation!).Contains("元数据");

        // 100% activity with low latency and no queue is not a slow disk.
        var fastBusy = new List<DiskDeviceMetrics>
        {
            new() { Name = "Disk 0", ActivityPercent = MetricValue<double>.Valid(100), AverageResponseMs = MetricValue<double>.Valid(4), QueueLength = MetricValue<double>.Valid(0.5) },
        };
        DiagnosisReport healthy = Engine.Analyze(Input(MakeSystem(disks: fastBusy), processes));
        await Assert.That(healthy.Diagnoses.Any(d => d.RuleId == "disk.slow")).IsFalse();
    }

    [Test]
    public async Task Gpu_rule_reports_busiest_engine_and_ignores_software_adapter()
    {
        var gpus = new List<GpuAdapterMetrics>
        {
            new() { Index = 0, Name = "WARP", IsSoftware = true, UtilizationPercent = MetricValue<double>.Valid(99) },
            new()
            {
                Index = 1,
                Name = "RTX 5060",
                UtilizationPercent = MetricValue<double>.Valid(92),
                BusiestEngine = "3D",
                DedicatedMemoryBytes = 8L * 1024 * 1024 * 1024,
                DedicatedMemoryUsedBytes = MetricValue<double>.Valid(2L * 1024 * 1024 * 1024),
            },
        };
        var processes = new List<ProcessRow> { Row(1, "game", gpu: 80), Row(2, "idle", gpu: 0) };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(gpus: gpus, npu: NpuMetrics.Unavailable), processes));
        Diagnosis? gpu = report.Diagnoses.FirstOrDefault(d => d.RuleId == "gpu.bottleneck");
        await Assert.That(gpu).IsNotNull();
        await Assert.That(gpu!.Summary).Contains("3D");
        await Assert.That(gpu.Evidence!.Any(e => e.Value.Contains("RTX 5060"))).IsTrue();
        await Assert.That(gpu.Explanation!).Contains("NPU");

        // Software-only adapters and unavailable NPU do not fabricate a GPU diagnosis.
        DiagnosisReport software = Engine.Analyze(Input(MakeSystem(gpus: [gpus[0]], npu: NpuMetrics.Unavailable), processes));
        await Assert.That(software.Diagnoses.Any(d => d.RuleId == "gpu.bottleneck")).IsFalse();
    }

    [Test]
    public async Task App_hang_rule_reports_wait_chain_cycle()
    {
        var chain = new WaitChainResult(
            Key(42),
            100,
            [
                new WaitChainNode(0, WaitChainNodeKind.Thread, 42, 100, "app.exe", nullptr()),
                new WaitChainNode(1, WaitChainNodeKind.Mutex, 0, 0, "Mutex", "\\BaseNamedObjects\\demo", IsDeadlock: true),
                new WaitChainNode(2, WaitChainNodeKind.Thread, 99, 200, "helper.exe"),
            ],
            IsComplete: true,
            TimedOut: false);
        var waitChains = new Dictionary<ProcessKey, WaitChainResult> { [Key(42)] = chain };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(), [Row(42, "app.exe")], waitChains: waitChains));
        Diagnosis? hang = report.Diagnoses.FirstOrDefault(d => d.RuleId == "app.hang");
        await Assert.That(hang).IsNotNull();
        await Assert.That(hang!.Severity).IsEqualTo(DiagnosisSeverity.Critical);
        await Assert.That(hang.Explanation!).Contains("等待链");
        await Assert.That(hang.Evidence!.Count(e => e.Kind == DiagnosisEvidenceKind.WaitChain)).IsEqualTo(3);
    }

    [Test]
    public async Task Leak_rule_and_network_rule_do_not_fabricate_attribution()
    {
        var leaks = new List<LeakHint>
        {
            new(Key(9), "chat.exe", LeakKind.Handles, 900, 500, "句柄数增长 900", 1_800_000_000_000),
        };
        var networks = new List<NetworkAdapterMetrics>
        {
            new()
            {
                Name = "Ethernet",
                IsUp = true,
                LinkSpeedBitsPerSecond = 1_000_000_000,
                SendBytesPerSecond = 90_000_000,
                ReceiveBytesPerSecond = 20_000_000,
            },
        };
        DiagnosisReport report = Engine.Analyze(Input(MakeSystem(networks: networks), [Row(9, "chat.exe", net: 50)], leaks: leaks));
        Diagnosis? leak = report.Diagnoses.FirstOrDefault(d => d.RuleId == "leak.detector");
        await Assert.That(leak).IsNotNull();
        await Assert.That(leak!.Title).Contains("句柄");
        Diagnosis? network = report.Diagnoses.FirstOrDefault(d => d.RuleId == "network.bandwidth");
        await Assert.That(network).IsNotNull();
        await Assert.That(network!.Evidence!.Any(e => e.Kind == DiagnosisEvidenceKind.Process)).IsTrue();

        DiagnosisReport noAttribution = Engine.Analyze(Input(MakeSystem(networks: networks), []));
        Diagnosis? network2 = noAttribution.Diagnoses.FirstOrDefault(d => d.RuleId == "network.bandwidth");
        await Assert.That(network2).IsNotNull();
        await Assert.That(network2!.Explanation!).Contains("—");
    }

    [Test]
    public async Task Diagnosis_is_deterministic_and_bounded_by_rule_budget()
    {
        var processes = new List<ProcessRow> { Row(1, "a", cpu: 90) };
        var input = Input(MakeSystem(cpu: 90), processes);
        DiagnosisReport first = Engine.Analyze(input);
        DiagnosisReport second = Engine.Analyze(input);
        await Assert.That(first.Diagnoses.Count).IsEqualTo(second.Diagnoses.Count);
        await Assert.That(first.Diagnoses[0].RuleId).IsEqualTo(second.Diagnoses[0].RuleId);

        var slowRule = new SlowRule();
        var engine = new DiagnosisEngine([slowRule, new FastRule()]);
        DiagnosisReport partial = engine.Analyze(input, budgetMs: 1);
        await Assert.That(partial.IsPartial).IsTrue();
        await Assert.That(partial.SkippedRules).IsNotNull();
        await Assert.That(partial.SkippedRules!.Count).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task Leak_detector_flags_sustained_growth_but_not_short_peak()
    {
        using var detector = new SnapshotProbe();
        // Simulate 14 samples: steady handles first, then growth. A single spike must not trigger.
        for (int i = 0; i < 14; i++)
        {
            int handles = i == 6 ? 2000 : 100;
            detector.SetProcess("grow.exe", handles, 10_000_000);
            await detector.SampleAsync();
            if (i == 6)
            {
                IReadOnlyList<LeakHint> spikeHints = detector.CurrentHints();
                await Assert.That(spikeHints.Count).IsEqualTo(0).Because("single normal peak is not a leak");
            }
        }

        await Assert.That(detector.CurrentHints().Count).IsEqualTo(0);

        for (int i = 0; i < 20; i++)
        {
            detector.SetProcess("grow.exe", 100 + (i * 60), 10_000_000);
            await detector.SampleAsync();
        }

        IReadOnlyList<LeakHint> hints = detector.CurrentHints();
        await Assert.That(hints.Any(h => h.Kind == LeakKind.Handles && h.Name == "grow.exe")).IsTrue();
        await Assert.That(detector.IgnoredHintCount(Key(77).ToString())).IsEqualTo(0);
        IReadOnlyList<LeakHint> ignored = detector.CurrentHints(ignore: Key(77).ToString());
        await Assert.That(ignored.Count).IsEqualTo(0);
    }

    private sealed class SlowRule : IDiagnosisRule
    {
        public string Id => "test.slow";

        public string Version => "1.0";

        public Diagnosis? Evaluate(DiagnosisInput input)
        {
            System.Threading.Thread.Sleep(3);
            return null;
        }
    }

    private sealed class FastRule : IDiagnosisRule
    {
        public string Id => "test.fast";

        public string Version => "1.0";

        public Diagnosis? Evaluate(DiagnosisInput input) => null;
    }

    private static string? nullptr() => null;

    private sealed class SnapshotProbe : IDisposable
    {
        private readonly ManualTimeProvider _time = new();
        private readonly FakeProcessSource _source = new();
        private readonly SamplingCoordinator _sampler;
        private readonly SnapshotStore _store = new();
        private readonly LeakDetector _detector = new(windowSamples: 20);

        public SnapshotProbe()
        {
            _source.Cpu = new CpuSystemMetrics { TotalPercent = MetricValue<double>.Valid(10), LogicalProcessorCount = 4 };
            _sampler = new SamplingCoordinator(new SamplingSources(_source), _store, _time);
        }

        public void SetProcess(string name, int handles, long memoryBytes)
        {
            _source.Processes.Clear();
            _source.Processes.Add(new RawProcessSample(
                Key(77), 4, name, @"C:\grow.exe", 1000, 3, handles, 8, 1, memoryBytes, memoryBytes, 0, 0, 0, 0, 0, 0, 0, false, false, false, false, false, null, null));
        }

        public async Task SampleAsync()
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await _sampler.SampleOnceAsync();
            using SnapshotLease? lease = _store.AcquireLatest();
            if (lease is not null)
            {
                _detector.Observe(lease.Snapshot, _time.GetUtcNow().ToUnixTimeMilliseconds());
            }
        }

        public IReadOnlyList<LeakHint> CurrentHints(string? ignore = null)
        {
            if (ignore is null)
            {
                return _detector.LatestHints;
            }

            using SnapshotLease? lease = _store.AcquireLatest();
            if (lease is null)
            {
                return [];
            }

            return _detector.Observe(lease.Snapshot, _time.GetUtcNow().ToUnixTimeMilliseconds(), [ignore]);
        }

        public int IgnoredHintCount(string name) => CurrentHints(name).Count;

        public void Dispose() => _sampler.Dispose();
    }
}
