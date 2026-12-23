using AwAUI.UI;

namespace WinTask.UI;

/// <summary>Status bar isolated from the shell tree so snapshot ticks only update the bar, not the chrome.</summary>
internal sealed class StatusBarView : Component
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
        return Loc.Apply(ShellPage.BuildStatusBar(model, model.Ui.Value, model.Snapshot.Value));
    }
}
