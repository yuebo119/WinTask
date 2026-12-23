using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>Lazily mounts the active page's detail sheet so closed-detail state does not observe snapshots.</summary>
internal sealed class DetailSheetHost : Component
{
    public AppModel? Model { get; set; }

    protected override Node Build()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Fragment();
        }

        Loc.Use(model.Settings.Language.Preference);
        UiState ui = model.Ui.Value;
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
            children.Add(Loc.Apply(detail));
        }

        if (ui.HardwareSheetOpen && PerformancePage.BuildHardwareSheet(model, ui, model.Hardware.Peek(), model.HardwareLoading.Peek()) is { } hardware)
        {
            children.Add(Loc.Apply(hardware));
        }

        return new Fragment(children);
    }
}
