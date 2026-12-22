using System.Threading.Tasks;

namespace WinTask.Engine.Tests;

public sealed class TitleBarClickLogicTests
{
    [Test]
    public async Task Drag_start_requires_threshold()
    {
        await Assert.That(TitleBarClickLogic.IsDragStart(2, 2)).IsFalse();
        await Assert.That(TitleBarClickLogic.IsDragStart(4, 0)).IsTrue();
        await Assert.That(TitleBarClickLogic.IsDragStart(0, -5)).IsTrue();
        await Assert.That(TitleBarClickLogic.IsDragStart(10, 0, 12)).IsFalse();
    }

    [Test]
    public async Task Double_click_requires_time_and_distance_window()
    {
        const long now = 10_000;
        await Assert.That(TitleBarClickLogic.IsDoubleClick(now - 300, 100, 20, now, 102, 21, 500, 4)).IsTrue();
        await Assert.That(TitleBarClickLogic.IsDoubleClick(now - 700, 100, 20, now, 100, 20, 500, 4)).IsFalse();
        await Assert.That(TitleBarClickLogic.IsDoubleClick(now - 100, 100, 20, now, 110, 20, 500, 4)).IsFalse();
        await Assert.That(TitleBarClickLogic.IsDoubleClick(0, 100, 20, now, 100, 20, 500, 4)).IsFalse();
        await Assert.That(TitleBarClickLogic.IsDoubleClick(now + 10, 100, 20, now, 100, 20, 500, 4)).IsFalse();
    }
}
