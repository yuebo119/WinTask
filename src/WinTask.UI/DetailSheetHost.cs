using System;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Lazily mounts the active page's detail sheet and drives its right-edge slide in/out transition.</summary>
internal sealed class DetailSheetHost : Component
{
    private const int EnterAnimationMs = 260;
    private const int LeaveAnimationMs = 220;
    private string? _openKey;
    private AppPage? _openPage;
    private Node? _lastDetail;
    private Node? _leavingDetail;
    private AppPage? _leavingPage;
    private IDisposable? _enterTimer;
    private IDisposable? _leaveTimer;
    private bool _entering;
    private int _leaveVersion;

    public AppModel? Model { get; set; }

    public bool AllowMotion { get; set; }

    protected override Node Build()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Fragment();
        }

        Loc.Use(model.Settings.Language.Preference);
        UiState ui = model.Ui.Value;
        // Live numbers update through bound text nodes; only structural/identity changes rebuild the sheet.
        _ = model.DetailStructureRevision.Value;
        string? openKey = ui.Page switch
        {
            AppPage.Processes when ui.DetailOpen && ui.DetailKey is { } key => "process:" + key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AppPage.Services when ui.ServiceDetailName is not null => "service:" + ui.ServiceDetailName,
            AppPage.Startup when ui.StartupDetailId is not null => "startup:" + ui.StartupDetailId,
            AppPage.Connections when ui.ConnectionDetailId is not null => "connection:" + ui.ConnectionDetailId,
            _ => null,
        };
        if (openKey is not null)
        {
            bool wasOpen = _openKey is not null && _openPage == ui.Page;
            bool changed = !wasOpen || !string.Equals(_openKey, openKey, StringComparison.Ordinal);
            if (changed)
            {
                CancelLeave();
                CancelEnter();
                _leavingDetail = null;
                _leavingPage = null;
                _openKey = openKey;
                _openPage = ui.Page;
                _entering = AllowMotion && !wasOpen;
                if (_entering)
                {
                    ScheduleEnterCleanup(openKey);
                }
            }

            Node? detail = ui.Page switch
            {
                AppPage.Processes when ui.DetailOpen => ProcessPage.BuildDetailSheet(model, ui, model.Snapshot.Peek(), model.DetailLiveRevision),
                AppPage.Services => ServicesPage.BuildDetailSheet(model, ui, model.Services.Value),
                AppPage.Startup => StartupPage.BuildDetailSheet(model, ui, model.StartupItems.Value),
                AppPage.Connections => ConnectionsPage.BuildDetailSheet(model, ui, model.Connections.Value),
                _ => null,
            };
            if (detail is DetailSheetPanel panel)
            {
                panel.Leaving = false;
                panel.Animated = AllowMotion && _entering;
            }

            _lastDetail = detail;
            if (detail is null)
            {
                return new Fragment();
            }

            var openChildren = new NodeList(1);
            openChildren.Add(Loc.Apply(detail));
            return new Fragment(openChildren);
        }

        if (_openKey is not null)
        {
            bool samePage = _openPage == ui.Page;
            CancelEnter();
            _entering = false;
            _openKey = null;
            _openPage = null;
            if (AllowMotion && samePage && _lastDetail is DetailSheetPanel last)
            {
                var leaving = new DetailSheetPanel
                {
                    Model = last.Model,
                    AriaLabel = last.AriaLabel,
                    Header = last.Header,
                    Actions = last.Actions,
                    Body = last.Body,
                    Leaving = true,
                };
                _lastDetail = null;
                _leavingDetail = leaving;
                _leavingPage = ui.Page;
                ScheduleLeaveCleanup();
                var leavingChildren = new NodeList(1);
                leavingChildren.Add(Loc.Apply(leaving));
                return new Fragment(leavingChildren);
            }

            CancelLeave();
            _leavingDetail = null;
            _leavingPage = null;
            _lastDetail = null;
            return new Fragment();
        }

        if (_leavingDetail is not null)
        {
            if (_leavingPage is { } leavingPage && leavingPage != ui.Page)
            {
                CancelLeave();
                _leavingDetail = null;
                _leavingPage = null;
                return new Fragment();
            }

            var leavingChildren = new NodeList(1);
            leavingChildren.Add(Loc.Apply(_leavingDetail));
            return new Fragment(leavingChildren);
        }

        return new Fragment();
    }

    protected override void OnUnmount()
    {
        CancelEnter();
        CancelLeave();
        base.OnUnmount();
    }

    private void ScheduleEnterCleanup(string openKey)
    {
        _enterTimer?.Dispose();
        _enterTimer = null;
        if (Root?.Clock is not { } clock)
        {
            return;
        }

        _enterTimer = clock.Schedule(TimeSpan.FromMilliseconds(EnterAnimationMs + 40), () =>
        {
            _enterTimer = null;
            if (string.Equals(_openKey, openKey, StringComparison.Ordinal) && _entering)
            {
                _entering = false;
                Invalidate();
            }
        });
    }

    private void ScheduleLeaveCleanup()
    {
        CancelLeave();
        if (Root?.Clock is not { } clock)
        {
            _leavingDetail = null;
            _leavingPage = null;
            return;
        }

        int version = _leaveVersion;
        _leaveTimer = clock.Schedule(TimeSpan.FromMilliseconds(LeaveAnimationMs + 20), () =>
        {
            _leaveTimer = null;
            if (version != _leaveVersion)
            {
                return;
            }

            _leavingDetail = null;
            _leavingPage = null;
            Invalidate();
        });
    }

    private void CancelEnter()
    {
        _enterTimer?.Dispose();
        _enterTimer = null;
    }

    private void CancelLeave()
    {
        _leaveVersion++;
        _leaveTimer?.Dispose();
        _leaveTimer = null;
    }
}
