using System;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class ProcessIdentityTests
{
    private static ProcessKey CurrentProcessKey(long creation)
    {
        return new ProcessKey((uint)Environment.ProcessId, creation);
    }

    [Test]
    public async Task Advanced_operations_reject_invalid_identity_self_and_out_of_range_io_priority()
    {
        var advanced = new WindowsProcessAdvancedService();
        CommandOutcome invalid = await advanced.SetIoPriorityAsync(CurrentProcessKey(1), (IoPriorityLevel)99);
        await Assert.That(invalid.Success).IsFalse();
        await Assert.That(invalid.ErrorCode).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        CommandOutcome zeroCreation = await advanced.SetAffinityAsync(CurrentProcessKey(0), 1);
        await Assert.That(zeroCreation.Success).IsFalse();
        await Assert.That(zeroCreation.ErrorCode).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        CommandOutcome self = await advanced.SetMemoryPriorityAsync(CurrentProcessKey(1), 3);
        await Assert.That(self.Success).IsFalse();
        await Assert.That(self.ErrorCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);
    }

    [Test]
    public async Task Metadata_signature_and_diagnostics_fail_closed_when_creation_time_is_missing_or_wrong()
    {
        var resolver = new WindowsProcessMetadataResolver();
        Result<ProcessMetadata> wrongCreation = await resolver.ResolveAsync(CurrentProcessKey(1));
        await Assert.That(wrongCreation.IsSuccess).IsFalse();
        await Assert.That(wrongCreation.Error!.Code).IsEqualTo(WinTaskErrorCodes.IdentityMismatch);

        Result<ProcessMetadata> missingCreation = await resolver.ResolveAsync(CurrentProcessKey(0));
        await Assert.That(missingCreation.IsSuccess).IsFalse();
        await Assert.That(missingCreation.Error!.Code).IsEqualTo(WinTaskErrorCodes.IdentityMismatch);

        var signatures = new WindowsSignatureService();
        Result<SignatureInfo> wrongSignature = await signatures.GetAsync(CurrentProcessKey(1));
        await Assert.That(wrongSignature.IsSuccess).IsFalse();
        await Assert.That(wrongSignature.Error!.Code).IsEqualTo(WinTaskErrorCodes.IdentityMismatch);

        var diagnostics = new WindowsProcessDiagnosticsService();
        string dumpPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wintask-self-dump-" + Guid.NewGuid().ToString("N") + ".dmp");
        Result<ProcessDumpResult> selfDump = await diagnostics.CreateDumpAsync(new ProcessDumpRequest(CurrentProcessKey(1), dumpPath, FullMemory: false));
        await Assert.That(selfDump.IsSuccess).IsFalse();
        await Assert.That(selfDump.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);
        await Assert.That(System.IO.File.Exists(dumpPath)).IsFalse();

        Result<UacVirtualizationInfo> wrongVirtualization = await diagnostics.QueryVirtualizationAsync(CurrentProcessKey(1));
        await Assert.That(wrongVirtualization.IsSuccess).IsFalse();
        await Assert.That(wrongVirtualization.Error!.Code).IsEqualTo(WinTaskErrorCodes.IdentityMismatch);
    }

    [Test]
    public async Task Ifeo_ownership_requires_exact_normalized_command_for_the_current_executable()
    {
        const string Exe = @"C:\Program Files\WinTask\WinTask.exe";
        string exact = TaskManagerReplacement.BuildDebuggerCommand(Exe);
        await Assert.That(TaskManagerReplacement.IsOurCommand(exact, Exe)).IsTrue();
        await Assert.That(TaskManagerReplacement.IsOurCommand("\"C:\\Other\\WinTask.exe\" --launcher --task-manager", Exe)).IsFalse();
        await Assert.That(TaskManagerReplacement.IsOurCommand(exact + " --extra", Exe)).IsFalse();
        await Assert.That(TaskManagerReplacement.IsOurCommand(exact, @"C:\Temp\WinTask.exe")).IsFalse();
        await Assert.That(TaskManagerReplacement.IsOurCommand("C:\\Program Files\\WinTask\\WinTask.exe --launcher --task-manager", Exe)).IsFalse();
    }

    [Test]
    public async Task Action_service_rejects_self_and_unverified_identity()
    {
        var actions = new WindowsProcessActionService();
        CommandOutcome self = await actions.ExecuteAsync(new ProcessCommand
        {
            Kind = ProcessCommandKind.SetPriority,
            Target = CurrentProcessKey(1),
            Priority = ProcessPriorityLevel.BelowNormal,
        });
        await Assert.That(self.Success).IsFalse();
        await Assert.That(self.ErrorCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        Result<ProcessPriorityLevel> readWrong = await actions.GetPriorityAsync(CurrentProcessKey(1));
        await Assert.That(readWrong.IsSuccess).IsFalse();
        await Assert.That(readWrong.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);
    }
}
