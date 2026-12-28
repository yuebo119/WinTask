using AwAUI.UI;

namespace WinTask.UI;

/// <summary>
/// Independent command-palette host. Reads snapshot and supporting data states itself so a
/// snapshot publish refreshes only the palette subtree instead of rebuilding the whole shell.
/// </summary>
internal sealed class PaletteOverlay : Component
{
    public AppModel? Model { get; set; }

    public Ref<Element>? InputRef { get; set; }

    public bool AnimateIn { get; set; }

    internal int BuildCount { get; private set; }

    protected override Node Build()
    {
        BuildCount++;
        AppModel? model = Model;
        if (model is null)
        {
            return new Div();
        }

        Loc.Use(model.Settings.Language.Preference);
        UiState ui = model.Ui.Value;
        SnapshotView snapshot = model.Snapshot.Value;
        return Loc.Apply(Overlays.BuildPalette(model, ui, snapshot, InputRef, AnimateIn));
    }
}
