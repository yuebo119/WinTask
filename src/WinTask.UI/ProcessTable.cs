using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>
/// Self-rendered virtualized process table. The DOM header keeps column resizers/sort/menu
/// accessibility; visible rows are painted into a DrawingSurface and driven by a native scroll
/// container, so scrolling invalidates paint without rebuilding the element tree.
/// </summary>
public sealed class ProcessTable : Component
{
    private const int SemanticPoolSize = 64;
    private const int DefaultViewportHeight = 800;
    private const int MaxAriaLabelCacheEntries = 1024;

    private readonly ProcessTablePainter _painter = new();
    private readonly Ref<Element> _rootRef = new();
    private readonly Ref<Element> _surfaceRef = new();
    private readonly Ref<Element> _scrollRef = new();
    private readonly Ref<Element>[] _a11yRefs = new Ref<Element>[SemanticPoolSize];
    private readonly int[] _semanticSlots = new int[SemanticPoolSize];
    private readonly string?[] _semanticLabels = new string?[SemanticPoolSize];
    private readonly bool[] _semanticSelected = new bool[SemanticPoolSize];
    private readonly int[] _semanticSetSizes = new int[SemanticPoolSize];
    private readonly Dictionary<AriaLabelKey, LinkedListNode<AriaLabelCacheEntry>> _ariaLabelCache = new();
    private readonly LinkedList<AriaLabelCacheEntry> _ariaLabelOrder = new();
    private bool _ariaRegionEnglish;
    private readonly Action<DrawingSurfacePaintContext> _drawDelegate;
    private ProcessColumnKey? _resizeKey;
    private double _resizeStartX;
    private double _resizeStartWidth;
    private double _resizeOriginalWidth;
    private long _resizeRequestId;
    private ProcessColumnKey? _lastBoundaryKey;
    private long _lastBoundaryTime;
    private ProcessKey? _lastClickKey;
    private long _lastClickTime;
    private int _paintVersion;
    private int _hoverRowIndex = -1;
    private ProcessKey? _hoverKey;
    private HoverCardPhase _hoverCardPhase;
    private int _hoverCardRow = -1;
    private ProcessKey _hoverCardKey;
    private Point _hoverCardPointer;
    private float _hoverCardOpacity;
    private double _hoverCardPhaseStartMs;
    private int _hoverCardVersion;
    private IDisposable? _hoverCardTimer;
    private double _lastViewportHeight;
    private double _lastViewportWidth;
    private ProcessTableColumnsLayout? _activeLayout;
    private double _activeLayoutViewportWidth;
    private ProcessTableColumnsLayout? _headerLayout;
    private double _headerLayoutViewportWidth;
    private ProcessColumnKey? _resizePreviewKey;
    private double _resizePreviewWidth;
    private bool _resizeMoved;
    private int _buildCount;
    private int _lastScrollRevision = -1;
    private readonly State<long> _summaryRevision = new(0);
    private readonly StringBuilder _a11yBuilder = new(256);
    private ProcessSort _headerSort;
    private LanguagePreference _boundLanguage;
    private bool _boundShowSensitive;
    private readonly Ref<Element>[] _ghostRefs = new Ref<Element>[64];
    private readonly Ref<Element>[] _headTipRefs = new Ref<Element>[64];
    private readonly Ref<Element>[] _headCellRefs = new Ref<Element>[64];
    private readonly Ref<Element>[] _resizerRefs = new Ref<Element>[64];
    private List<ProcessColumnKey>? _dragPreviewColumns;
    private readonly Ref<Element> _insertRef = new();
    private readonly Ref<Element> _resizeGuideRef = new();
    private ProcessColumnKey? _headTipKey;
    private ProcessColumnKey? _dragColumnKey;
    private long _dragPointerId;
    private double _dragStartX;
    private double _dragLastDelta;
    private int _dragTargetIndex = -1;
    private bool _columnDragActive;
    private bool _suppressHeaderClick;
    private Element? _dragCaptureTarget;
    private Element? _resizeCaptureTarget;
    private object? _resizeInteractionToken;
    private object? _columnDragInteractionToken;

    public ProcessTable()
    {
        _drawDelegate = ctx => _painter.Paint(ctx, this);
        _ariaRegionEnglish = Loc.IsEnglish;
        for (int i = 0; i < SemanticPoolSize; i++)
        {
            _a11yRefs[i] = new Ref<Element>();
            _semanticSlots[i] = -1;
            _semanticSetSizes[i] = -1;
        }

        for (int i = 0; i < _ghostRefs.Length; i++)
        {
            _ghostRefs[i] = new Ref<Element>();
            _headTipRefs[i] = new Ref<Element>();
            _headCellRefs[i] = new Ref<Element>();
            _resizerRefs[i] = new Ref<Element>();
        }
    }

    protected override void OnMount()
    {
        base.OnMount();
        if (Root is { } root)
        {
            root.Input.PreviewKeyDown += OnPreviewKeyDown;
        }
    }

    protected override void OnUnmount()
    {
        if (_dragColumnKey is not null)
        {
            CancelColumnDrag();
        }

        if (_resizeKey is { } resizeKey)
        {
            CancelResize(resizeKey);
        }

        ResetHoverCard();
        Model?.ClearRowHover();
        _hoverRowIndex = -1;
        _hoverKey = null;
        if (Root is { } root)
        {
            root.Input.PreviewKeyDown -= OnPreviewKeyDown;
        }

        base.OnUnmount();
    }

    private enum HoverCardPhase
    {
        Hidden = 0,
        Pending = 1,
        FadingIn = 2,
        Visible = 3,
        FadingOut = 4,
    }

