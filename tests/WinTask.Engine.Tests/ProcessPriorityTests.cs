using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ProcessPriorityTests
{
    [Test]
    public async Task Native_priority_classes_map_to_expected_levels()
    {
        await Assert.That(ProcessPriority.FromNativeClass(0x40)).IsEqualTo(ProcessPriorityLevel.Idle);
        await Assert.That(ProcessPriority.FromNativeClass(0x20)).IsEqualTo(ProcessPriorityLevel.Normal);
        await Assert.That(ProcessPriority.FromNativeClass(0x4000)).IsEqualTo(ProcessPriorityLevel.BelowNormal);
        await Assert.That(ProcessPriority.FromNativeClass(0x8000)).IsEqualTo(ProcessPriorityLevel.AboveNormal);
        await Assert.That(ProcessPriority.FromNativeClass(0x80)).IsEqualTo(ProcessPriorityLevel.High);
        await Assert.That(ProcessPriority.FromNativeClass(0x100)).IsEqualTo(ProcessPriorityLevel.Realtime);
    }

    [Test]
    public async Task Raw_nt_base_priorities_and_missing_values_are_unknown_not_normal_or_high()
    {
        // NT BasePriority values (idle 0, normal 8, above-normal 10) must never be interpreted as
        // Win32 priority classes: previously 4 (Idle base) mapped to High and 10 mapped to Normal.
        await Assert.That(ProcessPriority.FromNativeClass(null)).IsEqualTo(ProcessPriorityLevel.Unknown);
        await Assert.That(ProcessPriority.FromNativeClass(0)).IsEqualTo(ProcessPriorityLevel.Unknown);
        await Assert.That(ProcessPriority.FromNativeClass(4)).IsEqualTo(ProcessPriorityLevel.Unknown);
        await Assert.That(ProcessPriority.FromNativeClass(8)).IsEqualTo(ProcessPriorityLevel.Unknown);
        await Assert.That(ProcessPriority.FromNativeClass(10)).IsEqualTo(ProcessPriorityLevel.Unknown);
        await Assert.That(ProcessPriority.FromNativeClass(0x7FFFFFFF)).IsEqualTo(ProcessPriorityLevel.Unknown);
    }

    [Test]
    public async Task Unknown_and_out_of_range_levels_do_not_round_trip_to_a_native_class()
    {
        await Assert.That(ProcessPriority.TryToNativeClass(ProcessPriorityLevel.Unknown, out int unknownClass)).IsFalse();
        await Assert.That(unknownClass).IsEqualTo(0);
        await Assert.That(ProcessPriority.TryToNativeClass((ProcessPriorityLevel)99, out int outOfRange)).IsFalse();
        await Assert.That(outOfRange).IsEqualTo(0);
        await Assert.That(ProcessPriority.TryToNativeClass(ProcessPriorityLevel.High, out int high)).IsTrue();
        await Assert.That(high).IsEqualTo(0x80);
    }
}
