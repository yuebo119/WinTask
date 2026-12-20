using Xunit;

namespace WinTask.Domain.Tests;

public sealed class DomainTests
{
    [Fact]
    public void ProcessKey_equality_uses_pid_and_creation_time()
    {
        var a = new ProcessKey(1234, 9876543210);
        var b = new ProcessKey(1234, 9876543210);
        var reusedPid = new ProcessKey(1234, 9876543211);

        Assert.Equal(a, b);
        Assert.NotEqual(a, reusedPid);
        Assert.Equal("1234@9876543210", a.ToString());
        Assert.False(a.IsEmpty);
        Assert.True(default(ProcessKey).IsEmpty);
    }

    [Fact]
    public void MetricValue_keeps_missing_and_estimated_semantics()
    {
        MetricValue<double> unavailable = MetricValue<double>.Unavailable();
        MetricValue<double> estimated = MetricValue<double>.Estimated(12.5);
        MetricValue<double> available = MetricValue<double>.Available(42.0);

        Assert.False(unavailable.HasValue);
        Assert.Equal(MetricStatus.Unavailable, unavailable.Status);
        Assert.True(estimated.HasValue);
        Assert.Equal(MetricStatus.Estimated, estimated.Status);
        Assert.Equal(12.5, estimated.Value);
        Assert.Equal(MetricStatus.Available, available.Status);
    }

    [Fact]
    public void Result_distinguishes_success_and_failure()
    {
        Result<int> ok = Result<int>.Success(7);
        Result<int> fail = Result<int>.Failure("E_TEST", "failed", "phase0");

        Assert.True(ok.IsSuccess);
        Assert.Equal(7, ok.Value);
        Assert.False(fail.IsSuccess);
        Assert.Equal("E_TEST", fail.Error?.Code);
        Assert.Throws<System.InvalidOperationException>(() => _ = fail.Value);
    }

    [Fact]
    public void Default_columns_cover_the_eight_contract_columns()
    {
        Assert.Equal(8, ProcessRow.DefaultColumns.Count);
        Assert.Equal(ProcessColumnKey.Name, ProcessRow.DefaultColumns[0]);
        Assert.Equal(ProcessColumnKey.Power, ProcessRow.DefaultColumns[^1]);
    }
}