    private void OnPreviewKeyDown(KeyEvent e)
    {
        if (e.Key != "Escape")
        {
            return;
        }

        if (_dragColumnKey is not null)
        {
            CancelColumnDrag();
            e.PreventDefault();
            e.StopPropagation();
            return;
        }

        if (_resizeKey is { } resizeKey)
        {
            CancelResize(resizeKey);
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    public AppModel? Model { get; set; }

    public ProcessViewRow[] Rows { get; set; } = [];

    public string SearchText { get; set; } = string.Empty;

    public IReadOnlyList<ProcessColumnKey> Columns { get; set; } = [];

    /// <summary>Live preview order while dragging a header (not persisted until drop).</summary>
    internal IReadOnlyList<ProcessColumnKey> ActiveColumns =>
        _dragPreviewColumns is { Count: > 0 } preview ? preview : Columns;

    /// <summary>Column currently lifted during header drag, if any.</summary>
    internal ProcessColumnKey? DragColumnKey => _columnDragActive ? _dragColumnKey : null;

    /// <summary>Horizontal offset of the dragged column body relative to its preview slot.</summary>
    internal double DragColumnOffsetX { get; private set; }

    internal ProcessTableColumnsLayout GetActiveLayout(double viewportWidth)
    {
        double width = Math.Max(1d, viewportWidth);
        if (_activeLayout is null
            || Math.Abs(_activeLayoutViewportWidth - width) > 0.5
            || !ColumnsMatch(_activeLayout.Columns, ActiveColumns))
        {
            _activeLayout = ProcessTableLayout.Compute(ActiveColumns, Widths, width, _resizePreviewKey, _resizePreviewWidth);
            _activeLayoutViewportWidth = width;
        }

        return _activeLayout;
    }

    /// <summary>Header DOM always keeps the persisted column order while dragging; preview order is applied through visual offsets.</summary>
    private ProcessTableColumnsLayout GetHeaderLayout(double viewportWidth)
    {
        double width = Math.Max(1d, viewportWidth);
        if (_headerLayout is null || Math.Abs(_headerLayoutViewportWidth - width) > 0.5)
        {
            _headerLayout = ProcessTableLayout.Compute(Columns, Widths, width, _resizePreviewKey, _resizePreviewWidth);
            _headerLayoutViewportWidth = width;
        }

        return _headerLayout;
    }

    private static bool ColumnsMatch(ProcessColumnKey[] layoutColumns, IReadOnlyList<ProcessColumnKey> columns)
    {
        if (layoutColumns.Length != columns.Count)
        {
            return false;
        }

        for (int i = 0; i < layoutColumns.Length; i++)
        {
            if (layoutColumns[i] != columns[i])
            {
                return false;
            }
        }

        return true;
    }

    private double CurrentViewportWidth()
    {
        if (_lastViewportWidth > 0)
        {
            return _lastViewportWidth;
        }

        double measured = _scrollRef.Current?.GetBoundingClientRect().Width ?? 0;
        return measured > 0 ? measured : 900d;
    }

    public Dictionary<ProcessColumnKey, double> Widths { get; set; } = [];

    public double TotalMemoryBytes { get; set; }

    public bool ResourcePercentMode { get; set; }

    public double TotalNetworkCapacityMbps { get; set; }

    public TableSummary Summary { get; set; } = TableSummary.Empty;

    public HashSet<ProcessKey> Selected { get; set; } = [];

    public int RowHeight { get; set; } = 32;

    public int IconRevision { get; set; }

    public bool Dark { get; set; }

    public bool HighContrast { get; set; }

    public AccentColor Accent { get; set; } = AccentColor.System;

    public Func<ProcessRow, double, double, ContextMenuModel>? RowMenu { get; set; }

    public Func<ProcessViewRow, double, double, ContextMenuModel>? GroupMenu { get; set; }

    public Func<ProcessColumnKey, double, double, ContextMenuModel>? ColumnMenu { get; set; }

    public ScrollController ScrollController { get; } = new();

    public int LastPaintedRows { get; internal set; }

    public int LastPaintedHeatCells { get; internal set; }

    public int LastPaintedImages { get; internal set; }

    public int LastPaintedGlyphs { get; internal set; }

    /// <summary>Diagnostic copy of the hover card content painted in the last frame (empty when no row is hovered).</summary>
    public string LastHoverTooltipText { get; internal set; } = string.Empty;

    internal int HoverCardRowIndex => _hoverCardPhase is HoverCardPhase.Pending or HoverCardPhase.Hidden ? -1 : _hoverCardRow;

    internal Point HoverCardPointer => _hoverCardPointer;

    internal float HoverCardOpacity => _hoverCardOpacity;

    internal int HoverRowIndex => _hoverRowIndex;

    internal int BuildCount => _buildCount;

    internal ProcessTablePainter Painter => _painter;

    protected override string GlobalStyleSheet => ShellStyles.Css;

    protected override Node Build()
    {
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        Node node = Loc.Apply(BuildCore());
        if (_dragColumnKey is not null && _dragPointerId != 0)
        {
            Root?.RequestAfterLayout(ReapplyColumnDragVisuals);
        }

        Model?.Runtime.Meters.AddTableBuildAllocated((long)GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
        return node;
    }

    private Node BuildCore()
    {
        _buildCount++;
        _boundLanguage = Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese;
        _headerSort = Model?.Ui.Peek().Sort ?? ProcessSort.Default;
        ApplyPendingScroll();

        ProcessTableColumnsLayout headerLayout = GetHeaderLayout(CurrentViewportWidth());
        string style = $"--wt-cols: {headerLayout.Tracks}; --wt-minw: 0px; --wt-row-h: {RowHeight.ToString("0", CultureInfo.InvariantCulture)}px;";
        Node header = BuildHeader();
        Node body = Rows.Length == 0 ? BuildEmpty() : BuildBody();
        if (Rows.Length > 0)
        {
            _lastViewportHeight = _lastViewportHeight > 0 ? _lastViewportHeight : DefaultViewportHeight;
        }

        var table = new Div
        {
            Class = "wt-pt",
            Style = style,
            Ref = _rootRef,
            Role = Role.Grid,
            AriaLabel = "进程表",
            OnPointerMove = e =>
            {
                if (_resizeKey is { } resizeKey)
                {
                    OnResizePointerMove(resizeKey, e);
                    return;
                }

                if (_dragColumnKey is { } dragKey)
                {
                    UpdateColumnDrag(dragKey, e);
                }
            },
            OnPointerUp = e =>
            {
                if (_resizeKey is { } resizeKey)
                {
                    OnResizePointerUp(resizeKey, e);
                    return;
                }

                if (_dragColumnKey is { } dragKey)
                {
                    EndColumnDrag(dragKey, e, cancel: false);
                }
            },
            OnPointerCancel = e =>
            {
                if (_resizeKey is { } resizeKey)
                {
                    OnResizePointerCancel(resizeKey);
                    return;
                }

                if (_dragColumnKey is { } dragKey)
                {
                    EndColumnDrag(dragKey, e, cancel: true);
                }
            },
            Children =
            [
                new Div
                {
                    Class = "wt-pt-head-clip",
                    Children = [header],
                },
                body,
            ],
        };
        IReadOnlyList<ProcessColumnKey> activeColumns = ActiveColumns;
        for (int i = 0; i < activeColumns.Count; i++)
        {
            ProcessColumnKey key = activeColumns[i];
            table.Children.Add(new Div
            {
                Class = "wt-col-ghost",
                Ref = _ghostRefs[(int)key],
                Style = "display:none;",
                Children = [new Text(ProcessColumnLayout.ShortTitle(key))],
            });
        }

        table.Children.Add(new Div { Class = "wt-col-insert", Ref = _insertRef, Style = "display:none;" });
        table.Children.Add(new Div { Class = "wt-col-resize-guide", Ref = _resizeGuideRef, Style = "display:none;" });
        for (int i = 0; i < activeColumns.Count; i++)
        {
            ProcessColumnKey key = activeColumns[i];
            table.Children.Add(new Div
            {
                Class = "wt-head-tip",
                Ref = _headTipRefs[(int)key],
                Style = "display:none;",
                Children = [new Text(HeaderTooltip(key))],
            });
        }

        table.Attributes["aria-rowcount"] = (Rows.Length + 1).ToString(CultureInfo.InvariantCulture);
        table.Attributes["aria-colcount"] = ActiveColumns.Count.ToString(CultureInfo.InvariantCulture);
        return table;
    }

    private Node BuildEmpty() => new Div
    {
        Class = "wt-pt-empty",
        Children =
        [
            new Text("没有匹配的进程") { Class = "wt-empty-title" },
            new Text("尝试清除搜索条件或切换视图") { Class = "wt-empty-sub" },
        ],
    };

    private Node BuildBody()
    {
        int rowHeight = Math.Max(1, RowHeight);
        double totalHeight = Rows.Length * (double)rowHeight;
        NodeList semantic = BuildSemanticRows(rowHeight);
        var surface = new DrawingSurface
        {
            Class = "wt-pt-surface",
            Ref = _surfaceRef,
            Draw = _drawDelegate,
            PaintVersion = _paintVersion,
            ClipToBounds = true,
            Style = "position:absolute;left:0;top:0;width:100%;height:100%;",
            OnContentBoxChanged = OnSurfaceContentBoxChanged,
        };
        var scroll = new Div
        {
            Class = "wt-pt-scroll",
            Ref = _scrollRef,
            ScrollController = ScrollController,
            OnScroll = OnBodyScroll,
            OnPointerDown = OnBodyPointerDown,
            OnPointerMove = OnBodyPointerMove,
            OnPointerLeave = OnBodyPointerLeave,
            Children =
            [
                new Div
                {
                    Class = "wt-pt-spacer",
                    Style = string.Create(CultureInfo.InvariantCulture, $"width:100%;height:{totalHeight:0}px;"),
                    Children = semantic,
                },
            ],
        };
        return new Div
        {
            Class = "wt-pt-body",
            Children = [surface, scroll],
        };
    }

    private NodeList BuildSemanticRows(int rowHeight)
    {
        Array.Fill(_semanticSlots, -1);
        var nodes = new NodeList();
        double scrollY = Math.Max(0, ScrollController.OffsetY);
        double viewportHeight = _lastViewportHeight > 0 ? _lastViewportHeight : DefaultViewportHeight;
        int first = Math.Clamp((int)Math.Floor(scrollY / rowHeight), 0, Math.Max(0, Rows.Length - 1));
        int last = Math.Min(
            Math.Clamp((int)Math.Floor((scrollY + viewportHeight - 0.01) / rowHeight), first, Rows.Length - 1),
            first + SemanticPoolSize - 1);
        for (int slot = 0; slot < SemanticPoolSize; slot++)
        {
            int rowIndex = first + ((slot - first) % SemanticPoolSize + SemanticPoolSize) % SemanticPoolSize;
            if (rowIndex >= first && rowIndex <= last)
            {
                ProcessViewRow viewRow = Rows[rowIndex];
                bool selected = viewRow.IsProcess && Selected.Contains(viewRow.Key);
                string label = GetRowAccessibleLabel(viewRow);
                var rowNode = new Div
                {
                    Class = "wt-pt-a11y-row",
                    Ref = _a11yRefs[slot],
                    Role = Role.Row,
                    Style = string.Create(CultureInfo.InvariantCulture, $"top:{rowIndex * rowHeight}px;"),
                };
                rowNode.Attributes["part"] = "item";
                rowNode.Attributes["aria-posinset"] = (rowIndex + 1).ToString(CultureInfo.InvariantCulture);
                rowNode.Attributes["aria-setsize"] = Rows.Length.ToString(CultureInfo.InvariantCulture);
                rowNode.Attributes["aria-label"] = label;
                if (selected)
                {
                    rowNode.Attributes["aria-selected"] = "true";
                }

                nodes.Add(rowNode);
                _semanticSlots[slot] = rowIndex;
                _semanticLabels[slot] = label;
                _semanticSelected[slot] = selected;
                _semanticSetSizes[slot] = Rows.Length;
            }
            else
            {
                nodes.Add(new Div
                {
                    Class = "wt-pt-a11y-row",
                    Ref = _a11yRefs[slot],
                    Role = Role.Row,
                    Style = "display:none;",
                });
                _semanticLabels[slot] = null;
                _semanticSelected[slot] = false;
                _semanticSetSizes[slot] = -1;
            }
        }

        return nodes;
    }

    private void OnSurfaceContentBoxChanged(Rect box, float scale)
    {
        _lastViewportHeight = box.Height;
        _lastViewportWidth = box.Width;
        ApplyLayoutOverride(box.Width);
        UpdateSemanticRows();
    }

    private void ApplyLayoutOverride(double viewportWidth)
    {
        ProcessTableColumnsLayout headerLayout = GetHeaderLayout(viewportWidth);
        if (_rootRef.Current is { } root)
        {
            root.SetStyleOverride("--wt-cols", headerLayout.Tracks);
            root.SetStyleOverride("--wt-minw", "0px");
        }

        InvalidateSurface();
    }

    private void OnBodyScroll(ScrollEvent e)
    {
        HideHoverCard(immediate: true);
        InvalidateSurface();
        UpdateSemanticRows();
    }

    private void ScrollToRow(int index)
    {
        if (index < 0 || index >= Rows.Length)
        {
            return;
        }

        double viewportHeight = _lastViewportHeight;
        if (viewportHeight <= 0 && _scrollRef.Current is { } scroll)
        {
            viewportHeight = scroll.GetBoundingClientRect().Height;
        }

        if (viewportHeight <= 0)
        {
            viewportHeight = DefaultViewportHeight;
        }

        double rowHeight = Math.Max(1, RowHeight);
        double rowTop = index * rowHeight;
        double rowBottom = rowTop + rowHeight;
        double offsetY = Math.Max(0, ScrollController.OffsetY);
        double target = offsetY;
        if (rowTop < offsetY)
        {
            target = rowTop;
        }
        else if (rowBottom > offsetY + viewportHeight)
        {
            target = rowBottom - viewportHeight;
        }

        double maxOffset = Math.Max(0, Rows.Length * rowHeight - viewportHeight);
        target = Math.Clamp(target, 0, maxOffset);
        if (Math.Abs(target - offsetY) > 0.5)
        {
            ScrollController.JumpTo(ScrollController.OffsetX, target);
        }
    }

    private void InvalidateSurface()
    {
        if (_surfaceRef.Current is DrawingSurfaceElement surface)
        {
            surface.InvalidatePaint();
        }
    }

    private void UpdateSemanticRows(bool force = false)
    {
        int rowHeight = Math.Max(1, RowHeight);
        ProcessViewRow[] rows = Rows;
        if (rows.Length == 0)
        {
            return;
        }

        double viewportHeight = _lastViewportHeight;
        if (viewportHeight <= 0 && _scrollRef.Current is { } scroll)
        {
            viewportHeight = scroll.GetBoundingClientRect().Height;
            _lastViewportHeight = viewportHeight;
        }

        if (viewportHeight <= 0)
        {
            viewportHeight = DefaultViewportHeight;
        }

        double scrollY = Math.Max(0, ScrollController.OffsetY);
        int first = Math.Clamp((int)Math.Floor(scrollY / rowHeight), 0, rows.Length - 1);
        int last = Math.Min(
            Math.Clamp((int)Math.Floor((scrollY + viewportHeight - 0.01) / rowHeight), first, rows.Length - 1),
            first + SemanticPoolSize - 1);
        string setSize = rows.Length.ToString(CultureInfo.InvariantCulture);
        for (int slot = 0; slot < SemanticPoolSize; slot++)
        {
            int mapped = _semanticSlots[slot];
            if (mapped < first || mapped > last)
            {
                if (mapped >= 0 && _a11yRefs[slot].Current is { } element)
                {
                    element.SetAttributeOverride("part", string.Empty);
                    element.SetAttributeOverride("aria-posinset", string.Empty);
                    element.SetAttributeOverride("aria-label", string.Empty);
                    element.SetAttributeOverride("aria-selected", string.Empty);
                    element.SetStyleOverride("display", "none");
                }

                _semanticSlots[slot] = -1;
                _semanticLabels[slot] = null;
                _semanticSelected[slot] = false;
                _semanticSetSizes[slot] = -1;
            }
        }

        for (int rowIndex = first; rowIndex <= last; rowIndex++)
        {
            int slot = rowIndex % SemanticPoolSize;
            bool sameSlot = _semanticSlots[slot] == rowIndex;
            if (sameSlot && !force)
            {
                continue;
            }

            if (_a11yRefs[slot].Current is not { } element)
            {
                continue;
            }

            ProcessViewRow viewRow = rows[rowIndex];
            bool selected = viewRow.IsProcess && Selected.Contains(viewRow.Key);
            if (!sameSlot)
            {
                element.SetAttributeOverride("part", "item");
                element.SetAttributeOverride("aria-posinset", (rowIndex + 1).ToString(CultureInfo.InvariantCulture));
                element.SetStyleOverride("display", "block");
                element.SetStyleOverride("top", (rowIndex * rowHeight).ToString(CultureInfo.InvariantCulture) + "px");
            }

            if (!sameSlot || _semanticSetSizes[slot] != rows.Length)
            {
                element.SetAttributeOverride("aria-setsize", setSize);
                _semanticSetSizes[slot] = rows.Length;
            }

            string label = GetRowAccessibleLabel(viewRow);
            if (!sameSlot || !string.Equals(_semanticLabels[slot], label, StringComparison.Ordinal))
            {
                element.SetAttributeOverride("aria-label", label);
                _semanticLabels[slot] = label;
            }

            if (!sameSlot || _semanticSelected[slot] != selected)
            {
                element.SetAttributeOverride("aria-selected", selected ? "true" : string.Empty);
                _semanticSelected[slot] = selected;
            }

            _semanticSlots[slot] = rowIndex;
        }
    }

    private void InvalidateAriaLabelCache()
    {
        _ariaLabelCache.Clear();
        _ariaLabelOrder.Clear();
    }

    private string GetRowAccessibleLabel(ProcessViewRow viewRow)
    {
        if (_ariaRegionEnglish != Loc.IsEnglish)
        {
            _ariaRegionEnglish = Loc.IsEnglish;
            InvalidateAriaLabelCache();
        }

        var key = new AriaLabelKey(viewRow.Kind, viewRow.Key, viewRow.GroupKey);
        ulong signature = ComputeAriaSignature(viewRow);
        if (_ariaLabelCache.TryGetValue(key, out LinkedListNode<AriaLabelCacheEntry>? node))
        {
            if (node.Value.Signature == signature)
            {
                if (!ReferenceEquals(node, _ariaLabelOrder.Last))
                {
                    _ariaLabelOrder.Remove(node);
                    _ariaLabelOrder.AddLast(node);
                }

                return node.Value.Label;
            }

            string updated = BuildRowAccessibleLabel(viewRow);
            node.Value = new AriaLabelCacheEntry(key, signature, updated);
            _ariaLabelOrder.Remove(node);
            _ariaLabelOrder.AddLast(node);
            return updated;
        }

        string label = BuildRowAccessibleLabel(viewRow);
        if (_ariaLabelCache.Count >= MaxAriaLabelCacheEntries && _ariaLabelOrder.First is { } oldest)
        {
            _ariaLabelCache.Remove(oldest.Value.Key);
            _ariaLabelOrder.RemoveFirst();
        }

        LinkedListNode<AriaLabelCacheEntry> created = _ariaLabelOrder.AddLast(new AriaLabelCacheEntry(key, signature, label));
        _ariaLabelCache[key] = created;
        return label;
    }

    private ulong ComputeAriaSignature(ProcessViewRow viewRow)
    {
        var first = new HashCode();
        first.Add(0x51A7E3);
        AddAriaSignature(ref first, viewRow);
        first.Add(ComputeAriaContextSignature());
        var second = new HashCode();
        second.Add(0x9E3779B9);
        AddAriaSignature(ref second, viewRow);
        second.Add(ComputeAriaContextSignature());
        return ((ulong)(uint)first.ToHashCode() << 32) | (uint)second.ToHashCode();
    }

    private ulong ComputeAriaContextSignature()
    {
        var hash = new HashCode();
        hash.Add(Loc.IsEnglish);
        hash.Add(ResourcePercentMode);
        hash.Add(TotalMemoryBytes);
        hash.Add(TotalNetworkCapacityMbps);
        hash.Add(SensitiveDisplay.IsVisible(Model));
        hash.Add(Columns.Count);
        for (int i = 0; i < Columns.Count; i++)
        {
            hash.Add((int)Columns[i]);
        }

        return (uint)hash.ToHashCode();
    }

    private static void AddAriaSignature(ref HashCode hash, ProcessViewRow viewRow)
    {
        hash.Add((int)viewRow.Kind);
        hash.Add(viewRow.Key);
        hash.Add(viewRow.Depth);
        hash.Add(viewRow.ChildCount);
        hash.Add(viewRow.IsExpanded);
        hash.Add(viewRow.GroupKey, StringComparer.Ordinal);
        hash.Add((int)viewRow.GroupReason);
        hash.Add((int)viewRow.SearchMatchField);
        AddRowAriaSignature(ref hash, viewRow.Row);
        if (viewRow.SearchMatchSource.IsValid)
        {
            AddRowAriaSignature(ref hash, viewRow.SearchMatchSource);
        }
    }

    private static void AddRowAriaSignature(ref HashCode hash, ProcessRowView row)
    {
        hash.Add(row.Key);
        hash.Add(row.Name, StringComparer.Ordinal);
        hash.Add(row.Status, StringComparer.Ordinal);
        hash.Add(row.CpuPercent);
        hash.Add(row.CpuUtilityPercent);
        hash.Add(row.MemoryBytes);
        hash.Add(row.DiskBytesPerSecond);
        hash.Add(row.NetworkMbps);
        hash.Add(row.GpuPercent);
        hash.Add(row.Power);
        hash.Add(row.Path, StringComparer.Ordinal);
        hash.Add(row.GroupName, StringComparer.Ordinal);
        hash.Add(row.GpuEngine, StringComparer.Ordinal);
        hash.Add(row.ParentPid);
        hash.Add(row.ThreadCount);
        hash.Add(row.HandleCount);
        hash.Add(row.UserName, StringComparer.Ordinal);
        hash.Add(row.CommandLine, StringComparer.Ordinal);
        hash.Add(row.Publisher, StringComparer.Ordinal);
        hash.Add(row.Signature, StringComparer.Ordinal);
        hash.Add(row.WorkingSetBytes);
        hash.Add(row.CommitBytes);
        hash.Add(row.ReadBytesPerSecond);
        hash.Add(row.WriteBytesPerSecond);
        hash.Add(row.OtherBytesPerSecond);
        hash.Add(row.ReadOperationsPerSecond);
        hash.Add(row.WriteOperationsPerSecond);
        hash.Add(row.OtherOperationsPerSecond);
        hash.Add(row.NetworkSendBytesPerSecond);
        hash.Add(row.NetworkReceiveBytesPerSecond);
        hash.Add(row.GpuDedicatedMemoryBytes);
        hash.Add(row.PriorityClass);
        hash.Add(row.SessionId);
        hash.Add(row.Flags);
        hash.Add(row.Is32Bit);
        hash.Add(row.IsCritical);
        hash.Add(row.UserSid, StringComparer.Ordinal);
        hash.Add(row.DisplayName, StringComparer.Ordinal);
        hash.Add(row.ApplicationName, StringComparer.Ordinal);
        hash.Add(row.PackageGroupKey, StringComparer.Ordinal);
        hash.Add(row.PackageLogoPath, StringComparer.Ordinal);
        hash.Add(row.GroupKey, StringComparer.Ordinal);
        hash.Add((int)row.IdentitySource);
        hash.Add(row.WorkUnitOwnerPid);
    }

    private readonly record struct AriaLabelKey(ProcessViewRowKind Kind, ProcessKey Key, string GroupKey);

    private readonly record struct AriaLabelCacheEntry(AriaLabelKey Key, ulong Signature, string Label);

    private string BuildRowAccessibleLabel(ProcessViewRow viewRow)
    {
        ProcessRowView row = viewRow.Row;
        StringBuilder builder = _a11yBuilder;
        builder.Clear();
        if (viewRow.IsSection)
        {
            bool sectionEnglish = Loc.IsEnglish;
            string state = viewRow.IsExpanded
                ? (sectionEnglish ? "expanded" : "已展开")
                : (sectionEnglish ? "collapsed" : "已折叠");
            if (sectionEnglish)
            {
                builder.Append(Loc.T(row.Name)).Append(" (").Append(viewRow.ChildCount).Append("), ").Append(state);
            }
            else
            {
                builder.Append(row.Name).Append('（').Append(viewRow.ChildCount).Append("），").Append(state);
            }

            return builder.ToString();
        }

        string? searchHint = ProcessNameUi.SearchHint(viewRow, SearchText);
        bool english = Loc.IsEnglish;
        if (viewRow.IsGroup)
        {
            AppendAccessibleName(builder, row);
            builder.Append(english ? " group" : " 分组");
            if (row.Is32Bit)
            {
                builder.Append(english ? ", 32-bit" : "，32 位");
            }

            builder.Append(english ? ", " : "，").Append(viewRow.ChildCount).Append(english ? " processes" : " 个进程");
            bool groupPercentMode = ResourcePercentMode;
            ResourceDisplayMode groupMode = groupPercentMode ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual;
            for (int i = 0; i < Columns.Count; i++)
            {
                ProcessColumnKey key = Columns[i];
                if (key == ProcessColumnKey.Name)
                {
                    continue;
                }

                builder.Append(english ? ", " : "，").Append(Loc.T(ProcessColumnLayout.ShortTitle(key))).Append(' ');
                if (key == ProcessColumnKey.Status)
                {
                    builder.Append(Loc.T(DisplayStatus(row.Status)));
                }
                else if (key == ProcessColumnKey.Power)
                {
                    builder.Append(Loc.T(MetricFormatter.FormatPowerLevel(row.Power)));
                }
                else
                {
                    AppendAriaColumnValue(builder, row, key, groupMode);
                }

                if (groupPercentMode && key == ProcessColumnKey.Disk)
                {
                    builder.Append(english ? ", " : "，").Append(Loc.T(DiskPercentModeAriaNote));
                }
                else if (groupPercentMode && key == ProcessColumnKey.Network)
                {
                    builder.Append(english ? ", " : "，").Append(Loc.T(NetworkPercentAriaNote));
                }
            }

            if (!string.IsNullOrEmpty(searchHint))
            {
                builder.Append(english ? ", " : "，").Append(searchHint);
            }

            return builder.ToString();
        }

        string separator = english ? ", " : "，";
        AppendAccessibleName(builder, row);
        if (row.Is32Bit)
        {
            builder.Append(separator).Append(Loc.T("32 位"));
        }

        builder.Append(separator).Append("PID ").Append(row.Pid);
        bool percentMode = ResourcePercentMode;
        ResourceDisplayMode mode = percentMode ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual;
        for (int i = 0; i < Columns.Count; i++)
        {
            ProcessColumnKey key = Columns[i];
            if (key == ProcessColumnKey.Name)
            {
                continue;
            }

            string title = Loc.T(ProcessColumnLayout.ShortTitle(key));
            builder.Append(separator).Append(title).Append(' ');
            if (key == ProcessColumnKey.Status)
            {
                builder.Append(Loc.T(DisplayStatus(row.Status)));
            }
            else if (key == ProcessColumnKey.Power)
            {
                builder.Append(Loc.T(MetricFormatter.FormatPowerLevel(row.Power)));
            }
            else
            {
                AppendAriaColumnValue(builder, row, key, mode);
            }

            if (percentMode && key == ProcessColumnKey.Disk)
            {
                builder.Append(english ? ", " : "，").Append(Loc.T(DiskPercentModeAriaNote));
            }
            else if (percentMode && key == ProcessColumnKey.Network)
            {
                builder.Append(english ? ", " : "，").Append(Loc.T(NetworkPercentAriaNote));
            }
        }

        if (viewRow.Depth > 0 && viewRow.GroupReason != ProcessGroupReason.None)
        {
            builder.Append(separator)
                .Append(Loc.T("归属原因"))
                .Append(' ')
                .Append(Loc.T(ProcessPage.GroupReasonFull(viewRow.GroupReason)));
        }

        if (!string.IsNullOrEmpty(searchHint))
        {
            builder.Append(separator).Append(searchHint);
        }

        return builder.ToString();
    }

    private void AppendAriaColumnValue(StringBuilder builder, ProcessRowView row, ProcessColumnKey key, ResourceDisplayMode mode)
    {
        string value = ProcessCellFormatter.Text(key, row, mode, TotalMemoryBytes, TotalNetworkCapacityMbps);
        if (!SensitiveDisplay.IsVisible(Model) && key is ProcessColumnKey.Path or ProcessColumnKey.CommandLine or ProcessColumnKey.UserName)
        {
            value = SensitiveDisplay.Text(false, value);
        }

        builder.Append(value);
    }

    private static void AppendAccessibleName(StringBuilder builder, ProcessRowView row)
    {
        builder.Append(ProcessNameUi.Title(row));
        string? hint = ProcessNameUi.ExeHint(row);
        if (!string.IsNullOrEmpty(hint))
        {
            builder.Append(" (").Append(hint).Append(')');
        }
    }

    private static string DisplayStatus(string status) =>
        status is "效率模式" or "已挂起" or "无响应" ? status : "运行中";

    /// <summary>
    /// Incremental update path for the shell page: row/metric/selection/search updates patch the
    /// existing semantic rows, repaint the surface and refresh bound header summaries without
    /// rebuilding the header/body DOM. Structural changes (columns, widths, sort, row height,
    /// language, model or row count) still trigger a normal component rebuild.
    /// </summary>
    internal void Sync(
        AppModel model,
        ProcessViewRow[] rows,
        UiState ui,
        IReadOnlyList<ProcessColumnKey> columns,
        int rowHeight,
        TableSummary summary,
        double totalMemoryBytes,
        double totalNetworkCapacityMbps,
        bool dark,
        bool highContrast,
        AccentColor accent)
    {
        bool mounted = IsMounted && _surfaceRef.Current is not null && _buildCount > 0;
        if (!mounted)
        {
            AssignProps(model, rows, ui.Search, columns, ui.ColumnWidths, ui.Selected, rowHeight, summary, totalMemoryBytes,
                ui.ResourceMode == ResourceDisplayMode.Percent, totalNetworkCapacityMbps, ui.IconRevision, dark, highContrast, accent);
            _headerSort = ui.Sort;
            _boundLanguage = model.Settings.Language.Preference;
            return;
        }

        bool modelChanged = !ReferenceEquals(Model, model);
        bool columnsChanged = !ColumnsEqual(Columns, columns);
        bool widthsChanged = !ReferenceEquals(Widths, ui.ColumnWidths);
        bool rowHeightChanged = RowHeight != rowHeight;
        bool rowCountChanged = Rows.Length != rows.Length;
        bool sortChanged = !_headerSort.Equals(ui.Sort);
        bool languageChanged = _boundLanguage != model.Settings.Language.Preference;
        bool sensitiveChanged = _boundShowSensitive != SensitiveDisplay.IsVisible(model);
        if (modelChanged || columnsChanged || widthsChanged || rowHeightChanged || rowCountChanged || sortChanged || languageChanged || sensitiveChanged)
        {
            bool rowsRefChanged = !ReferenceEquals(Rows, rows);
            AssignProps(model, rows, ui.Search, columns, ui.ColumnWidths, ui.Selected, rowHeight, summary, totalMemoryBytes,
                ui.ResourceMode == ResourceDisplayMode.Percent, totalNetworkCapacityMbps, ui.IconRevision, dark, highContrast, accent);
            if (rowsRefChanged)
            {
                OnRowsChanged();
            }

            _activeLayout = null;
            _headerLayout = null;
            _paintVersion++;
            _headerSort = ui.Sort;
            _boundLanguage = model.Settings.Language.Preference;
            _boundShowSensitive = SensitiveDisplay.IsVisible(model);
            if (columnsChanged || widthsChanged)
            {
                ApplyLayoutOverride(CurrentViewportWidth());
            }

            Invalidate();
            return;
        }

        bool rowsChanged = !ReferenceEquals(Rows, rows);
        bool searchChanged = !string.Equals(SearchText, ui.Search, StringComparison.Ordinal);
        bool selectedChanged = !ReferenceEquals(Selected, ui.Selected);
        bool summaryChanged = !Equals(Summary, summary);
        bool iconChanged = IconRevision != ui.IconRevision;
        bool darkChanged = Dark != dark;
        bool contrastChanged = HighContrast != highContrast;
        bool accentChanged = Accent != accent;
        bool resourceModeChanged = ResourcePercentMode != (ui.ResourceMode == ResourceDisplayMode.Percent);
        bool totalMemoryChanged = !TotalMemoryBytes.Equals(totalMemoryBytes);
        bool totalNetworkChanged = !TotalNetworkCapacityMbps.Equals(totalNetworkCapacityMbps);
        bool sensitiveDisplayChanged = sensitiveChanged;

        AssignProps(model, rows, ui.Search, columns, ui.ColumnWidths, ui.Selected, rowHeight, summary, totalMemoryBytes,
            ui.ResourceMode == ResourceDisplayMode.Percent, totalNetworkCapacityMbps, ui.IconRevision, dark, highContrast, accent);

        if (rowsChanged)
        {
            OnRowsChanged();
        }

        if (summaryChanged)
        {
            _summaryRevision.Value++;
        }

        if (rowsChanged || searchChanged || selectedChanged || resourceModeChanged || totalMemoryChanged || totalNetworkChanged || sensitiveDisplayChanged)
        {
            UpdateSemanticRows(force: true);
        }

        if (rowsChanged || searchChanged || selectedChanged || iconChanged || darkChanged || contrastChanged || accentChanged
            || resourceModeChanged || totalMemoryChanged || totalNetworkChanged || sensitiveDisplayChanged)
        {
            _paintVersion++;
            InvalidateSurface();
        }

        ApplyPendingScroll();
    }

    private void AssignProps(
        AppModel model,
        ProcessViewRow[] rows,
        string searchText,
        IReadOnlyList<ProcessColumnKey> columns,
        Dictionary<ProcessColumnKey, double> widths,
        HashSet<ProcessKey> selected,
        int rowHeight,
        TableSummary summary,
        double totalMemoryBytes,
        bool resourcePercentMode,
        double totalNetworkCapacityMbps,
        int iconRevision,
        bool dark,
        bool highContrast,
        AccentColor accent)
    {
        bool sensitiveVisible = SensitiveDisplay.IsVisible(model);
        bool regionChanged = !string.Equals(SearchText, searchText, StringComparison.Ordinal)
            || !ColumnsEqual(Columns, columns)
            || ResourcePercentMode != resourcePercentMode
            || !TotalMemoryBytes.Equals(totalMemoryBytes)
            || !TotalNetworkCapacityMbps.Equals(totalNetworkCapacityMbps)
            || _boundShowSensitive != sensitiveVisible;
        if (regionChanged)
        {
            InvalidateAriaLabelCache();
        }

        _boundShowSensitive = sensitiveVisible;
        Model = model;
        Rows = rows;
        SearchText = searchText;
        Columns = columns;
        Widths = widths;
        Selected = selected;
        RowHeight = rowHeight;
        Summary = summary;
        TotalMemoryBytes = totalMemoryBytes;
        ResourcePercentMode = resourcePercentMode;
        TotalNetworkCapacityMbps = totalNetworkCapacityMbps;
        IconRevision = iconRevision;
        Dark = dark;
        HighContrast = highContrast;
        Accent = accent;
    }

    private static bool ColumnsEqual(IReadOnlyList<ProcessColumnKey> left, IReadOnlyList<ProcessColumnKey> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    private void ApplyPendingScroll()
    {
        if (Model?.Ui.Peek() is { ScrollRevision: var scrollRevision, ScrollToIndex: >= 0 } scrollState
            && scrollRevision != _lastScrollRevision)
        {
            _lastScrollRevision = scrollRevision;
            int index = scrollState.ScrollToIndex;
            Root?.RequestAfterLayout(() => ScrollToRow(index));
        }
    }

    private void OnRowsChanged()
    {
        int mappedHover = -1;
        if (_hoverKey is { } hoverKey)
        {
            for (int i = 0; i < Rows.Length; i++)
            {
                if (!Rows[i].IsSection && HoverKey(Rows[i]).Equals(hoverKey))
                {
                    mappedHover = i;
                    break;
                }
            }

            if (mappedHover < 0)
            {
                Model?.RowHoverLeave(hoverKey);
                _hoverKey = null;
            }
        }

        _hoverRowIndex = mappedHover;
        if (_hoverCardPhase != HoverCardPhase.Hidden)
        {
            int mapped = -1;
            for (int i = 0; i < Rows.Length; i++)
            {
                if (!Rows[i].IsSection && HoverKey(Rows[i]).Equals(_hoverCardKey))
                {
                    mapped = i;
                    break;
                }
            }

            if (mapped >= 0)
            {
                _hoverCardRow = mapped;
            }
            else
            {
                ResetHoverCard();
            }
        }
    }

    protected override bool PropsEqual(Component other)
    {
        if (other is not ProcessTable table)
        {
            return false;
        }

        return ReferenceEquals(Model, table.Model)
            && ReferenceEquals(Rows, table.Rows)
            && string.Equals(SearchText, table.SearchText, StringComparison.Ordinal)
            && ReferenceEquals(Columns, table.Columns)
            && ReferenceEquals(Widths, table.Widths)
            && ReferenceEquals(Selected, table.Selected)
            && Summary == table.Summary
            && RowHeight == table.RowHeight
            && IconRevision == table.IconRevision
            && Dark == table.Dark
            && HighContrast == table.HighContrast
            && Accent == table.Accent
            && ResourcePercentMode == table.ResourcePercentMode
            && TotalNetworkCapacityMbps.Equals(table.TotalNetworkCapacityMbps)
            && TotalMemoryBytes.Equals(table.TotalMemoryBytes);
    }

    protected override void AdoptProps(Component other)
    {
        if (other is not ProcessTable table)
        {
            return;
        }

        bool rowsChanged = !ReferenceEquals(Rows, table.Rows);
        bool layoutChanged = !ReferenceEquals(Columns, table.Columns) || !ReferenceEquals(Widths, table.Widths);
        bool regionChanged = layoutChanged
            || !string.Equals(SearchText, table.SearchText, StringComparison.Ordinal)
            || ResourcePercentMode != table.ResourcePercentMode
            || !TotalMemoryBytes.Equals(table.TotalMemoryBytes)
            || !TotalNetworkCapacityMbps.Equals(table.TotalNetworkCapacityMbps);
        if (regionChanged)
        {
            InvalidateAriaLabelCache();
        }

        Model = table.Model;
        Rows = table.Rows;
        SearchText = table.SearchText;
        Columns = table.Columns;
        Widths = table.Widths;
        TotalMemoryBytes = table.TotalMemoryBytes;
        ResourcePercentMode = table.ResourcePercentMode;
        TotalNetworkCapacityMbps = table.TotalNetworkCapacityMbps;
        Summary = table.Summary;
        Selected = table.Selected;
        RowHeight = table.RowHeight;
        IconRevision = table.IconRevision;
        Dark = table.Dark;
        HighContrast = table.HighContrast;
        Accent = table.Accent;
        RowMenu = table.RowMenu;
        GroupMenu = table.GroupMenu;
        ColumnMenu = table.ColumnMenu;
        if (rowsChanged)
        {
            OnRowsChanged();
        }

        _activeLayout = null;
        _headerLayout = null;
        _paintVersion++;
        if (layoutChanged)
        {
            ApplyLayoutOverride(CurrentViewportWidth());
        }
    }

    private Node BuildHeader()
    {
        var cells = new NodeList();
        for (int i = 0; i < Columns.Count; i++)
        {
            cells.Add(BuildHeaderCell(Columns[i]));
        }

        return new Div
        {
            Class = "wt-pt-row wt-pt-head",
            Role = Role.Row,
            Children = cells,
        };
    }

    private Node BuildHeaderCell(ProcessColumnKey key)
    {
        var children = new NodeList
        {
            new Text(ProcessColumnLayout.ShortTitle(key)) { Class = "wt-head-title" },
        };

        bool hasSummary = key is ProcessColumnKey.Cpu or ProcessColumnKey.Memory or ProcessColumnKey.Disk or ProcessColumnKey.Network or ProcessColumnKey.Gpu;
        if (hasSummary)
        {
            ProcessColumnKey summaryKey = key;
            Text boundSummary = Text.Bind(() =>
            {
                _ = _summaryRevision.Value;
                return SummaryText(summaryKey) ?? string.Empty;
            });
            children.Add(new Span { Class = "wt-head-summary", Children = [boundSummary] });
        }

        ProcessSort sort = Model?.Ui.Peek().Sort ?? ProcessSort.Default;
        if (sort.Key == key)
        {
            children.Add(UiKit.Icon(sort.Descending ? WtIcons.ArrowDown : WtIcons.ArrowUp, 14, "wt-sort-arrow"));
        }

        string contentClass = hasSummary ? "wt-head-content has-summary" : "wt-head-content";

        bool rightAligned = key is not (ProcessColumnKey.Name or ProcessColumnKey.Status);
        string cls = "wt-pt-head-cell" + (rightAligned ? " num" : string.Empty)
            + (key == ProcessColumnKey.Name ? " name" : string.Empty)
            + (key == ProcessColumnKey.Power ? " power-col" : string.Empty);

        double width = Widths.TryGetValue(key, out double overrideWidth)
            ? overrideWidth
            : ProcessColumnLayout.DefaultWidth(key);

        var resizer = new Div
        {
            Class = "wt-col-resizer",
            Ref = _resizerRefs[(int)key],
            TabIndex = 0,
            Role = Role.Separator,
            AriaLabel = string.Create(CultureInfo.InvariantCulture, $"调整{ProcessColumnLayout.ShortTitle(key)}列宽，当前 {width:0} 像素"),
            OnPointerDown = e => OnResizePointerDown(key, e),
            OnPointerMove = e => OnResizePointerMove(key, e),
            OnPointerUp = e => OnResizePointerUp(key, e),
            OnPointerCancel = _ => OnResizePointerCancel(key),
            OnKeyDown = e => OnResizeKeyDown(key, e),
        };
        resizer.Attributes["aria-valuenow"] = width.ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuemin"] = ProcessColumnLayout.MinWidth(key).ToString("0", CultureInfo.InvariantCulture);
        resizer.Attributes["aria-valuemax"] = ProcessColumnLayout.MaxWidth(key).ToString("0", CultureInfo.InvariantCulture);
        resizer.OnClick = e =>
        {
            e.PreventDefault();
            e.StopPropagation();
        };

        var headerCell = new Div
        {
            Class = cls,
            Ref = _headCellRefs[(int)key],
            Role = Role.None,
            TabIndex = 0,
            OnClick = _ =>
            {
                if (_suppressHeaderClick)
                {
                    _suppressHeaderClick = false;
                    return;
                }

                Model?.ToggleSort(key);
            },
            OnPointerDown = e =>
            {
                HideHeaderTip();
                if (e.Button == PointerButtons.Right)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    ContextMenuModel? menu = ColumnMenu?.Invoke(key, e.Position.X, e.Position.Y);
                    if (menu is not null)
                    {
                        Model?.OpenContextMenu(menu);
                    }

                    return;
                }

                if (e.Button == PointerButtons.Left)
                {
                    BeginColumnDrag(key, e);
                }
            },
            OnPointerEnter = e => ShowHeaderTip(key, e),
            OnPointerLeave = _ => HideHeaderTip(key),
            OnPointerMove = e => UpdateColumnDrag(key, e),
            OnPointerUp = e => EndColumnDrag(key, e, cancel: false),
            OnPointerCancel = e => EndColumnDrag(key, e, cancel: true),
            OnKeyDown = e => OnHeaderKeyDown(key, e),
            Children =
            [
                new Div { Class = contentClass, Children = children },
                resizer,
            ],
        };
        headerCell.Attributes["role"] = "columnheader";
        if (sort.Key == key)
        {
            headerCell.Attributes["aria-sort"] = sort.Descending ? "descending" : "ascending";
        }

        return headerCell;
    }

    private const string DiskPercentModeAriaNote = "磁盘列保持实际读写吞吐";
    private const string NetworkPercentAriaNote = "发送+接收合计÷在线物理适配器链路容量合计，全双工可截断至100%，多适配器按容量合计";

    private static string HeaderTooltip(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Pid => "进程 ID",
        ProcessColumnKey.Disk => "磁盘：读 + 写吞吐；百分比模式仍显示实际吞吐；表头汇总为最忙磁盘活动时间",
        ProcessColumnKey.Network => "网络：发送 + 接收合计 ÷ 在线物理适配器链路容量合计；全双工双向满载可能达到 100% 截断；多适配器按容量合计",
        _ => ProcessColumnLayout.Title(key),
    };

    private void ShowHeaderTip(ProcessColumnKey key, PointerEvent e)
    {
        if (_resizeKey is not null || key < 0 || (int)key >= _headTipRefs.Length)
        {
            return;
        }

        if (_headTipKey is { } previous && previous != key)
        {
            HideHeaderTip(previous);
        }

        Element? tip = _headTipRefs[(int)key].Current;
        Element? root = _rootRef.Current;
        if (tip is null || root is null)
        {
            return;
        }

        Rect cell = e.CurrentTarget?.GetBoundingClientRect() ?? default;
        Rect rootRect = root.GetBoundingClientRect();
        double left = cell.Width > 0 ? cell.Left - rootRect.Left + 8 : 8;
        tip.SetStyleOverride("left", left.ToString("0.#", CultureInfo.InvariantCulture) + "px");
        tip.SetStyleOverride("top", "58px");
        tip.SetStyleOverride("display", "block");
        _headTipKey = key;
    }

    private void HideHeaderTip(ProcessColumnKey key)
    {
        if (_headTipKey == key)
        {
            HideHeaderTip();
        }
    }

    private void HideHeaderTip()
    {
        if (_headTipKey is { } key && (int)key < _headTipRefs.Length)
        {
            _headTipRefs[(int)key].Current?.SetStyleOverride("display", "none");
        }

        _headTipKey = null;
    }

    private string? SummaryText(ProcessColumnKey key) => key switch
    {
        ProcessColumnKey.Cpu => MetricFormatter.FormatPercentHeader(Summary.CpuPercent),
        ProcessColumnKey.Memory => MetricFormatter.FormatPercentHeader(Summary.MemoryPercent),
        ProcessColumnKey.Disk => MetricFormatter.FormatPercentHeader(Summary.DiskPercent),
        ProcessColumnKey.Network => MetricFormatter.FormatNetworkPercentHeader(Summary.NetworkPercent),
        ProcessColumnKey.Gpu => MetricFormatter.FormatPercentHeader(Summary.GpuPercent),
        _ => null,
    };

    private void OnBodyPointerDown(PointerEvent e)
    {
        if (Model is null)
        {
            return;
        }

        if (Model.Ui.Peek().ContextMenu is not null)
        {
            Model.CloseMenus();
        }

        if (e.Button == PointerButtons.Right)
        {
            e.PreventDefault();
            e.StopPropagation();
            int rowIndex = RowIndexAt(e.Position);
            if (rowIndex >= 0 && !Rows[rowIndex].IsSection)
            {
                Model.SelectRowForContext(Rows[rowIndex]);
                OpenContextFor(Rows[rowIndex], e.Position.X, e.Position.Y);
            }

            return;
        }

        if (e.Button != PointerButtons.Left)
        {
            return;
        }

        int index = RowIndexAt(e.Position);
        if (index < 0)
        {
            return;
        }

        ProcessViewRow viewRow = Rows[index];
        if (viewRow.IsSection)
        {
            e.PreventDefault();
            Model.ClearGroupHeaderClickTracking();
            Model.ClearTreeProcessClickTracking();
            Model.ToggleGroupCollapsed(viewRow.GroupKey);
            return;
        }

        float localX = LocalX(e.Position);
        (double nameLeft, double nameWidthValue) = CurrentNameBounds();
        float nameWidth = (float)nameWidthValue;
        float nameLocalX = localX - (float)nameLeft;
        float indent = 10f + (viewRow.Depth <= 0 ? 0f : 24f + (Math.Min(viewRow.Depth, 6) - 1) * 14f);
        if (viewRow.ChildCount > 0 && nameLocalX >= indent && nameLocalX <= indent + 18f)
        {
            e.PreventDefault();
            if (viewRow.IsGroup)
            {
                Model.ClearGroupHeaderClickTracking();
                Model.ClearTreeProcessClickTracking();
                Model.ToggleGroupCollapsed(viewRow.GroupKey);
            }
            else
            {
                Model.ClearGroupHeaderClickTracking();
                Model.ClearTreeProcessClickTracking();
                Model.ToggleProcessCollapsed(viewRow.Key);
            }

            return;
        }

        if (!viewRow.IsGroup && nameLocalX >= nameWidth - 32f && nameLocalX <= nameWidth - 4f)
        {
            e.PreventDefault();
            Model.ClearGroupHeaderClickTracking();
            Model.ClearTreeProcessClickTracking();
            OpenContextFor(viewRow, e.Position.X, e.Position.Y);
            return;
        }

        if (viewRow.IsGroup)
        {
            Model.ClearTreeProcessClickTracking();
            if (Model.HandleGroupHeaderClick(viewRow))
            {
                e.PreventDefault();
                return;
            }

            Model.HandleRowClick(Rows, viewRow, (e.Modifiers & KeyModifiers.Control) != 0, shift: false);
            return;
        }

        if (viewRow.IsProcess && viewRow.ChildCount > 0)
        {
            if (Model.HandleTreeProcessClick(viewRow))
            {
                e.PreventDefault();
                _lastClickKey = null;
                return;
            }

            _lastClickKey = null;
            Model.ClearGroupHeaderClickTracking();
            Model.HandleRowClick(Rows, viewRow, (e.Modifiers & KeyModifiers.Control) != 0, (e.Modifiers & KeyModifiers.Shift) != 0);
            return;
        }

        Model.ClearGroupHeaderClickTracking();
        Model.ClearTreeProcessClickTracking();
        long now = Environment.TickCount64;
        if (_lastClickKey == viewRow.Key && now - _lastClickTime <= 500)
        {
            _lastClickKey = null;
            Model.OpenDetail(viewRow.Row);
            return;
        }

        _lastClickKey = viewRow.Key;
        _lastClickTime = now;
        Model.HandleRowClick(Rows, viewRow, (e.Modifiers & KeyModifiers.Control) != 0, (e.Modifiers & KeyModifiers.Shift) != 0);
    }

    private void OnBodyPointerMove(PointerEvent e)
    {
        int rowIndex = RowIndexAt(e.Position);
        ProcessKey? nextKey = rowIndex >= 0 && rowIndex < Rows.Length && !Rows[rowIndex].IsSection ? HoverKey(Rows[rowIndex]) : null;
        if (rowIndex >= 0 && rowIndex < Rows.Length && Rows[rowIndex].IsSection)
        {
            rowIndex = -1;
        }

        bool rowChanged = rowIndex != _hoverRowIndex || !Nullable.Equals(nextKey, _hoverKey);
        if (rowChanged)
        {
            if (_hoverKey is { } previous)
            {
                Model?.RowHoverLeave(previous);
            }

            _hoverRowIndex = rowIndex;
            _hoverKey = nextKey;
            if (nextKey is { } current)
            {
                Model?.RowHoverEnter(current);
            }

            InvalidateSurface();
        }

        if (rowIndex >= 0 && nextKey is { } cardKey && _dragColumnKey is null && _resizeKey is null && _scrollRef.Current is { } scroll)
        {
            Rect scrollRect = scroll.GetBoundingClientRect();
            float localX = (float)(e.Position.X - scrollRect.Left);
            float localY = (float)(e.Position.Y - scrollRect.Top);
            (double nameLeft, double nameWidth) = CurrentNameBounds();
            if (localX >= nameLeft && localX <= nameLeft + nameWidth)
            {
                UpdateHoverCardCandidate(rowIndex, cardKey, localX, localY);
                return;
            }
        }

        HideHoverCard();
    }

    private void OnBodyPointerLeave(PointerEvent e)
    {
        _ = e;
        // The pointer is outside the table body: clear any hover freeze even if this table
        // instance was rebuilt while the pointer was resting on a row.
        Model?.ClearRowHover();
        _hoverRowIndex = -1;
        _hoverKey = null;
        HideHoverCard();
        InvalidateSurface();
    }

    private bool ReduceMotion => Model?.Settings.Appearance.ReduceMotion == true;

    private double HoverClockMs => Root?.Clock?.Now.TotalMilliseconds ?? 0d;

    private void UpdateHoverCardCandidate(int rowIndex, ProcessKey key, float pointerX, float pointerY)
    {
        bool sameRow = _hoverCardRow == rowIndex && _hoverCardKey.Equals(key);
        if (sameRow && _hoverCardPhase is HoverCardPhase.Pending or HoverCardPhase.FadingIn or HoverCardPhase.Visible)
        {
            if (Math.Abs(_hoverCardPointer.X - pointerX) > 0.01f || Math.Abs(_hoverCardPointer.Y - pointerY) > 0.01f)
            {
                _hoverCardPointer = new Point(pointerX, pointerY);
                if (_hoverCardPhase is HoverCardPhase.FadingIn or HoverCardPhase.Visible)
                {
                    InvalidateSurface();
                }
            }

            return;
        }

        CancelHoverCardTimer();
        _hoverCardVersion++;
        _hoverCardPhase = HoverCardPhase.Pending;
        _hoverCardRow = rowIndex;
        _hoverCardKey = key;
        _hoverCardPointer = new Point(pointerX, pointerY);
        _hoverCardOpacity = 0f;
        IDisposable? timer = ScheduleHoverCardTimer(HoverCardTiming.ShowDelayMs, OnHoverCardShowDelayElapsed);
        if (timer is null)
        {
            OnHoverCardShowDelayElapsed();
        }
        else
        {
            _hoverCardTimer = timer;
        }
    }

    private void OnHoverCardShowDelayElapsed()
    {
        if (_hoverCardPhase != HoverCardPhase.Pending)
        {
            return;
        }

        if (ReduceMotion)
        {
            _hoverCardPhase = HoverCardPhase.Visible;
            _hoverCardOpacity = 1f;
            InvalidateSurface();
            return;
        }

        _hoverCardPhase = HoverCardPhase.FadingIn;
        _hoverCardPhaseStartMs = HoverClockMs;
        _hoverCardOpacity = 0f;
        InvalidateSurface();
        ScheduleHoverCardTick();
    }

    private void ScheduleHoverCardTick()
    {
        IDisposable? timer = ScheduleHoverCardTimer(HoverCardTiming.TickMs, TickHoverCard);
        if (timer is null)
        {
            FinishHoverCardAnimation();
        }
        else
        {
            _hoverCardTimer = timer;
        }
    }

    private void TickHoverCard()
    {
        double elapsed = HoverClockMs - _hoverCardPhaseStartMs;
        if (_hoverCardPhase == HoverCardPhase.FadingIn)
        {
            if (elapsed >= HoverCardTiming.FadeInMs)
            {
                _hoverCardPhase = HoverCardPhase.Visible;
                _hoverCardOpacity = 1f;
                InvalidateSurface();
                return;
            }

            _hoverCardOpacity = HoverCardTiming.FadeInAlpha(elapsed);
            InvalidateSurface();
            ScheduleHoverCardTick();
        }
        else if (_hoverCardPhase == HoverCardPhase.FadingOut)
        {
            if (elapsed >= HoverCardTiming.FadeOutMs)
            {
                ResetHoverCard();
                InvalidateSurface();
                return;
            }

            _hoverCardOpacity = HoverCardTiming.FadeOutAlpha(elapsed);
            InvalidateSurface();
            ScheduleHoverCardTick();
        }
    }

    private void FinishHoverCardAnimation()
    {
        if (_hoverCardPhase == HoverCardPhase.FadingIn)
        {
            _hoverCardPhase = HoverCardPhase.Visible;
            _hoverCardOpacity = 1f;
            InvalidateSurface();
        }
        else if (_hoverCardPhase == HoverCardPhase.FadingOut)
        {
            ResetHoverCard();
            InvalidateSurface();
        }
    }

    private void HideHoverCard(bool immediate = false)
    {
        if (_hoverCardPhase == HoverCardPhase.Hidden)
        {
            return;
        }

        if (_hoverCardPhase == HoverCardPhase.Pending)
        {
            ResetHoverCard();
            return;
        }

        if (_hoverCardPhase == HoverCardPhase.FadingOut)
        {
            return;
        }

        if (immediate || ReduceMotion)
        {
            ResetHoverCard();
            InvalidateSurface();
            return;
        }

        CancelHoverCardTimer();
        _hoverCardPhase = HoverCardPhase.FadingOut;
        _hoverCardPhaseStartMs = HoverClockMs;
        ScheduleHoverCardTick();
    }

    private void ResetHoverCard()
    {
        CancelHoverCardTimer();
        _hoverCardPhase = HoverCardPhase.Hidden;
        _hoverCardRow = -1;
        _hoverCardKey = default;
        _hoverCardOpacity = 0f;
        _hoverCardVersion++;
    }

    private void CancelHoverCardTimer()
    {
        _hoverCardTimer?.Dispose();
        _hoverCardTimer = null;
    }

    private IDisposable? ScheduleHoverCardTimer(int delayMs, Action callback)
    {
        UIClock? clock = Root?.Clock;
        if (clock is null)
        {
            return null;
        }

        int version = _hoverCardVersion;
        return clock.Schedule(TimeSpan.FromMilliseconds(delayMs), () =>
        {
            if (version != _hoverCardVersion)
            {
                return;
            }

            _hoverCardTimer = null;
            callback();
        });
    }

    private static ProcessKey HoverKey(ProcessViewRow viewRow) =>
        viewRow.IsGroup ? new ProcessKey(0, StringComparer.Ordinal.GetHashCode(viewRow.GroupKey)) : viewRow.Key;

    private int RowIndexAt(Point position)
    {
        if (Rows.Length == 0 || _scrollRef.Current is not { } scroll)
        {
            return -1;
        }

        Rect rect = scroll.GetBoundingClientRect();
        if (position.X < rect.Left || position.X > rect.Right || position.Y < rect.Top || position.Y > rect.Bottom)
        {
            return -1;
        }

        double localY = position.Y - rect.Top + ScrollController.OffsetY;
        int rowHeight = Math.Max(1, RowHeight);
        int index = (int)Math.Floor(localY / rowHeight);
        return index >= 0 && index < Rows.Length ? index : -1;
    }

    private float LocalX(Point position)
    {
        if (_scrollRef.Current is not { } scroll)
        {
            return 0f;
        }

        return (float)(position.X - scroll.GetBoundingClientRect().Left);
    }

    private (double Left, double Width) CurrentNameBounds()
    {
        ProcessTableColumnsLayout layout = GetActiveLayout(CurrentViewportWidth());
        double left = 0d;
        for (int i = 0; i < layout.Columns.Length; i++)
        {
            if (layout.Columns[i] == ProcessColumnKey.Name)
            {
                double width = i < layout.Widths.Length ? layout.Widths[i] : layout.NameWidth;
                return (left, width);
            }

            left += i < layout.Widths.Length ? layout.Widths[i] : 0d;
        }

        return (0d, layout.NameWidth);
    }

    private void OpenContextFor(ProcessViewRow viewRow, double x, double y)
    {
        AppModel? model = Model;
        if (model is null)
        {
            return;
        }

        model.SelectRowForContext(viewRow);
        ContextMenuModel? menu = viewRow.IsGroup ? GroupMenu?.Invoke(viewRow, x, y) : RowMenu?.Invoke(viewRow.Row.ToRow(), x, y);
        if (menu is not null)
        {
            model.OpenContextMenu(menu);
        }
    }

    private Element? HeaderCell(ProcessColumnKey key) => _headCellRefs[(int)key].Current;

    private static void ApplyColumnDragLift(Element cell)
    {
        cell.SetStyleOverride("z-index", "6");
        cell.SetStyleOverride("background", "var(--wt-card)");
        cell.SetStyleOverride("box-shadow", "inset 0 0 0 1px var(--wt-border-subtle)");
        cell.SetStyleOverride("transition", "none");
        cell.SetStyleOverride("cursor", "grabbing");
    }

    private void ReapplyColumnDragVisuals()
    {
        if (_dragColumnKey is not { } key || HeaderCell(key) is not { } source)
        {
            return;
        }

        if (_dragPointerId != 0 && _dragCaptureTarget is { } capture)
        {
            capture.SetPointerCapture(_dragPointerId);
        }

        if (!_columnDragActive)
        {
            return;
        }

        ApplyColumnDragLift(source);
        VisualProps props = VisualProps.Identity;
        props.TranslateX = (float)_dragLastDelta;
        source.SetVisualOverride(in props);
        if (_dragPreviewColumns is not null)
        {
            ApplyHeaderPreviewOffsets(key, GetHeaderLayout(CurrentViewportWidth()), animate: false);
        }
    }

    private void BeginColumnDrag(ProcessColumnKey key, PointerEvent e)
    {
        HideHoverCard(immediate: true);
        _dragColumnKey = key;
        _dragPointerId = e.PointerId;
        _dragStartX = e.Position.X;
        _dragLastDelta = 0;
        _dragTargetIndex = -1;
        _columnDragActive = false;
        _suppressHeaderClick = false;
        _columnDragInteractionToken = ResizeInteraction.Begin(CancelColumnDrag);
        _dragCaptureTarget = e.CurrentTarget ?? e.Target ?? _rootRef.Current;
        _dragCaptureTarget?.SetPointerCapture(e.PointerId);
    }

    private void UpdateColumnDrag(ProcessColumnKey key, PointerEvent e)
    {
        if (_dragColumnKey != key || _dragPointerId != e.PointerId)
        {
            return;
        }

        double delta = e.Position.X - _dragStartX;
        if (!_columnDragActive)
        {
            if (Math.Abs(delta) < 6)
            {
                return;
            }

            _columnDragActive = true;
            _dragPreviewColumns = new List<ProcessColumnKey>(Columns);
            if (HeaderCell(key) is { } headerCell)
            {
                ApplyColumnDragLift(headerCell);
            }
        }

        e.PreventDefault();
        e.StopPropagation();
        _dragLastDelta = delta;
        if (HeaderCell(key) is { } draggedCell)
        {
            VisualProps props = VisualProps.Identity;
            props.TranslateX = (float)delta;
            draggedCell.SetVisualOverride(in props);
        }

        double rootLeft = _rootRef.Current?.GetBoundingClientRect().Left ?? 0;
        double viewportWidth = CurrentViewportWidth();
        ProcessTableColumnsLayout baseLayout = GetHeaderLayout(viewportWidth);
        double localX = e.Position.X - rootLeft;
        double cursor = 0d;
        int gap = Columns.Count;
        for (int i = 0; i < Columns.Count; i++)
        {
            double width = i < baseLayout.Widths.Length ? baseLayout.Widths[i] : 0d;
            if (localX < cursor + width * 0.5)
            {
                gap = i;
                break;
            }

            cursor += width;
        }

        int current = -1;
        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i] == key)
            {
                current = i;
                break;
            }
        }

        if (current < 0 || Columns.Count <= 1)
        {
            return;
        }

        int target = current < gap ? gap - 1 : gap;
        target = Math.Clamp(target, 0, Columns.Count - 1);
        _dragTargetIndex = target;

        if (_dragPreviewColumns is null || _dragPreviewColumns.Count != Columns.Count)
        {
            _dragPreviewColumns = new List<ProcessColumnKey>(Columns);
        }

        bool orderChanged = false;
        if (_dragPreviewColumns.IndexOf(key) != target)
        {
            _dragPreviewColumns.Remove(key);
            _dragPreviewColumns.Insert(Math.Clamp(target, 0, _dragPreviewColumns.Count), key);
            orderChanged = true;
        }

        if (orderChanged)
        {
            _activeLayout = null;
            ApplyHeaderPreviewOffsets(key, baseLayout);
        }

        UpdateDragColumnOffset(key, baseLayout, delta);
        InvalidateSurface();
    }

