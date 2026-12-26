using Rendition;

namespace Super;

/// <summary>
/// Draws a game's frames in a window: runs the game's Draw with the interface laid out for the window, hands the
/// renderer the game's graphics settings as they are now, and renders the frame, or captures it for a screenshot or a
/// video.
/// </summary>
internal sealed class WindowFrames(Func<(int Width, int Height)> framebufferSize, SceneRenderer scene, bool hidden)
{
    /// <summary>Anti-aliasing builds up over several frames, so a screenshot waits for it to settle.</summary>
    internal const int ScreenshotSettleFrames = 48;

    /// <summary>
    /// The most frames a screenshot waits, after <see cref="ScreenshotSettleFrames"/>, for the light probes near
    /// the camera to all be drawn. They're drawn a few a frame, so a busy scene may still be filling in at the cap.
    /// </summary>
    private const int ScreenshotProbeFrames = 2048;

    private const int ScreenshotPlayedTicks = 120;

    private const int RecordingSettleFrames = 16;

    private bool _takingShot;

    /// <summary>The most frames this shot waits for the light probes: <see cref="ScreenshotProbeFrames"/> unless <c>--probe-frames</c> gave another.</summary>
    private int _probeFrames = ScreenshotProbeFrames;

    /// <summary>Whether the window is hidden: nobody looks at it, as for a screenshot, a video, a profile or a test.</summary>
    public bool Hidden => hidden;

    /// <summary>Hands the frames drawn to the stats panel while it shows.</summary>
    public RenderStatsFeed Stats { get; } = new(scene);

    /// <summary>
    /// What every frame shows when <c>--debug-view</c> asked for a view, or <see cref="Rendition.DebugView.None"/>
    /// when it didn't, and then the game's <see cref="Graphics.DebugView"/> decides.
    /// </summary>
    public DebugView CommandLineDebugView { get; set; }

    /// <summary>
    /// Plays the given number of ticks and saves the picture. Returns the validation message count. It waits at most
    /// <paramref name="probeFrames"/> frames for the light probes, or <see cref="ScreenshotProbeFrames"/> without one.
    /// </summary>
    public int Screenshot(GameLoop host, long ticks, string path, bool neutralLut = false, int? probeFrames = null)
    {
        _probeFrames = probeFrames ?? ScreenshotProbeFrames;
        foreach (long _ in Playing(host, ticks, shot: true))
        {
        }

        float time = SettleForShot(host);
        host.Capture.Screenshot(path, neutralLut);
        Show(host, time);
        return scene.Renderer.ValidationErrors;
    }

    /// <summary>
    /// Renders on until the picture has settled, without playing, as a shot does after its ticks, so the last frame
    /// rendered is the shot. Returns the frame's time. A browser reads the shot from its canvas;
    /// <see cref="Screenshot"/> saves it.
    /// </summary>
    public float SettleForShot(GameLoop host)
    {
        Draw(host, 1f);
        float time = (float)host.Time.TotalSeconds;
        Settle(host, time, ScreenshotSettleFrames);
        SettleProbes(host, time);

        // Reflection probes are photographed one a frame and each waits in line once at most, so after a frame for every
        // probe each holds a picture taken in the settled light.
        Settle(host, time, scene.Renderer.Reflections.Count);
        MeasureForStats(host, time);
        return time;
    }

    /// <summary>
    /// Plays the request's ticks, then saves a video of its frames at its rate. A game that calls
    /// <see cref="GameDisplay.Quit"/> ends the video there, so it can stop once what it shows is done. Returns the frames
    /// saved, none when the game quit before the video began, and the validation message count.
    /// </summary>
    public (int Frames, int Problems) Record(GameLoop host, GameDisplay display, RecordRequest request)
    {
        var (ticks, path, frames, framesPerSecond) = request;
        PlayTo(host, ticks);

        // Blending from 0 means the first frame of the video carries straight on from here.
        Draw(host, 0f);
        float start = (float)host.Time.TotalSeconds;
        Settle(host, start, RecordingSettleFrames);

        var clock = new FixedStepClock(host.Time.TicksPerSecond);
        double step = 1.0 / framesPerSecond;
        host.Capture.StartRecording(path, framesPerSecond);
        int saved = 0;
        for (; saved < frames && !display.QuitRequested; saved++)
        {
            host.Step(clock, step);
            Draw(host, clock.Blend);
            Show(host, start + (float)(saved * step));
        }

        host.Capture.StopRecording();
        return (saved, scene.Renderer.ValidationErrors);
    }

