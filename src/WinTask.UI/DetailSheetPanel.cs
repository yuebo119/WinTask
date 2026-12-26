using System.Globalization;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Non-modal detail sheet with a draggable left edge (320–640 px, main area kept ≥300 px)
/// and bottom-drawer height (30–90%). Constraints come from <see cref="ResizeConstraints"/>.
/// </summary>
public sealed class DetailSheetPanel : Component
{
    private readonly Ref<Element> _panelRef = new();
    private readonly SplitterHandle _widthSplitter;
    private readonly SplitterHandle _heightSplitter;

    public AppModel? Model { get; set; }

    public bool Animated { get; set; }

    public bool Leaving { get; set; }

    public string AriaLabel { get; set; } = "详情";

    public Node? Header { get; set; }

    public Node? Actions { get; set; }

    public Node? Body { get; set; }

    protected override void OnUnmount()
    {
        _widthSplitter.CancelActiveDrag();
        _heightSplitter.CancelActiveDrag();
        base.OnUnmount();
    }

    public DetailSheetPanel()
    {
        _widthSplitter = new SplitterHandle
        {
            Vertical = true,
            ExtraClass = "wt-sheet-resizer-v",
            AriaLabel = static value => string.Create(CultureInfo.InvariantCulture, $"调整详情面板宽度，当前 {value:0} 像素"),
            Tooltip = "拖动调整详情面板宽度 · 双击复位",
            Min = ResizeConstraints.SheetMinWidth,
            Max = ResizeConstraints.SheetMaxWidth,
            Step = ResizeConstraints.SplitterStep,
            LargeStep = ResizeConstraints.SplitterLargeStep,
            Direction = -1,
            GetValue = () => Model?.Ui.Peek().DetailSheetWidth ?? ResizeConstraints.SheetDefaultWidth,
            GetAvailableMax = SheetAvailableMax,
            Preview = PreviewSheetWidth,
            Commit = CommitSheetWidth,
            Cancel = CancelSheetResize,
            Reset = ResetToDefault,
        };
        _heightSplitter = new SplitterHandle
        {
            Vertical = false,
            ExtraClass = "wt-sheet-resizer-h",
            AriaLabel = static value => string.Create(CultureInfo.InvariantCulture, $"调整详情面板高度，当前 {value:0}%"),
            Tooltip = "拖动调整详情面板高度 · 双击复位",
            Min = ResizeConstraints.SheetMinHeightPercent,
            Max = ResizeConstraints.SheetMaxHeightPercent,
            Step = ResizeConstraints.SplitterPercentStep,
            LargeStep = ResizeConstraints.SplitterPercentLargeStep,
            Direction = -1,
            GetValue = () => Model?.Ui.Peek().DetailSheetHeightPercent ?? ResizeConstraints.SheetDefaultHeightPercent,
            GetDragScale = PanelDragScale,
            Preview = PreviewSheetHeight,
            Commit = CommitSheetHeight,
            Cancel = CancelSheetResize,
            Reset = ResetToDefault,
        };
    }

    protected override Node Build()
    {
        AppModel? model = Model;
        UiState ui = model?.Ui.Peek() ?? new UiState();
        double width = _widthSplitter.DraggingValue ?? ui.DetailSheetWidth;
        double heightPercent = _heightSplitter.DraggingValue ?? ui.DetailSheetHeightPercent;
        string style = string.Create(
            CultureInfo.InvariantCulture,
            $"--wt-sheet-w:{width:0.#}px;--wt-sheet-h:{heightPercent:0.#}%;");
        var children = new NodeList();
        if (Header is not null)
        {
            children.Add(Header);
        }

        if (Actions is not null)
        {
            children.Add(Actions);
        }

        if (Body is not null)
        {
            children.Add(Body);
        }

        children.Add(_widthSplitter.Build());
        children.Add(_heightSplitter.Build());

        var panel = new Div
        {
            Class = "wt-sheet-panel" + (Leaving ? " wt-sheet-leave" : Animated ? " wt-sheet-enter" : string.Empty),
            AriaLabel = AriaLabel,
            Ref = _panelRef,
            Style = style,
            Children = children,
        };
        panel.Attributes["role"] = "complementary";
        return Loc.Apply(panel);
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not DetailSheetPanel panel)
        {
            return false;
        }

        return ReferenceEquals(Model, panel.Model)
            && Animated == panel.Animated
            && Leaving == panel.Leaving
            && AriaLabel == panel.AriaLabel
            && ReferenceEquals(Header, panel.Header)
            && ReferenceEquals(Actions, panel.Actions)
            && ReferenceEquals(Body, panel.Body);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not DetailSheetPanel panel)
        {
            return;
        }

        Model = panel.Model;
        Animated = panel.Animated;
        Leaving = panel.Leaving;
        AriaLabel = panel.AriaLabel;
        Header = panel.Header;
        Actions = panel.Actions;
        Body = panel.Body;
    }

    private double PanelDragScale()
    {
        double height = _panelRef.Current?.GetBoundingClientRect().Height ?? 0;
        return double.IsFinite(height) && height > 1 ? 100d / height : 1d;
    }

    /// <summary>Keeps the main area at least 300 px wide while widening the right-side sheet.</summary>
    private double SheetAvailableMax()
    {
        double contentWidth = _panelRef.Current?.Parent?.GetBoundingClientRect().Width ?? 0;
        if (!double.IsFinite(contentWidth) || contentWidth <= 0)
        {
            // During the first Build the panel element is not mounted yet; the shell root spans
            // the same content width that the absolutely positioned sheet overlays.
            contentWidth = Root?.RootElement.GetBoundingClientRect().Width ?? 0;
        }

        return ResizeConstraints.SheetMaxWidthFor(contentWidth);
    }

    private void PreviewSheetWidth(double width) =>
        _panelRef.Current?.SetStyleOverride("--wt-sheet-w", width.ToString("0.#", CultureInfo.InvariantCulture) + "px");

    private void PreviewSheetHeight(double percent) =>
        _panelRef.Current?.SetStyleOverride("--wt-sheet-h", percent.ToString("0.#", CultureInfo.InvariantCulture) + "%");

    private void CommitSheetWidth(double width)
    {
        _panelRef.Current?.SetStyleOverride("--wt-sheet-w", null);
        Model?.SetDetailSheetWidth(width);
    }

    private void CommitSheetHeight(double percent)
    {
        _panelRef.Current?.SetStyleOverride("--wt-sheet-h", null);
        Model?.SetDetailSheetHeightPercent(percent);
    }

    private void CancelSheetResize()
    {
        _panelRef.Current?.SetStyleOverride("--wt-sheet-w", null);
        _panelRef.Current?.SetStyleOverride("--wt-sheet-h", null);
    }

    private void ResetToDefault()
    {
        _panelRef.Current?.SetStyleOverride("--wt-sheet-w", null);
        _panelRef.Current?.SetStyleOverride("--wt-sheet-h", null);
        if (Model is null)
        {
            return;
        }

        Model.SetDetailSheetWidth(ResizeConstraints.SheetDefaultWidth);
        Model.SetDetailSheetHeightPercent(ResizeConstraints.SheetDefaultHeightPercent);
    }
}