    private void UpdateDragColumnOffset(ProcessColumnKey key, ProcessTableColumnsLayout baseLayout, double delta)
    {
        double originalX = 0d;
        for (int i = 0; i < baseLayout.Columns.Length; i++)
        {
            if (baseLayout.Columns[i] == key)
            {
                break;
            }

            originalX += i < baseLayout.Widths.Length ? baseLayout.Widths[i] : 0d;
        }

        ProcessTableColumnsLayout previewLayout = GetActiveLayout(CurrentViewportWidth());
        double previewX = 0d;
        for (int i = 0; i < previewLayout.Columns.Length; i++)
        {
            if (previewLayout.Columns[i] == key)
            {
                break;
            }

            previewX += i < previewLayout.Widths.Length ? previewLayout.Widths[i] : 0d;
        }

        DragColumnOffsetX = originalX + delta - previewX;
    }

    private void ApplyHeaderPreviewOffsets(ProcessColumnKey draggedKey, ProcessTableColumnsLayout baseLayout, bool animate = true)
    {
        if (_dragPreviewColumns is null || _dragPreviewColumns.Count != Columns.Count)
        {
            return;
        }

        var widthByKey = new Dictionary<ProcessColumnKey, double>(Columns.Count);
        for (int i = 0; i < Columns.Count && i < baseLayout.Widths.Length; i++)
        {
            widthByKey[Columns[i]] = baseLayout.Widths[i];
        }

        double originalCursor = 0d;
        double previewCursor = 0d;
        var original = new Dictionary<ProcessColumnKey, double>(Columns.Count);
        var preview = new Dictionary<ProcessColumnKey, double>(_dragPreviewColumns.Count);
        for (int i = 0; i < Columns.Count; i++)
        {
            ProcessColumnKey column = Columns[i];
            original[column] = originalCursor;
            originalCursor += widthByKey.TryGetValue(column, out double w) ? w : 0d;
        }

        for (int i = 0; i < _dragPreviewColumns.Count; i++)
        {
            ProcessColumnKey column = _dragPreviewColumns[i];
            preview[column] = previewCursor;
            previewCursor += widthByKey.TryGetValue(column, out double w) ? w : 0d;
        }

        for (int i = 0; i < Columns.Count; i++)
        {
            ProcessColumnKey column = Columns[i];
            if (column == draggedKey)
            {
                continue;
            }

            double offset = preview.TryGetValue(column, out double nextX) && original.TryGetValue(column, out double currentX)
                ? nextX - currentX
                : 0d;
            if (HeaderCell(column) is { } cell)
            {
                bool allowAnimate = animate && Model?.Settings.Appearance.ReduceMotion != true;
                cell.SetStyleOverride("transition", allowAnimate ? null : "none");
                cell.SetStyleOverride(
                    "transform",
                    Math.Abs(offset) < 0.5
                        ? null
                        : string.Create(CultureInfo.InvariantCulture, $"translateX({offset:0.##}px)"));
            }
        }
    }

