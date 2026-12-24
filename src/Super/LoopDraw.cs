using Microsoft.Extensions.DependencyInjection;
using Super.Ui;

namespace Super;

/// <summary>
/// What one frame does, in order: the world, the game's Draw, the camera, transitions and draw hooks, the audio, then the
/// interface. Takes the services the host already made, so it makes none of its own.
/// </summary>
internal sealed class LoopDraw
{
    private readonly IGame _looped;
    private readonly GameTime _time;
    private readonly UiPointer _pointer;
    private readonly LoopHalts _halts;
    private readonly Director _director;
    private readonly Transitions _transitions;
    private readonly Audio _audio;
    private readonly GameStats _stats;
    private readonly IDrawHook[] _hooks;
    private readonly StateChanges _changes;
    private readonly World _world;
    private readonly DebugDraw _debug;
    private readonly SoundSync? _sounds;

    public LoopDraw(IServiceProvider services, IGame looped, GameTime time, UiPointer pointer, LoopHalts halts)
    {
        _looped = looped;
        _time = time;
        _pointer = pointer;
        _halts = halts;
        _director = services.GetRequiredService<Director>();
        _transitions = services.GetRequiredService<Transitions>();
        _audio = services.GetRequiredService<Audio>();
        _stats = services.GetRequiredService<GameStats>();
        _hooks = services.GetServices<IDrawHook>().ToArray();
        _changes = services.GetRequiredService<StateChanges>();
        _world = services.GetRequiredService<World>();
        _debug = services.GetRequiredService<DebugDraw>();
        _sounds = _hooks.OfType<SoundSync>().FirstOrDefault();
        Interface = new LoopInterface(services, looped, pointer, halts);
        Motion = new EngineMotion(services);
    }

    /// <summary>Whether the engine's own part of the picture moves, for a window that draws only for a reason.</summary>
    public EngineMotion Motion { get; }

    /// <summary>What brings the interface up to date, with what the engine shows over the game's own.</summary>
    public LoopInterface Interface { get; }

    /// <summary>
    /// Draws one frame into <paramref name="view"/>, with the interface laid out in <paramref name="ui"/>. When the game
    /// keeps running after errors, one in Draw or Ui stops it, and from then on frames show only the error.
    /// </summary>
    public void Run(View view, UiTree ui, int width, int height, float blend)
    {
        if (!_halts.KeepsRunning)
        {
            RunOnce(view, ui, width, height, blend);
            return;
        }

        if (_halts.MayDraw)
        {
            try
            {
                RunOnce(view, ui, width, height, blend);
                return;
            }
            catch (Exception error)
            {
                _halts.StopDraw(error);
            }
        }

        RunStopped(view, ui, width, height, blend);
    }

    /// <summary>
    /// Takes the place of a frame while the picture stays as it is, once a tick: hands the sounds over and brings the
    /// interface up to date, as the frame would have. The game's Draw isn't called, so nothing it would queue for a
    /// frame, such as a compute dispatch, is lost. Returns whether an error stopped the game, so a frame is due to show it.
    /// </summary>
    public bool Rest(View view, UiTree ui, (int Width, int Height) screen, float blend)
    {
        double now = view.Clock.Next(blend, _time.Tick, _time.TickSeconds, _time.Scale).Now;
        if (!_halts.MayDraw)
        {
            _audio.EndFrame(view.Shot, _time.Scale, now);
            return false;
        }

        try
        {
            _changes.Open = false;
            _sounds?.SyncSounds(blend, now);
            _sounds?.SyncAmbiences(view.Shot.Position, blend);
            _sounds?.Reverbs.Sync(view.Shot.Position, blend);
            _audio.EndFrame(view.Shot, _time.Scale, now);
            Interface.LayOut(ui, screen.Width, screen.Height, now);
            _changes.Open = true;
        }
        catch (Exception error) when (_halts.KeepsRunning)
        {
            _halts.StopDraw(error);
            return true;
        }

        return false;
    }

    private void RunOnce(View view, UiTree ui, int width, int height, float blend)
    {
        _changes.Open = false;
        view.Begin(blend, _time.Tick, _time.TickSeconds, _time.Scale);
        WorldFrame.Describe(view, _world);
        _looped.Draw(view);
        // While a cutscene plays, its camera and its shot's lens win over the game's.
        _director.Show(view, blend);

        // After the camera is placed, since a blend starts from the last one shown.
        _transitions.Apply(view);

        foreach (var hook in _hooks)
        {
            hook.AfterDraw(view);
        }

        // After the hooks, which may draw debug shapes of their own.
        _debug.CopyTo(view.Debug);

        // Last of the frame's own work, so the listener is the camera the frame showed and the hooks' changes go too.
        _audio.EndFrame(view.Shot, _time.Scale, view.Clock.Now);

        // The interface runs outside the measurement, so a stats panel reports the game and not itself.
        _stats.EndFrame();
        _pointer.Pump();
        ui.World.Look(SplitSums.Shown(view), view.Effects.Look.Split?.Edge ?? 1f);
        Interface.LayOut(ui, width, height, view.Clock.Now);
        ui.World.Present(view);
        view.Effects.Ui = ui;
        _stats.Resume();
        _changes.Open = true;
    }

    /// <summary>A frame without any of the game's code, for when Draw or Ui is what broke.</summary>
    private void RunStopped(View view, UiTree ui, int width, int height, float blend)
    {
        view.Begin(blend, _time.Tick, _time.TickSeconds, _time.Scale);
        _audio.EndFrame(view.Shot, _time.Scale, view.Clock.Now);
        ui.Update(StoppedPanel.For(_halts.Stopped!), width, height, view.Clock.Now);
        view.Effects.Ui = ui;
        _changes.Open = true;
    }
}
