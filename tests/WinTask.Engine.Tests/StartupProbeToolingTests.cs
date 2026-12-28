using System;
using System.Threading.Tasks;
using WinTask.StartupProbe;

namespace WinTask.Engine.Tests;

public sealed class StartupProbeToolingTests
{
    private const string ValidReport =
        "mainToReadyMs=40.00\n"
        + "uiTickP95Ms=0.05\n"
        + "uiTickCount=3\n"
        + "snapshotP95Ms=1.00\n"
        + "workingSetMb=70.0\n"
        + "privateMb=32.0\n"
        + "backend=Software\n"
        + "manifestRetry.evictions=0\n";

    [Test]
    public async Task Probe_report_parser_accepts_complete_output()
    {
        ProbeReportParseResult parsed = ProbeReport.Parse(ValidReport);
        await Assert.That(parsed.Success).IsTrue();
        await Assert.That(parsed.Values).IsNotNull();
        await Assert.That(parsed.Values!.MainToReadyMs).IsEqualTo(40.0);
        await Assert.That(parsed.Values.UiTickCount).IsEqualTo(3.0);
    }

    [Test]
    public async Task Probe_report_parser_reads_enriched_memory_and_thread_fields()
    {
        string enriched = ValidReport
            + "peakWorkingSetMb=120.5\n"
            + "peakPagefileMb=80.2\n"
            + "sharedCommitMb=45.1\n"
            + "probeForcedGc=false\n"
            + "threadGroup.worker=8\n"
            + "threadGroup.source=7\n"
            + "metadataCacheCount=240\n"
            + "iconSourceCount=28\n"
            + "workerDomain.icons.started=1\n"
            + "unknownTextField=not-a-number\n";
        ProbeReportParseResult parsed = ProbeReport.Parse(enriched);
        await Assert.That(parsed.Success).IsTrue();
        await Assert.That(parsed.Values).IsNotNull();
        await Assert.That(parsed.Values!.PeakWorkingSetMb).IsEqualTo(120.5);
        await Assert.That(parsed.Values.PeakPagefileMb).IsEqualTo(80.2);
        await Assert.That(parsed.Values.SharedCommitMb).IsEqualTo(45.1);
        await Assert.That(parsed.Values.ProbeForcedGc).IsFalse();
        await Assert.That(parsed.Values.WorkerThreadGroup).IsEqualTo(8.0);
        await Assert.That(parsed.Values.SourceThreadGroup).IsEqualTo(7.0);
        await Assert.That(parsed.Values.MetadataCacheCount).IsEqualTo(240.0);
        await Assert.That(parsed.Values.IconSourceCount).IsEqualTo(28.0);
    }

    [Test]
    public async Task Probe_report_parser_rejects_missing_required_field()
    {
        string missing = ValidReport.Replace("privateMb=32.0\n", string.Empty, StringComparison.Ordinal);
        ProbeReportParseResult parsed = ProbeReport.Parse(missing);
        await Assert.That(parsed.Success).IsFalse();
        await Assert.That(parsed.Error).Contains("privateMb");
    }

    [Test]
    public async Task Probe_report_parser_rejects_truncated_output()
    {
        string truncated = ValidReport[..^12];
        ProbeReportParseResult parsed = ProbeReport.Parse(truncated);
        await Assert.That(parsed.Success).IsFalse();
        await Assert.That(parsed.Error).Contains("不完整");

        string partialValue = ValidReport.Replace("uiTickCount=3\n", "uiTickCount=\n", StringComparison.Ordinal);
        ProbeReportParseResult partial = ProbeReport.Parse(partialValue);
        await Assert.That(partial.Success).IsFalse();
        await Assert.That(partial.Error).Contains("uiTickCount");
    }

    [Test]
    public async Task Startup_probe_reports_timeout_and_kills_child()
    {
        var fake = new FakeProbeProcess(FakeMode.NeverExit);
        ProbeRunResult result = StartupProbeRunner.RunOnce(
            "fake.exe",
            ["--software"],
            probeSeconds: 1,
            run: 1,
            windowTimeoutMs: 100,
            processFactory: _ => fake);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Error ?? string.Empty).Contains("超时");
        await Assert.That(fake.KillCalled).IsTrue();
        await Assert.That(fake.Disposed).IsTrue();
    }

    [Test]
    public async Task Startup_probe_reports_early_exit()
    {
        var fake = new FakeProbeProcess(FakeMode.ExitImmediately);
        ProbeRunResult result = StartupProbeRunner.RunOnce(
            "fake.exe",
            ["--software"],
            probeSeconds: 1,
            run: 1,
            windowTimeoutMs: 100,
            processFactory: _ => fake);

        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Error ?? string.Empty).Contains("提前退出");
        await Assert.That(fake.Disposed).IsTrue();
    }

    private enum FakeMode
    {
        NeverExit,
        ExitImmediately,
    }

    private sealed class FakeProbeProcess : IProbeProcess
    {
        private readonly FakeMode _mode;

        public FakeProbeProcess(FakeMode mode)
        {
            _mode = mode;
        }

        public bool HasExited => _mode == FakeMode.ExitImmediately && !KillCalled;

        public IntPtr MainWindowHandle => _mode == FakeMode.NeverExit ? new IntPtr(1234) : IntPtr.Zero;

        public string MainWindowTitle => _mode == FakeMode.NeverExit ? "WinTask" : string.Empty;

        public int ExitCode => 0;

        public long WorkingSetBytes => 64L * 1024 * 1024;

        public long PrivateBytes => 32L * 1024 * 1024;

        public bool KillCalled { get; private set; }

        public bool Disposed { get; private set; }

        public void Refresh()
        {
        }

        public bool WaitForInputIdle(int milliseconds) => true;

        public bool WaitForExit(int milliseconds) => false;

        public void Kill(bool entireProcessTree) => KillCalled = true;

        public void Dispose() => Disposed = true;
    }
}
