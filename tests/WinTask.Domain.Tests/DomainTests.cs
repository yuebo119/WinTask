using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class DomainTests
{
    [Test]
    public async Task ProcessKey_equality_uses_pid_and_creation_time()
    {
        var a = new ProcessKey(1234, 9876543210);
        var b = new ProcessKey(1234, 9876543210);
        var reusedPid = new ProcessKey(1234, 9876543211);

        await Assert.That(a).IsEqualTo(b);
        await Assert.That(a).IsNotEqualTo(reusedPid);
        await Assert.That(a.ToString()).IsEqualTo("1234@9876543210");
        await Assert.That(a.IsEmpty).IsFalse();
        await Assert.That(default(ProcessKey).IsEmpty).IsTrue();
    }

    [Test]
    public async Task MetricValue_keeps_missing_and_estimated_semantics()
    {
        MetricValue<double> unavailable = MetricValue<double>.Unavailable();
        MetricValue<double> estimated = MetricValue<double>.Estimated(12.5);
        MetricValue<double> available = MetricValue<double>.Valid(42.0, MetricSource.NtSnapshot, 1234);

        await Assert.That(unavailable.HasValue).IsFalse();
        await Assert.That(unavailable.Status).IsEqualTo(MetricStatus.Unavailable);
        await Assert.That(estimated.HasValue).IsTrue();
        await Assert.That(estimated.Status).IsEqualTo(MetricStatus.Estimated);
        await Assert.That(estimated.Value).IsEqualTo(12.5);
        await Assert.That(available.Status).IsEqualTo(MetricStatus.Valid);
        await Assert.That(available.Source).IsEqualTo(MetricSource.NtSnapshot);
        await Assert.That(available.TimestampUnixMs).IsEqualTo(1234);
        await Assert.That(MetricValue<double>.Partial(1).Status).IsEqualTo(MetricStatus.Partial);
        await Assert.That(available.AsStale().Status).IsEqualTo(MetricStatus.Stale);
        await Assert.That(unavailable.AsStale().Status).IsEqualTo(MetricStatus.Unavailable);
    }

    [Test]
    public async Task Result_distinguishes_success_and_failure()
    {
        Result<int> ok = Result<int>.Success(7);
        Result<int> fail = Result<int>.Failure("E_TEST", "failed", "phase0");

        await Assert.That(ok.IsSuccess).IsTrue();
        await Assert.That(ok.Value).IsEqualTo(7);
        await Assert.That(fail.IsSuccess).IsFalse();
        await Assert.That(fail.Error?.Code).IsEqualTo("E_TEST");
        await Assert.That(() => fail.Value).Throws<System.InvalidOperationException>();
    }

    [Test]
    public async Task Default_columns_cover_the_eight_contract_columns()
    {
        await Assert.That(ProcessRow.DefaultColumns.Count).IsEqualTo(8);
        await Assert.That(ProcessRow.DefaultColumns[0]).IsEqualTo(ProcessColumnKey.Name);
        await Assert.That(ProcessRow.DefaultColumns[^1]).IsEqualTo(ProcessColumnKey.Power);
    }
}
