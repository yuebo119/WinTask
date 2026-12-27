using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class ProcessColumnsTests
{
    [Test]
    public async Task Copy_from_excluding_pid_removes_matching_row_and_keeps_every_column_aligned()
    {
        var source = new ProcessColumns(3)
        {
            Count = 3,
        };
        Fill(source, 0, 1, pid: 10);
        Fill(source, 1, 2, pid: 0);
        Fill(source, 2, 3, pid: 30);

        var middle = new ProcessColumns(1);
        int copied = middle.CopyFromExcludingPid(source, 3, 0);
        await Assert.That(copied).IsEqualTo(2);
        await Assert.That(middle.Count).IsEqualTo(2);
        await Assert.That(middle.Row(0).ToRow()).IsEqualTo(source.Row(0).ToRow());
        await Assert.That(middle.Row(1).ToRow()).IsEqualTo(source.Row(2).ToRow());

        var noMatch = new ProcessColumns(1);
        int kept = noMatch.CopyFromExcludingPid(source, 3, 999);
        await Assert.That(kept).IsEqualTo(3);
        await Assert.That(noMatch.Row(0).ToRow()).IsEqualTo(source.Row(0).ToRow());
        await Assert.That(noMatch.Row(2).ToRow()).IsEqualTo(source.Row(2).ToRow());

        var firstSource = new ProcessColumns(3) { Count = 3 };
        Fill(firstSource, 0, 1, pid: 0);
        Fill(firstSource, 1, 2, pid: 10);
        Fill(firstSource, 2, 3, pid: 20);
        var first = new ProcessColumns(1);
        int firstCopied = first.CopyFromExcludingPid(firstSource, 3, 0);
        await Assert.That(firstCopied).IsEqualTo(2);
        await Assert.That(first.Row(0).ToRow()).IsEqualTo(firstSource.Row(1).ToRow());
        await Assert.That(first.Row(1).ToRow()).IsEqualTo(firstSource.Row(2).ToRow());

        var lastSource = new ProcessColumns(3) { Count = 3 };
        Fill(lastSource, 0, 1, pid: 10);
        Fill(lastSource, 1, 2, pid: 20);
        Fill(lastSource, 2, 3, pid: 0);
        var last = new ProcessColumns(1);
        int lastCopied = last.CopyFromExcludingPid(lastSource, 3, 0);
        await Assert.That(lastCopied).IsEqualTo(2);
        await Assert.That(last.Row(0).ToRow()).IsEqualTo(lastSource.Row(0).ToRow());
        await Assert.That(last.Row(1).ToRow()).IsEqualTo(lastSource.Row(1).ToRow());
    }

    private static void Fill(ProcessColumns columns, int index, int row, uint pid)
    {
        columns.Keys[index] = new ProcessKey(pid, 1000 + row);
        columns.Names[index] = "name-" + row;
        columns.Statuses[index] = "status-" + row;
        columns.Paths[index] = $@"C:\demo\{row}\app.exe";
        columns.GroupNames[index] = "group-" + row;
        columns.GpuEngines[index] = "engine-" + row;
        columns.UserNames[index] = "user-" + row;
        columns.CommandLines[index] = "app.exe --row " + row;
        columns.Publishers[index] = "publisher-" + row;
        columns.Signatures[index] = "signature-" + row;
        columns.UserSids[index] = "S-1-5-21-" + row;
        columns.DisplayNames[index] = "display-" + row;
        columns.ApplicationNames[index] = "application-" + row;
        columns.PackageGroupKeys[index] = "pkg:family-" + row;
        columns.PackageLogoPaths[index] = $@"C:\demo\{row}\logo.png";
        columns.GroupKeys[index] = "key-" + row;
        columns.IdentitySources[index] = (ProcessIdentitySource)(row % 6);
        columns.WorkUnitOwnerPids[index] = pid + 100;
        columns.CpuPercents[index] = row + 0.5;
        columns.MemoryBytes[index] = row * 1024d;
        columns.DiskBytesPerSecond[index] = row * 2048d;
        columns.NetworkMbps[index] = row * 0.25;
        columns.GpuPercents[index] = row + 0.75;
        columns.CpuUtilityPercents[index] = row + 0.125;
        columns.Powers[index] = (ProcessPowerLevel)(row % 5);
        columns.ParentPids[index] = pid + 1;
        columns.ThreadCounts[index] = row + 2;
        columns.HandleCounts[index] = row + 3;
        columns.SessionIds[index] = row;
        columns.WorkingSetBytes[index] = row * 4096L;
        columns.CommitBytes[index] = row * 8192L;
        columns.ReadBytesPerSecond[index] = row * 100L;
        columns.WriteBytesPerSecond[index] = row * 200L;
        columns.OtherBytesPerSecond[index] = row * 300L;
        columns.ReadOperationsPerSecond[index] = row + 1.5;
        columns.WriteOperationsPerSecond[index] = row + 2.5;
        columns.OtherOperationsPerSecond[index] = row + 3.5;
        columns.NetworkSendBytesPerSecond[index] = row * 10L;
        columns.NetworkReceiveBytesPerSecond[index] = row * 20L;
        columns.GpuDedicatedMemoryBytes[index] = row * 30L;
        columns.PriorityClasses[index] = row + 7;
        columns.Flags[index] = row switch
        {
            1 => ProcessFlags.HasVisibleWindow,
            2 => ProcessFlags.Suspended | ProcessFlags.EfficiencyMode,
            _ => ProcessFlags.Protected | ProcessFlags.Is32Bit,
        };
    }
}