    /// <summary>Plays the given number of ticks, then draws and renders the frame there. Returns the frame's time.</summary>
    public float PlayAndDraw(GameLoop host, long ticks)
    {
        PlayTo(host, ticks);
        Draw(host, 1f);
        float time = (float)host.Time.TotalSeconds;
        Settle(host, time, 1);
        return time;
    }

    public void PlayTo(GameLoop host, long ticks)
    {
        foreach (long _ in Playing(host, ticks))
        {
        }
    }

    /// <summary>
    /// Plays the given number of ticks as it's walked, stopping before each frame it renders, so a browser can wait for
    /// content to arrive first. The last stretch is rendered as it plays, so changes during play, such as a recolored
    /// material, go through the GPU under validation rather than being skipped. For a <paramref name="shot"/> nobody
    /// sees any frame of this run, and the count of frames, not the time, decides what the shot shows.
    /// </summary>
    public IEnumerable<long> Playing(GameLoop host, long ticks, bool shot = false)
    {
        _takingShot |= shot;
        for (long i = 0; i < ticks; i++)
        {
            host.Tick();

            // A script aims at what's on screen, so the interface has to be laid out as it plays. In the rendered stretch
            // the frame's own draw lays it out: a second draw would queue the tick's compute dispatches in a frame that
            // is never rendered, and they would be lost.
            bool rendered = i >= ticks - ScreenshotPlayedTicks;
            if (host.Script is not null || rendered)
            {
                Draw(host, 1f);
            }

            if (rendered)
            {
                yield return i;
                var (width, height) = framebufferSize();
                Render(host, width, height, (float)host.Time.TotalSeconds);
            }
        }
    }

    private void Settle(GameLoop host, float time, int frames)
    {
        var (width, height) = framebufferSize();
        for (int i = 0; i < frames; i++)
        {
            Render(host, width, height, time);
        }
    }

    /// <summary>
    /// Renders on until the light probes near the camera are all drawn, up to <see cref="_probeFrames"/>
    /// frames, so a screenshot shows the bounced light as it will be rather than still filling in. With the probes
    /// off there is nothing to wait for. Says how long it waited, as a slow scene can make a shot take a while.
    /// </summary>
    private void SettleProbes(GameLoop host, float time)
    {
        if (!host.Graphics.Lighting.LightProbes)
        {
            return;
        }

        var (width, height) = framebufferSize();
        int frames = ExtraSettleFrames(() => scene.Renderer.ProbesSettled, () => Render(host, width, height, time), _probeFrames);
        if (frames == _probeFrames &&!scene.Renderer.ProbesSettled)
        {
            Console.WriteLine($"The light probes were still filling in after {frames} more frames; the shot shows them as they are.");
        }
        else if (frames > 0)
        {
            Console.WriteLine($"Waited {frames} more frames for the light probes to settle.");
        }
    }

    /// <summary>
    /// With the stats panel shown, draws the settled frame over and over until the panel has measured half a second of
    /// them, so a screenshot shows the figures of frames like its own. Nothing ticks, so the shot is the same.
    /// </summary>
    private void MeasureForStats(GameLoop host, float time)
    {
        if (!host.Stats.Shown)
        {
            return;
        }

        host.Stats.Restart();
        for (int i = 0; i < RenderStatsFeed.MostScreenshotFrames && !host.Stats.Latest.Render.Measured; i++)
        {
            Show(host, time);
            Draw(host, 1f);
        }
    }

    /// <summary>
    /// Renders frames until <paramref name="settled"/> says there's nothing left to wait for, or <paramref name="cap"/>
    /// frames have been rendered, and returns how many were. None are rendered if it's settled already.
    /// </summary>
    internal static int ExtraSettleFrames(Func<bool> settled, Action renderFrame, int cap)
    {
        int frames = 0;
        while (frames < cap && !settled())
        {
            renderFrame();
            frames++;
        }

        return frames;
    }

    /// <summary>Runs the game's Draw with the interface laid out for the window as it is now.</summary>
    public void Draw(GameLoop host, float blend)
    {
        (host.ScreenWidth, host.ScreenHeight) = framebufferSize();
        host.Draw(blend);
    }

