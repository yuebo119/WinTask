using System;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Lazily mounts the active page's detail sheet so closed-detail state does not observe snapshots.</summary>
internal sealed class DetailSheetHost : Component
{
    private string? _openKey;
    private long _animateUntil;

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
        string? openKey = ui.Page switch
        {
            AppPage.Processes when ui.DetailOpen && ui.DetailKey is { } key => "process:" + key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AppPage.Services when ui.ServiceDetailName is not null => "service:" + ui.ServiceDetailName,
            AppPage.Startup when ui.StartupDetailId is not null => "startup:" + ui.StartupDetailId,
            AppPage.Connections when ui.ConnectionDetailId is not null => "connection:" + ui.ConnectionDetailId,
            _ => null,
        };
        if (!string.Equals(_openKey, openKey, StringComparison.Ordinal))
        {
            _openKey = openKey;
            _animateUntil = openKey is null ? 0 : Environment.TickCount64 + 240;
        }

        var children = new NodeList();
        Node? detail = ui.Page switch
        {
            AppPage.Processes when ui.DetailOpen => ProcessPage.BuildDetailSheet(model, ui, model.Snapshot.Value),
            AppPage.Services when ui.ServiceDetailName is not null => ServicesPage.BuildDetailSheet(model, ui, model.Services.Value),
            AppPage.Startup when ui.StartupDetailId is not null => StartupPage.BuildDetailSheet(model, ui, model.StartupItems.Value),
            AppPage.Connections when ui.ConnectionDetailId is not null => ConnectionsPage.BuildDetailSheet(model, ui, model.Connections.Value),
            _ => null,
        };
        if (detail is not null)
        {
            if (detail is DetailSheetPanel panel)
            {
                panel.Animated = AllowMotion && _animateUntil > Environment.TickCount64;
            }

            children.Add(Loc.Apply(detail));
        }

        return new Fragment(children);
    }
}