    private Dictionary<ProcessColumnKey, double> CaptureHeaderLefts()
    {
        var lefts = new Dictionary<ProcessColumnKey, double>(Columns.Count);
        for (int i = 0; i < Columns.Count; i++)
        {
            ProcessColumnKey key = Columns[i];
            if (HeaderCell(key) is { IsAttached: true } cell)
            {
                lefts[key] = cell.GetBoundingClientRect().Left;
            }
        }

        return lefts;
    }

    private void PlayHeaderSettle(Dictionary<ProcessColumnKey, double> oldLefts)
    {
        if (!IsMounted)
        {
            return;
        }

        var pending = new List<Element>(Columns.Count);
        foreach (ProcessColumnKey key in Columns)
        {
            if (!oldLefts.TryGetValue(key, out double oldLeft) || HeaderCell(key) is not { IsAttached: true } cell)
            {
                continue;
            }

            double dx = oldLeft - cell.GetBoundingClientRect().Left;
            if (Math.Abs(dx) < 0.5)
            {
                continue;
            }

            cell.SetStyleOverride("transition", "none");
            cell.SetStyleOverride("transform", string.Create(CultureInfo.InvariantCulture, $"translateX({dx:0.##}px)"));
            pending.Add(cell);
        }

        if (pending.Count == 0)
        {
            return;
        }

        Root?.RequestAfterLayout(() =>
        {
            if (!IsMounted)
            {
                return;
            }

            foreach (Element cell in pending)
            {
                cell.SetStyleOverride("transition", null);
                cell.SetStyleOverride("transform", null);
            }
        });
    }

