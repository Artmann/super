using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>
/// Whether the engine's own part of the picture moves, apart from what the game's Draw describes, for a window that draws
/// only for a reason. See <see cref="GraphicsScreen.DrawOnDemand"/>.
/// </summary>
internal sealed class EngineMotion(IServiceProvider services)
{
    private readonly Director _director = services.GetRequiredService<Director>();
    private readonly Transitions _transitions = services.GetRequiredService<Transitions>();
    private readonly SplitScreen _split = services.GetRequiredService<SplitScreen>();
    private readonly ArtStyle _style = services.GetRequiredService<ArtStyle>();
    private readonly DebugDraw _debug = services.GetRequiredService<DebugDraw>();
    private readonly Scenes _scenes = services.GetRequiredService<Scenes>();
    private readonly Content _content = services.GetRequiredService<Content>();
    private Standing _last;

    /// <summary>What shows for as long as it stays the same: the open scene and the split screen.</summary>
    private readonly record struct Standing(Scene? Scene, bool Split, float Progress, Camera Camera, SplitOptions Options);

    /// <summary>
    /// Whether something moves now or changed since the last call: a cutscene, a transition, a look easing in, the split
    /// screen, a new scene, debug shapes, an inner game that isn't hidden, or a <see cref="View.Animate"/> in the last
    /// frame, <paramref name="view"/>.
    /// </summary>
    public bool TakeMoved(View view)
    {
        var now = new Standing(_scenes.Current, _split.IsOpen, _split.Progress, _split.Camera, _split.Options);
        bool changed = now != _last;
        _last = now;
        return changed || view.Eases || _director.IsPlaying || _transitions.WantsFrame || _style.WantsFrame || _debug.HasShapes || ShowsInnerGame();
    }

    // What an inner game shows can't be told from here, so the outer game hides it to rest: its picture stays.
    private bool ShowsInnerGame()
    {
        // By index, since walking the list through its interface makes garbage on every pass.
        var games = _content.Store.Inner;
        for (int i = 0; i < games.Count; i++)
        {
            if (!games[i].Hidden)
            {
                return true;
            }
        }

        return false;
    }
}
