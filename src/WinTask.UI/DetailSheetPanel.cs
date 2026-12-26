using System.Globalization;
using AwAUI.UI;

namespace WinTask.UI;

/// <summary>Non-modal detail sheet with draggable left edge (360–640 px) and bottom-drawer height (40–90%).</summary>
public sealed class DetailSheetPanel : Component
{
    private const double MinWidth = 360;
    private const double MaxWidth = 640;
    private const double DefaultWidth = 448;
    private const double MinHeightPercent = 40;
    private const double MaxHeightPercent = 90;
    private const double DefaultHeightPercent = 72;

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

    public DetailSheetPanel()
    {
        _widthSplitter = new SplitterHandle
        {
            Vertical = true,
            ExtraClass = "wt-sheet-resizer-v",
            AriaLabel = static value => string.Create(CultureInfo.InvariantCulture, $"调整详情面板宽度，当前 {value:0} 像素"),
            Tooltip = "拖动调整详情面板宽度 · 双击复位",
            Min = MinWidth,
            Max = MaxWidth,
            Step = 16,
            LargeStep = 48,
            Direction = -1,
            GetValue = () => Model?.Ui.Peek().DetailSheetWidth ?? DefaultWidth,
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
            Min = MinHeightPercent,
            Max = MaxHeightPercent,
            Step = 6,
            LargeStep = 12,
            Direction = -1,
            GetValue = () => Model?.Ui.Peek().DetailSheetHeightPercent ?? DefaultHeightPercent,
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

        Model.SetDetailSheetWidth(DefaultWidth);
        Model.SetDetailSheetHeightPercent(DefaultHeightPercent);
    }
}