    private void EndColumnDrag(ProcessColumnKey key, PointerEvent e, bool cancel)
    {
        if (_dragColumnKey != key || _dragPointerId != e.PointerId)
        {
            return;
        }

        _dragCaptureTarget?.ReleasePointerCapture(e.PointerId);
        _dragCaptureTarget = null;
        ReleaseColumnDragInteraction();
        bool wasActive = _columnDragActive;
        int target = _dragTargetIndex;
        Dictionary<ProcessColumnKey, double>? oldLefts = wasActive ? CaptureHeaderLefts() : null;
        ClearColumnDragVisuals();
        _dragColumnKey = null;
        _dragPointerId = 0;
        _dragLastDelta = 0;
        _columnDragActive = false;
        _dragTargetIndex = -1;
        if (!cancel && !wasActive)
        {
            // Click on the column header (no horizontal drag): sort explicitly so click sorting
            // does not depend on pointer-capture click synthesis.
            _suppressHeaderClick = true;
            Root?.RequestAfterLayout(() => _suppressHeaderClick = false);
            Model?.ToggleSort(key);
        }
        else if (wasActive)
        {
            _suppressHeaderClick = true;
            Root?.RequestAfterLayout(() => _suppressHeaderClick = false);
            if (!cancel && target >= 0)
            {
                Model?.MoveColumnTo(key, target);
            }
        }

        if (oldLefts is not null && Model?.Settings.Appearance.ReduceMotion != true)
        {
            Root?.RequestAfterLayout(() => PlayHeaderSettle(oldLefts));
        }
    }

