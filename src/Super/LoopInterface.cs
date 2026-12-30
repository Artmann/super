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
    private readonly GameCapture _capture = services.GetRequiredService<GameCapture>();
    private readonly ReloadOverlay _reloadLine = new();

    // The game's interface and the reload line as last given and what they're shown in while nothing else goes over
    // them, kept so a game that gives the same one again makes no garbage.
    private (UiView? Game, UiView? Reloads) _alone;
    private UiView? _shownAlone;

    /// <summary>Whether the interface shows what bakes in the background, over the game's own. Only play does.</summary>
    public bool ShowsBakes { get; set; }

    /// <summary>How the background bake is getting on, as the renderer last said, or null when nothing bakes.</summary>
    public Rendition.BakeProgress? BakeProgress { get; set; }

    /// <summary>Whether the game has the newest code, shaders and content, which a line over the interface says.</summary>
    public ReloadStatus Reloads { get; } = services.GetRequiredService<ReloadStatus>();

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
    /// Lays out only the error that stopped the game, without any of the game's code, and the line that says whether
    /// the fix for it is in.
    /// </summary>
    public void LayOutStopped(UiTree ui, int width, int height, double now) =>
        ui.Update(BakeOverlay.Over(StoppedPanel.For(halts.Stopped!), null, reloads: ReloadLine()), width, height, now);

    /// <summary>The line about reloads, which belongs to whoever writes the game and so stays out of its pictures.</summary>
    private UiView? ReloadLine() => _reloadLine.For(_capture.WantsFrame ? null : Reloads.Line, halts.Stopped is not null);

    /// <summary>
    /// While stopped by Update, the world is still drawn, with the error in place of the game's interface. In play, the
    /// line saying what bakes in the background goes over either, and so do the engine's stats panel and the line about
    /// reloads while they show.
    /// </summary>
    private UiView? Interface()
    {
        var ui = halts.Stopped is { } error ? StoppedPanel.For(error) : looped.Ui;
        var reloads = ReloadLine();
        if (!ShowsBakes && !_stats.Shown && reloads is null)
        {
            return ui;
        }

        var progress = ShowsBakes ? BakeProgress : null;
        if (_stats.Shown || progress is not null)
        {
            return BakeOverlay.Over(ui, progress, _stats.Shown ? StatsOverlay.Panel(_stats.Latest, _gpu.Info) : null, reloads);
        }

        return Alone(ui, reloads);
    }

    /// <summary>The game's interface with nothing but the line about reloads over it, the same view while both are.</summary>
    private UiView? Alone(UiView? ui, UiView? reloads)
    {
        if (!ReferenceEquals(ui, _alone.Game) || !ReferenceEquals(reloads, _alone.Reloads))
        {
            _alone = (ui, reloads);
            _shownAlone = BakeOverlay.Over(ui, null, reloads: reloads);
        }

        return _shownAlone;
    }
}