    /// <summary>
    /// Puts the last Draw on screen, and hands it to the capture if that wants it, and to the stats panel while it
    /// shows. A recording waits for each picture, so every frame asked for is in the video, except in live play, where
    /// waiting would slow the game down: there the video takes the frames it needs to keep its own rate, and each
    /// picture reaches it a couple of frames later.
    /// </summary>
    /// <param name="liveSeconds">How long live play has gone on, by the ticks its sound is mixed for. Null when it isn't live play.</param>
    public void Show(GameLoop host, float time, double? liveSeconds = null)
    {
        var (width, height) = framebufferSize();
        bool measured = Stats.Begin(host.Stats);

        // A minimized window has no pixels to read.
        bool drawable = width != 0 && height != 0;
        if (liveSeconds is { } seconds)
        {
            host.Capture.FollowLive(seconds, drawable ? scene.Renderer : null);
        }

        // A screenshot waits for its picture, and shares it with a recording that follows the frame.
        bool waits = liveSeconds is null ? host.Capture.WantsFrame : host.Capture.WantsScreenshot;
        if (drawable && waits)
        {
            ApplyGraphics(host.Graphics);
            byte[] pixels = scene.Capture(host.View, host.Content, width, height, time, out int capturedWidth, out int capturedHeight);
            host.Capture.Accept(pixels, capturedWidth, capturedHeight, toVideo: liveSeconds is null);
        }
        else
        {
            Render(host, width, height, time);
        }

        host.Capture.AcceptRead();

        if (measured)
        {
            Stats.Add(host.Stats, width, height);
        }
    }

    /// <summary>Renders the last Draw with the game's graphics settings as they are now.</summary>
    private void Render(GameLoop host, int width, int height, float time)
    {
        ApplyGraphics(host.Graphics);
        scene.Render(host.View, host.Content, width, height, time);
    }

    /// <summary>Hands the game's graphics settings, as they are now, to the renderer for the next frame.</summary>
    public void ApplyGraphics(Graphics graphics) =>
        RendererGraphics.Apply(scene, graphics, hidden, _takingShot, CommandLineDebugView);

    /// <summary>
    /// What the renderer is told from the game's graphics settings: the effects left out, whether to wait
    /// for the display, the sun's shadow map size and cascades, the mesh detail, how far grass reaches, the render scale, the upscaler, the light
    /// probes' quality, the resolution of the reflections and the occlusion, the volumetric fog's grid, and the debug view.
    /// A hidden window always waits for the display, except for a screenshot, where waiting would only slow the
    /// shot down. The debug view is the command line's when it named one,
    /// else the game's <see cref="Graphics.DebugView"/>, except that a game's Trace view is dropped to None on a
    /// GPU that can't trace (<paramref name="canTrace"/>), and its Wireframe view on one that can't draw triangles as
    /// lines (<paramref name="canWireframe"/>), where the renderer would throw.
    /// </summary>
    internal static (RenderEffects Off, bool Vsync, int ShadowResolution, int ShadowCascades, float MeshDetail, float GrassDetail, float RenderScale,
        Upscaler Upscaler, ProbeQuality ProbeQuality, ReflectionResolution ReflectionResolution,
        OcclusionResolution OcclusionResolution, int VolumetricFogCellSize, int VolumetricFogSlices, DebugView DebugView)
        RendererSettings(
            Graphics graphics, bool hidden, bool takingShot = false, DebugView commandLineDebugView = DebugView.None,
            bool canTrace = true, bool canWireframe = true)
    {
        var debugView = commandLineDebugView;
        bool canShow = graphics.DebugView switch
        {
            DebugView.Trace => canTrace,
            DebugView.Wireframe => canWireframe,
            _ => true,
        };
        if (debugView == DebugView.None && canShow)
        {
            debugView = graphics.DebugView;
        }

        var (screen, shadowing, lighting, atmosphere) = (graphics.Screen, graphics.Shadowing, graphics.Lighting, graphics.Atmosphere);
        return (GraphicsSwitches.Off(graphics), hidden ? !takingShot : screen.Vsync, shadowing.ShadowResolution, shadowing.ShadowCascades,
            graphics.Drawing.MeshDetail, graphics.Drawing.GrassDetail, screen.RenderScale, screen.Upscaler, lighting.ProbeQuality, lighting.ReflectionResolution,
            lighting.OcclusionResolution, atmosphere.VolumetricFogCellSize, atmosphere.VolumetricFogSlices, debugView);
    }
}

/// <summary>What a <c>--record</c> run asks for: the ticks played first, the video's file, and its length in frames at a rate.</summary>
internal sealed record RecordRequest(long Ticks, string Path, int Frames, int FramesPerSecond);