    private void CancelColumnDrag()
    {
        ReleaseColumnDragInteraction();
        Dictionary<ProcessColumnKey, double>? oldLefts = _columnDragActive ? CaptureHeaderLefts() : null;
        ClearColumnDragVisuals();
        _dragColumnKey = null;
        _dragPointerId = 0;
        _dragLastDelta = 0;
        _dragCaptureTarget = null;
        _columnDragActive = false;
        _dragTargetIndex = -1;
        _suppressHeaderClick = true;
        Root?.RequestAfterLayout(() => _suppressHeaderClick = false);
        ApplyLayoutOverride(CurrentViewportWidth());
        if (oldLefts is not null && Model?.Settings.Appearance.ReduceMotion != true)
        {
            Root?.RequestAfterLayout(() => PlayHeaderSettle(oldLefts));
        }
    }

    private void ClearColumnDragVisuals()
    {
        for (int i = 0; i < _ghostRefs.Length; i++)
        {
            _ghostRefs[i].Current?.SetStyleOverride("display", "none");
        }

        for (int i = 0; i < _headCellRefs.Length; i++)
        {
            if (_headCellRefs[i].Current is { } cell)
            {
                cell.ClearVisualOverride();
                cell.SetStyleOverride("transform", null);
                cell.SetStyleOverride("z-index", null);
                cell.SetStyleOverride("background", null);
                cell.SetStyleOverride("box-shadow", null);
                cell.SetStyleOverride("transition", null);
                cell.SetStyleOverride("cursor", null);
            }
        }

        _insertRef.Current?.SetStyleOverride("display", "none");
        DragColumnOffsetX = 0d;
        if (_dragPreviewColumns is not null)
        {
            _dragPreviewColumns = null;
            _activeLayout = null;
            _headerLayout = null;
            _rootRef.Current?.SetStyleOverride("--wt-cols", null);
            _rootRef.Current?.SetStyleOverride("--wt-minw", null);
        }

        InvalidateSurface();
    }

