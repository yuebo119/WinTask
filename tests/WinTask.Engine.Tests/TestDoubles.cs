using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
    private long _timestamp = 1_000_000;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long GetTimestamp() => _timestamp;

    public void Advance(TimeSpan delta)
    {
        _now += delta;
        _timestamp += delta.Ticks;
    }

    /// <summary>Simulates a wall-clock adjustment (e.g. NTP rollback) without moving the monotonic clock.</summary>
    public void ShiftWallClockOnly(TimeSpan delta) => _now += delta;
}

internal sealed class FakeProcessSource : IProcessSnapshotSource
{
    public List<RawProcessSample> Processes { get; } = [];

    public CpuSystemMetrics Cpu { get; set; } = CpuSystemMetrics.Unavailable;

    public MemorySystemMetrics Memory { get; set; } = MemorySystemMetrics.Unavailable;

    public string? Error { get; set; }

    public Exception? ExceptionToThrow { get; set; }

    public TimeSpan Delay { get; set; }

    public int Calls { get; private set; }

    public async ValueTask<Result<RawProcessBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
        }

        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        if (Error is not null)
        {
            return Result<RawProcessBatch>.Failure(WinTaskErrorCodes.SourceFailed, Error, "fake");
        }

        return Result<RawProcessBatch>.Success(new RawProcessBatch(
            [.. Processes],
            Cpu,
            Memory,
            1_700_000_000_000,
            1000));
    }
}

internal sealed class FakeGpuSource : IGpuSource
{
    public GpuBatch Batch { get; set; } = new([], new Dictionary<uint, ProcessGpuSample>(), NpuMetrics.Unavailable);

    public string? Error { get; set; }

    public async ValueTask<Result<GpuBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        return Error is null
            ? Result<GpuBatch>.Success(Batch)
            : Result<GpuBatch>.Failure(WinTaskErrorCodes.SourceFailed, Error, "fake-gpu");
    }
}

internal sealed class FakePerProcessNetworkSource : IPerProcessNetworkSource
{
    public PerProcessNetworkBatch Batch { get; set; } = new(new Dictionary<uint, NetworkRateSample>(), 0, 0);

    public ValueTask<Result<PerProcessNetworkBatch>> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<PerProcessNetworkBatch>.Success(Batch));
}

internal sealed class FakeDiskSource : IDiskSource
{
    public IReadOnlyList<DiskDeviceMetrics> Disks { get; set; } = [];

    public ValueTask<Result<IReadOnlyList<DiskDeviceMetrics>>> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<IReadOnlyList<DiskDeviceMetrics>>.Success(Disks));
}

internal sealed class FakeNetworkSource : INetworkSource
{
    public IReadOnlyList<NetworkAdapterMetrics> Adapters { get; set; } = [];

    public ValueTask<Result<IReadOnlyList<NetworkAdapterMetrics>>> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<IReadOnlyList<NetworkAdapterMetrics>>.Success(Adapters));
}

internal sealed class FakeBatterySource : IBatterySource
{
    public BatteryMetrics Battery { get; set; } = BatteryMetrics.Unavailable;

    public ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<BatteryMetrics>.Success(Battery));
}

internal sealed class FakeHardwareSource : IHardwareInfoSource
{
    public HardwareOverview Overview { get; set; } = HardwareOverview.Empty;

    public HardwareOverview? Detailed { get; set; }

    public string? Error { get; set; }

    public int Calls { get; private set; }

    public int OverviewCalls { get; private set; }

    public async ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        Calls++;
        await Task.Yield();
        return Error is null
            ? Result<HardwareOverview>.Success(Detailed ?? Overview)
            : Result<HardwareOverview>.Failure(WinTaskErrorCodes.SourceFailed, Error, "hardware");
    }

    public async ValueTask<Result<HardwareOverview>> ReadOverviewAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        OverviewCalls++;
        await Task.Yield();
        return Error is null
            ? Result<HardwareOverview>.Success(Overview)
            : Result<HardwareOverview>.Failure(WinTaskErrorCodes.SourceFailed, Error, "hardware");
    }
}

internal sealed class FakeMetadataResolver : IProcessMetadataResolver
{
    public Func<ProcessKey, ProcessMetadata> Resolve { get; set; } = key => new ProcessMetadata(key);

    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public async ValueTask<Result<ProcessMetadata>> ResolveAsync(ProcessKey key, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        return Result<ProcessMetadata>.Success(Resolve(key));
    }
}

internal sealed class FakeActionService : IProcessActionService
{
    public List<ProcessCommand> Executed { get; } = [];

    public CommandOutcome Outcome { get; set; } = CommandOutcome.Ok();

    public ValueTask<CommandOutcome> ExecuteAsync(ProcessCommand command, CancellationToken cancellationToken = default)
    {
        Executed.Add(command);
        return ValueTask.FromResult(Outcome);
    }
}

internal sealed class FakePrivilegeBroker : IPrivilegeBroker
{
    public bool Elevated { get; set; }

    public List<ElevatedCommandRequest> Requests { get; } = [];

    public CommandOutcome ElevatedOutcome { get; set; } = CommandOutcome.Ok();

    public ValueTask<Result<bool>> IsElevatedAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Result<bool>.Success(Elevated));

    public ValueTask<CommandOutcome> RunElevatedAsync(ElevatedCommandRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return ValueTask.FromResult(ElevatedOutcome);
    }
}

internal sealed class ListAuditLog : ICommandAuditLog
{
    public List<CommandAuditEntry> Entries { get; } = [];

    public void Record(CommandAuditEntry entry) => Entries.Add(entry);
}
