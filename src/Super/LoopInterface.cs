using Microsoft.Extensions.DependencyInjection;
using Super.Ui;

namespace Super;

/// <summary>
/// Brings the interface up to date for a frame, or for a tick whose frame isn't drawn: the game's own, with what the
/// engine shows over it.
/// </summary>
internal sealed class LoopInterface(IServiceProvider services, IGame looped, UiPointer pointer, LoopHalts halts)
{
    private readonly GameStats _stats = services.GetRequiredService<GameStats>();
    private readonly Gpu _gpu = services.GetRequiredService<Gpu>();

    // The game's interface as last given and what it's shown in while nothing goes over it, kept so a game that gives
    // the same one again makes no garbage.
    private UiView? _alone;
    private UiView? _shownAlone;

    /// <summary>Whether the interface shows what bakes in the background, over the game's own. Only play does.</summary>
    public bool ShowsBakes { get; set; }

    /// <summary>How the background bake is getting on, as the renderer last said, or null when nothing bakes.</summary>
    public Rendition.BakeProgress? BakeProgress { get; set; }

    /// <summary>What tells whether the interface looks different, while something watches.</summary>
    public UiChanges Changes { get; } = new();

    /// <summary>Lays the interface out at a time, with what the pointer changes in it and the overlays above it.</summary>
    public void LayOut(UiTree ui, int width, int height, double now)
    {
        ui.Update(Interface(), width, height, now);
        if (pointer.Refresh())
        {
            ui.Update(Interface(), width, height, now);
        }

        pointer.ShowOverlays();
        Changes.Look(ui);
    }

    /// <summary>
    /// While stopped by Update, the world is still drawn, with the error in place of the game's interface. In play, the
    /// line saying what bakes in the background goes over either, and so does the engine's stats panel while it shows.
    /// </summary>
    private UiView? Interface()
    {
        var ui = halts.Stopped is { } error ? StoppedPanel.For(error) : looped.Ui;
        if (!ShowsBakes && !_stats.Shown)
        {
            return ui;
        }

        var progress = ShowsBakes ? BakeProgress : null;
        if (_stats.Shown || progress is not null)
        {
            return BakeOverlay.Over(ui, progress, _stats.Shown ? StatsOverlay.Panel(_stats.Latest, _gpu.Info) : null);
        }

        if (!ReferenceEquals(ui, _alone))
        {
            _alone = ui;
            _shownAlone = BakeOverlay.Over(ui, null);
        }

        return _shownAlone;
    }
}