    private void OnHeaderKeyDown(ProcessColumnKey key, KeyEvent e)
    {
        if (Model is null)
        {
            return;
        }

        if (e.Key is "Enter" or " " or "Space")
        {
            Model.ToggleSort(key);
            e.PreventDefault();
            return;
        }

        bool altShift = (e.Modifiers & KeyModifiers.Alt) != 0 && (e.Modifiers & KeyModifiers.Shift) != 0;
        if (!altShift)
        {
            return;
        }

        if (e.Key == "ArrowLeft")
        {
            Model.MoveColumn(key, -1);
            e.PreventDefault();
        }
        else if (e.Key == "ArrowRight")
        {
            Model.MoveColumn(key, 1);
            e.PreventDefault();
        }
    }

    private void OnResizePointerDown(ProcessColumnKey key, PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || Model is null)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        HideHeaderTip();
        HideHoverCard(immediate: true);

        long now = Environment.TickCount64;
        if (_lastBoundaryKey == key && now - _lastBoundaryTime <= 400)
        {
            _lastBoundaryKey = null;
            Model.AutoFitColumn(key);
            return;
        }

        _lastBoundaryKey = key;
        _lastBoundaryTime = now;

        ProcessTableColumnsLayout layout = GetActiveLayout(CurrentViewportWidth());
        int index = IndexOfColumn(ActiveColumns, key);
        double currentWidth = index >= 0 && index < layout.Widths.Length ? layout.Widths[index] : WidthFor(key);
        _resizeKey = key;
        _resizeStartX = e.Position.X;
        _resizeStartWidth = currentWidth;
        _resizeOriginalWidth = currentWidth;
        _resizeRequestId = e.PointerId;
        _resizePreviewKey = key;
        _resizePreviewWidth = currentWidth;
        _resizeMoved = false;
        _resizeInteractionToken = ResizeInteraction.Begin(CancelActiveResizeDrag);
        _resizeCaptureTarget = e.Target ?? e.CurrentTarget;
        e.CurrentTarget?.Focus();
        _resizeCaptureTarget?.SetPointerCapture(e.PointerId);
        UpdateResizeGuide(key, currentWidth);
    }

    private void OnResizePointerMove(ProcessColumnKey key, PointerEvent e)
    {
        if (Model is null || _resizeKey != key || _resizeRequestId != e.PointerId)
        {
            return;
        }

        e.PreventDefault();
        e.StopPropagation();
        double delta = e.Position.X - _resizeStartX;
        double requested = ProcessColumnLayout.ClampWidth(key, _resizeStartWidth + delta);
        _resizePreviewKey = key;
        _resizePreviewWidth = requested;
        _resizeMoved = true;
        _activeLayout = null;
        _headerLayout = null;
        double viewportWidth = CurrentViewportWidth();
        ProcessTableColumnsLayout layout = GetActiveLayout(viewportWidth);
        ApplyLayoutOverride(viewportWidth);
        int index = IndexOfColumn(ActiveColumns, key);
        double effective = index >= 0 && index < layout.Widths.Length ? layout.Widths[index] : requested;
        UpdateResizeGuide(key, effective);
    }

    private void OnResizePointerUp(ProcessColumnKey key, PointerEvent e)
    {
        if (_resizeKey != key)
        {
            return;
        }

        _resizeCaptureTarget?.ReleasePointerCapture(e.PointerId);
        _resizeCaptureTarget = null;
        ReleaseResizeInteraction();
        double viewportWidth = CurrentViewportWidth();
        ProcessTableColumnsLayout layout = GetActiveLayout(viewportWidth);
        int index = IndexOfColumn(ActiveColumns, key);
        double effective = index >= 0 && index < layout.Widths.Length ? layout.Widths[index] : _resizePreviewWidth;
        bool moved = _resizeMoved;
        if (moved)
        {
            _lastBoundaryKey = null;
        }

        _resizeKey = null;
        _resizeRequestId = 0;
        _resizePreviewKey = null;
        _resizePreviewWidth = 0;
        _resizeMoved = false;
        HideResizeGuide();
        _rootRef.Current?.SetStyleOverride("--wt-cols", null);
        _rootRef.Current?.SetStyleOverride("--wt-minw", null);
        _activeLayout = null;
        _headerLayout = null;
        if (Model is null || !moved)
        {
            InvalidateSurface();
            return;
        }

        // Persist every non-name column's effective width so the fit-to-width layout is stable
        // (otherwise repeated proportional shrinking would erode the dragged column on rebuild).
        var widths = new Dictionary<ProcessColumnKey, double>();
        for (int i = 0; i < layout.Columns.Length && i < layout.Widths.Length; i++)
        {
            widths[layout.Columns[i]] = layout.Widths[i];
        }

        _ = effective;
        Model.ApplyColumnWidths(widths);

        InvalidateSurface();
    }

    private void OnResizePointerCancel(ProcessColumnKey key) => CancelResize(key);

    private void CancelActiveResizeDrag()
    {
        if (_resizeKey is { } key)
        {
            CancelResize(key);
        }
    }

    private void ReleaseResizeInteraction()
    {
        if (_resizeInteractionToken is { } token)
        {
            ResizeInteraction.End(token);
            _resizeInteractionToken = null;
        }
    }

    private void ReleaseColumnDragInteraction()
    {
        if (_columnDragInteractionToken is { } token)
        {
            ResizeInteraction.End(token);
            _columnDragInteractionToken = null;
        }
    }

    private void CancelResize(ProcessColumnKey key)
    {
        if (_resizeKey != key)
        {
            return;
        }

        ReleaseResizeInteraction();
        _resizeCaptureTarget?.ReleasePointerCapture(_resizeRequestId);
        _resizeCaptureTarget = null;
        _lastBoundaryKey = null;
        _resizeKey = null;
        _resizeRequestId = 0;
        _resizePreviewKey = null;
        _resizePreviewWidth = 0;
        _resizeMoved = false;
        HideResizeGuide();
        _rootRef.Current?.SetStyleOverride("--wt-cols", null);
        _rootRef.Current?.SetStyleOverride("--wt-minw", null);
        _activeLayout = null;
        _headerLayout = null;
        UpdateResizerAria(key, WidthFor(key));
        ApplyLayoutOverride(CurrentViewportWidth());
    }

    private static int IndexOfColumn(IReadOnlyList<ProcessColumnKey> columns, ProcessColumnKey key)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i] == key)
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateResizerAria(ProcessColumnKey key, double width)
    {
        if (_resizerRefs[(int)key].Current is not { } resizer)
        {
            return;
        }

        string widthText = Math.Max(0d, Math.Round(width)).ToString("0", CultureInfo.InvariantCulture);
        resizer.SetAttributeOverride("aria-valuenow", widthText);
        resizer.SetAttributeOverride(
            "aria-label",
            Loc.T(string.Create(CultureInfo.InvariantCulture, $"调整{ProcessColumnLayout.ShortTitle(key)}列宽，当前 {width:0} 像素")));
    }

    private double WidthFor(ProcessColumnKey key) => Widths.TryGetValue(key, out double custom)
        ? custom
        : ProcessColumnLayout.DefaultWidth(key);

    private void UpdateResizeGuide(ProcessColumnKey key, double width)
    {
        UpdateResizerAria(key, width);
        if (_resizeGuideRef.Current is not { } guide)
        {
            return;
        }

        ProcessTableColumnsLayout layout = GetActiveLayout(CurrentViewportWidth());
        double x = 0;
        for (int i = 0; i < layout.Columns.Length; i++)
        {
            if (layout.Columns[i] == key)
            {
                x += width;
                break;
            }

            x += i < layout.Widths.Length ? layout.Widths[i] : 0d;
        }

        guide.SetStyleOverride("left", x.ToString("0.#", CultureInfo.InvariantCulture) + "px");
        guide.SetStyleOverride("display", "block");
    }

    private void HideResizeGuide() => _resizeGuideRef.Current?.SetStyleOverride("display", "none");

    private void OnResizeKeyDown(ProcessColumnKey key, KeyEvent e)
    {
        if (Model is null)
        {
            return;
        }

        double current = Widths.TryGetValue(key, out double custom) ? custom : ProcessColumnLayout.DefaultWidth(key);
        switch (e.Key)
        {
            case "ArrowLeft":
                Model.SetColumnWidth(key, current - ProcessColumnLayout.KeyboardResizeStep((e.Modifiers & KeyModifiers.Shift) != 0));
                e.PreventDefault();
                break;
            case "ArrowRight":
                Model.SetColumnWidth(key, current + ProcessColumnLayout.KeyboardResizeStep((e.Modifiers & KeyModifiers.Shift) != 0));
                e.PreventDefault();
                break;
            case "Home":
            case "Enter":
            case " ":
            case "Space":
                Model.ResetColumnWidth(key);
                e.PreventDefault();
                break;
        }
    }
}
