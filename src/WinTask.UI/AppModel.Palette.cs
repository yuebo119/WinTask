using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.UI;

public sealed partial class AppModel
{
    private int _paletteHistoryWarm;
    private int _paletteRulesWarm;

    public void OpenPalette()
    {
        Ui.Update(s => s with
        {
            PaletteOpen = true,
            PaletteQuery = string.Empty,
            PaletteIndex = 0,
            PaletteScope = PaletteScope.All,
            PaletteFocusRevision = s.PaletteFocusRevision + 1,
            ContextMenu = null,
            AppMenuOpen = false,
            ClassicMenu = null,
        });
        WarmPaletteSources();
    }

    public void ClosePalette() => Ui.Update(s => s with
    {
        PaletteOpen = false,
        PaletteQuery = string.Empty,
        PaletteIndex = 0,
        PaletteScope = PaletteScope.All,
    });

    public void SetPaletteQuery(string query) => UpdateUi(s => s with
    {
        PaletteQuery = query ?? string.Empty,
        PaletteIndex = 0,
    });

    public void ClearPaletteQuery() => UpdateUi(s => s with
    {
        PaletteQuery = string.Empty,
        PaletteIndex = 0,
        PaletteFocusRevision = s.PaletteFocusRevision + 1,
    });

    public void SetPaletteScope(PaletteScope scope) => UpdateUi(s => s with
    {
        PaletteScope = scope,
        PaletteIndex = 0,
        PaletteFocusRevision = s.PaletteFocusRevision + 1,
    });

    public void CyclePaletteScope(int delta) => UpdateUi(s => s with
    {
        PaletteScope = PaletteSearch.NextScope(s.PaletteScope, delta),
        PaletteIndex = 0,
        PaletteFocusRevision = s.PaletteFocusRevision + 1,
    });

    public void MovePaletteSelection(int delta, int itemCount)
    {
        Ui.Update(s =>
        {
            if (itemCount <= 0)
            {
                return s with { PaletteIndex = 0 };
            }

            int current = Math.Clamp(s.PaletteIndex, 0, itemCount - 1);
            int next = (current + delta) % itemCount;
            if (next < 0)
            {
                next += itemCount;
            }

            return s with { PaletteIndex = next };
        });
    }

    /// <summary>
    /// Lazily warms every searchable source in the background when the palette opens. Sources keep
    /// their own TTL/in-flight guards; failures leave existing data untouched and UI never blocks.
    /// </summary>
    private void WarmPaletteSources()
    {
        long now = Environment.TickCount64;
        if (Runtime.Services is not null
            && !ServicesLoading.Value
            && (Services.Value.Count == 0 || now - Volatile.Read(ref _lastServicesRefreshMs) >= 10_000))
        {
            _ = LoadServicesAsync();
        }

        if (Runtime.Startup is not null && !StartupLoading.Value && StartupItems.Value.Count == 0)
        {
            _ = LoadStartupAsync();
        }

        if (Runtime.Connections is not null
            && !ConnectionsLoading.Value
            && (Connections.Value.Count == 0 || now - Volatile.Read(ref _lastConnectionsRefreshMs) >= 2_000))
        {
            _ = LoadConnectionsAsync();
        }

        if (Runtime.History is not null && Interlocked.Exchange(ref _paletteHistoryWarm, 1) == 0)
        {
            _ = LoadHistoryAsync();
        }

        if (Runtime.Rules is not null && Interlocked.Exchange(ref _paletteRulesWarm, 1) == 0)
        {
            _ = WarmPaletteRulesAsync();
        }

        _ = LoadDiagnosisAsync();
        _ = EnsureHardwareAsync(forceRefresh: false);
    }

    private async Task WarmPaletteRulesAsync()
    {
        try
        {
            if (Runtime.Rules is not null)
            {
                await Runtime.Rules.LoadAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Rules stay best-effort for search; existing loaded rules remain searchable.
        }

        UpdateUi(s => s with { PaletteDataRevision = s.PaletteDataRevision + 1 });
    }
}
