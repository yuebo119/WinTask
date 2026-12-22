using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class DiagnosticsAdapterTests
{
    private static ProcessKey CurrentProcessKey()
    {
        uint pid = (uint)Environment.ProcessId;
        nint handle = NativeMethods.OpenProcess(0x1000, 0, pid);
        if (handle == 0)
        {
            return new ProcessKey(pid, 0);
        }

        try
        {
            return new ProcessKey(pid, NativeMethods.GetProcessTimes(handle, out long creation, out _, out _, out _) != 0 ? creation : 0);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    [Test]
    public async Task Signature_service_hashes_current_process_and_returns_structured_result()
    {
        var service = new WindowsSignatureService();
        Result<SignatureInfo> result = await service.GetAsync(CurrentProcessKey());
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value.Path).IsNotNull();
        await Assert.That(result.Value.HashComputed).IsTrue();
        await Assert.That(result.Value.HashSha256!.Length).IsEqualTo(64);
        if (result.Value.IsSigned == true && result.Value.IsValid)
        {
            // A valid Authenticode signature should expose a signer name; if extraction fails the field stays null.
            await Assert.That(result.Value.Signer).IsNotNull().Because("valid signed executable should expose signer display name");
        }
        else
        {
            await Assert.That(result.Value.Reason is not null || result.Value.IsSigned == false).IsTrue();
        }
    }

    [Test]
    public async Task Wait_chain_probe_returns_nodes_for_current_process_and_structured_errors()
    {
        var probe = new WindowsWaitChainProbe();
        Result<WaitChainResult> self = await probe.QueryAsync(CurrentProcessKey());
        await Assert.That(self.IsSuccess).IsTrue();
        await Assert.That(self.Value.Nodes.Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(self.Value.Nodes[0].Kind).IsEqualTo(WaitChainNodeKind.Thread);

        Result<WaitChainResult> system = await probe.QueryAsync(new ProcessKey(4, 0));
        await Assert.That(system.IsSuccess).IsFalse();
        await Assert.That(system.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        Result<WaitChainResult> missing = await probe.QueryAsync(new ProcessKey(999_999, 0));
        await Assert.That(missing.IsSuccess).IsFalse();
        string? missingCode = missing.Error?.Code;
        await Assert.That(missingCode == WinTaskErrorCodes.ProcessGone || missingCode == WinTaskErrorCodes.WaitChainAccessDenied || missingCode == WinTaskErrorCodes.SourceFailed).IsTrue();

        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        Result<WaitChainResult> cancelled = await probe.QueryAsync(CurrentProcessKey(), cancellationToken: cts.Token);
        await Assert.That(cancelled.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Process_diagnostics_queries_virtualization_and_creates_validated_dump()
    {
        var service = new WindowsProcessDiagnosticsService();
        ProcessKey key = CurrentProcessKey();
        Result<UacVirtualizationInfo> virtualization = await service.QueryVirtualizationAsync(key);
        await Assert.That(virtualization.IsSuccess).IsTrue();
        await Assert.That(virtualization.Value.Key).IsEqualTo(key);
        if (virtualization.Value.Supported)
        {
            await Assert.That(virtualization.Value.Enabled).IsNotNull();
        }

        string directory = Path.Combine(Path.GetTempPath(), "WinTaskDumpTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dumpPath = Path.Combine(directory, "self.dmp");
        try
        {
            Result<ProcessDumpResult> dump = await service.CreateDumpAsync(new ProcessDumpRequest(key, dumpPath));
            await Assert.That(dump.IsSuccess).IsTrue();
            await Assert.That(dump.Value.Success).IsTrue();
            await Assert.That(File.Exists(dumpPath)).IsTrue();
            await Assert.That(new FileInfo(dumpPath).Length).IsGreaterThan(0);

            Result<ProcessDumpResult> duplicate = await service.CreateDumpAsync(new ProcessDumpRequest(key, dumpPath));
            await Assert.That(duplicate.IsSuccess).IsFalse();
            await Assert.That(duplicate.Error!.Code).IsEqualTo(WinTaskErrorCodes.FileExists);

            Result<ProcessDumpResult> missingDir = await service.CreateDumpAsync(new ProcessDumpRequest(key, Path.Combine(directory, "missing", "x.dmp")));
            await Assert.That(missingDir.IsSuccess).IsFalse();

            Result<ProcessDumpResult> system = await service.CreateDumpAsync(new ProcessDumpRequest(new ProcessKey(4, 0), Path.Combine(directory, "system.dmp")));
            await Assert.That(system.IsSuccess).IsFalse();
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Test]
    public async Task Etw_lifecycle_source_reports_availability_without_throwing()
    {
        using var source = new EtwProcessLifecycleSource();
        bool available = source.IsAvailable;
        string? reason = source.UnavailableReason;
        if (!available)
        {
            await Assert.That(reason).IsNotNull();
        }

        IReadOnlyList<ProcessLifecycleEvent>? drained = source.Drain();
        await Assert.That(drained is null || drained.Count >= 0).IsTrue();
    }
}
