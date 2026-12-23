using AwAUI.UI;

namespace WinTask.UI;

/// <summary>Processes toolbar isolated from snapshot ticks; rebuilds only when UI/diagnosis state changes.</summary>
internal sealed class ProcessToolbarView : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? SearchRef { get; set; }

    protected override Node Build()
    {
        AppModel? model = Model;
        if (model is null)
        {
            return new Fragment();
        }

        Loc.Use(model.Settings.Language.Preference);
        return Loc.Apply(ProcessPage.BuildToolbar(model, model.Ui.Value, SearchRef));
    }
}
