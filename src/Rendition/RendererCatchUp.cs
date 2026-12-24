namespace Rendition;

/// <summary>
/// What a renderer has yet to show of a scene that stands still, for a program that draws only when something changed.
/// Anti-aliasing isn't in it: it builds up over about 48 frames after the last change.
/// </summary>
public static class RendererCatchUp
{
    /// <summary>
    /// Whether the next frame of a scene that stands still would look different from the last, because the renderer
    /// spreads work over frames and has some left: light probes still filling in or gathering their bounces, reflection
    /// probes waiting for their picture, and bakes being made, read, uploaded or faded in. A reflection probe that is
    /// photographed over and over counts only until its first picture, as the wait for the next never ends. See
    /// <see cref="RendererReflections.Update"/>.
    /// </summary>
    public static bool CatchingUp(this Renderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        var parts = renderer.FrameParts;
        return FillingIn(parts.SceneLighting.LightProbes, renderer.Gpu.CanTrace)
            || (parts.SceneLighting.ReflectionProbes.AnyNeeded && !parts.SceneStores.Switches.Off.HasFlag(RenderEffects.Reflections))
            || renderer.Baking.CatchingUp;
    }

    /// <summary>
    /// Tells the renderer whether frames stop once <see cref="CatchingUp"/> says a still scene is shown in full. Off until
    /// told. When they do, light probes near the camera that are drawn without rays take each update whole and get several
    /// after the light on them changed, as no later frames would finish the change.
    /// </summary>
    public static void DrawOnDemand(this Renderer renderer, bool on)
    {
        ArgumentNullException.ThrowIfNull(renderer);

        // The first update gives a probe the new light, and the others replace what was still bounced from the old.
        renderer.FrameParts.SceneLighting.LightProbes.Volume.RasterUpdate = on ? (1f, 3) : (0.5f, 1);
    }

    /// <summary>
    /// How long after the last change a scene that stands still may go on changing by the clock, in seconds, as far as the
    /// last frame tells. Auto exposure adapts on the GPU, which isn't read back, so it's given the time a change of four
    /// stops takes. In a baked area a light counts as moving until it has held still for
    /// <see cref="AnimatedLights.SettleSeconds"/>. 0 with neither.
    /// </summary>
    public static float SettleSeconds(this Renderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        float baked = renderer.Baking.LastFrame is null ? 0f : AnimatedLights.SettleSeconds;
        float metered = renderer.FrameParts.FrameTargets.Main.Stages.PostStage.Clock.Step?.Aim.SettleSeconds ?? 0f;
        return MathF.Max(baked, metered);
    }

    // Whether the probes near the camera are still being drawn, or, where the GPU traces them, still gathering their
    // bounces. Without rays the bounces take tens of thousands of frames, so there they count as filled in when a
    // screenshot would take them, once every near probe is drawn.
    private static bool FillingIn(LightProbes probes, bool traced) =>
        probes.InUse && probes.Batch.Scheduler is { } scheduler && !(traced ? scheduler.FilledIn : scheduler.Settled);
}
