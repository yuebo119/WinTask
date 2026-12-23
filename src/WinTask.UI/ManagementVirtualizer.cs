using System;
using AwAUI.UI;

namespace WinTask.UI;

/// <summary>
/// Fixed-row virtual window for DOM-rendered management tables. Only visible rows plus a small
/// overscan are mounted; spacer Divs preserve the full scroll extent.
/// </summary>
internal sealed class ManagementVirtualizer
{
    public const int RowHeight = 32;
    private const int OverscanRows = 6;
    private const double DefaultViewportHeight = 700d;

    public double OffsetY { get; private set; }

    public void SetOffset(double offsetY) => OffsetY = Math.Max(0d, offsetY);

    public void OnScrolled(ScrollEvent e) => SetOffset(e.Offset.Y);

    public (int First, int Last) Compute(int totalRows, double viewportHeight, int includeIndex = -1)
    {
        if (totalRows <= 0)
        {
            return (0, -1);
        }

        double height = viewportHeight > 0d ? viewportHeight : DefaultViewportHeight;
        int visibleRows = Math.Max(1, (int)Math.Ceiling(height / RowHeight));
        int windowRows = visibleRows + (OverscanRows * 2);
        int first = Math.Max(0, (int)(OffsetY / RowHeight) - OverscanRows);
        if (includeIndex >= 0 && (includeIndex < first || includeIndex >= first + windowRows))
        {
            first = Math.Max(0, includeIndex - OverscanRows);
        }

        if (first + windowRows > totalRows)
        {
            first = Math.Max(0, totalRows - windowRows);
        }

        int last = Math.Min(totalRows - 1, first + windowRows - 1);
        return (first, last);
    }
}
