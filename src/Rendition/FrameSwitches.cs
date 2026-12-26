using System.Numerics;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>Whether a frame shows each surface's base colour in place of the lit scene, and how the surfaces are drawn.</summary>
internal enum UnlitView
{
    /// <summary>The lit scene, or another debug view.</summary>
    Off,

    /// <summary>The unlit debug view: the surfaces filled.</summary>
    Filled,

    /// <summary>The wireframe debug view: the edges of the surfaces' triangles.</summary>
    Lines,
}

/// <summary>What the debug views that show plain colours need of the GPU, and what they leave out of a frame.</summary>
internal static class PlainViews
{
    /// <summary>What such a view leaves out, so its colours reach the screen as they were drawn.</summary>
    private const RenderEffects Off =
        RenderEffects.AntiAliasing | RenderEffects.Bloom | RenderEffects.DepthOfField | RenderEffects.MotionBlur | RenderEffects.AutoExposure;

    /// <summary>
    /// What the wireframe debug view leaves out as well: lines hide nothing, so nothing is left out for being behind
    /// something, and no depth is filled in ahead of the lines. Particles are off, as the ones that collide would fall
    /// through a floor that is only lines; their pools let go and start again with the lit scene.
    /// </summary>
    private const RenderEffects WireframeOff = RenderEffects.OcclusionCulling | RenderEffects.DepthFirst | RenderEffects.Particles;

    /// <summary>
    /// Whether the frame shows plain colours in place of the lit scene, the trace, unlit and wireframe views, which
    /// tonemapping and the finish pass then hand through as they are.
    /// </summary>
    public static bool Shown(FrameSwitches switches) => switches.TraceView || switches.Unlit != UnlitView.Off;

    /// <summary>
    /// Throws when <paramref name="shown"/> is the trace view on a GPU that can't trace, whose reason is
    /// <paramref name="noTraceReason"/>, or the wireframe view on one that can't draw triangles as lines, whose reason
    /// is <paramref name="noLinesReason"/>.
    /// </summary>
    public static void Require(DebugView shown, bool canTrace, string? noTraceReason, string? noLinesReason)
    {
        if (shown == DebugView.Trace && !canTrace)
        {
            throw new InvalidOperationException(
                $"The trace debug view needs a GPU that can trace rays, and this one can't ({noTraceReason}).");
        }

        if (shown == DebugView.Wireframe && noLinesReason is not null)
        {
            throw new InvalidOperationException(
                $"The wireframe debug view needs a GPU that can draw triangles as lines, and this one can't ({noLinesReason}).");
        }
    }

    /// <summary>The effects a frame that shows <paramref name="shown"/> leaves out, besides <paramref name="off"/>, the view's own.</summary>
    public static RenderEffects Without(DebugView shown, RenderEffects off) => shown switch
    {
        DebugView.Trace or DebugView.Unlit => off | Off,
        DebugView.Wireframe => off | Off | WireframeOff,
        _ => off,
    };
}

/// <summary>
/// What the frame being drawn leaves out, taken from its view at the start of the frame, and what follows from that:
/// the debug view, the wind's reach and the fade rules.
/// </summary>
internal sealed class FrameSwitches
{
    /// <summary>The effects this frame leaves out.</summary>
    public RenderEffects Off { get; private set; }

    /// <summary>Whether this frame draws nothing in the world; see <see cref="EmptyScene"/>.</summary>
    public bool Empty { get; private set; }

    /// <summary>
    /// The effects this frame leaves out only because its scene is <see cref="Empty"/>, which the view didn't ask for.
    /// The lighting pass keeps their parts, so a menu doesn't build a pipeline of its own.
    /// </summary>
    public RenderEffects Needless { get; private set; }

    /// <summary>Whether this frame shows the trace debug view, which leaves out what would change its colours.</summary>
    public bool TraceView { get; private set; }

    /// <summary>
    /// Whether this frame shows each surface's base colour in place of the lit scene, drawn from the G-buffer: the unlit
    /// debug view, and the wireframe one, whose lines are in that colour. Like the trace view, it leaves out what
    /// would change its colours.
    /// </summary>
    public UnlitView Unlit { get; private set; }

    /// <summary>Whether this frame shows the probe debug view: the lit scene with a sphere at every light probe.</summary>
    public bool ProbeView { get; private set; }

    /// <summary>Whether this frame shows the hidden debug view: the lit scene with an outline round what is left out for being hidden.</summary>
    public bool HiddenView { get; private set; }

    /// <summary>How far the frame's wind can move each material's vertices, which culling adds to the bounds.</summary>
    public WindReach WindReach { get; private set; }

    /// <summary>How far away each draw fades out this frame.</summary>
    public FadeRules FadeRules { get; private set; }

    /// <summary>Whether views leave out what they can't see, which <see cref="RenderEffects.Culling"/> off stops.</summary>
    public bool Culls => !Off.HasFlag(RenderEffects.Culling);

    /// <summary>Whether the camera leaves out what is behind what it saw, which <see cref="RenderEffects.OcclusionCulling"/> off stops.</summary>
    public bool HidesBehind => Culls && !Off.HasFlag(RenderEffects.OcclusionCulling);

    /// <summary>
    /// The fewest pixels across a draw must cover in a view to be drawn this frame, or 0, leaving nothing out for being
    /// small, with <see cref="RenderEffects.SizeCulling"/> or <see cref="RenderEffects.Culling"/> off.
    /// </summary>
    public float SmallestPixels { get; private set; }

    /// <summary>
    /// Takes the view's debug view, and throws when it is the trace view on a GPU that can't trace, whose reason is
    /// <paramref name="noTraceReason"/>, or the wireframe view on one that can't draw triangles as lines, whose reason
    /// is <paramref name="noLinesReason"/>. Returns the effects the view leaves out: the trace, unlit and wireframe
    /// views show colours as they are, so nothing that blends, blurs or brightens them runs, and the wireframe view
    /// hides nothing behind anything, as lines hide nothing, and fills in no depth first.
    /// </summary>
    public RenderEffects TakeDebugView(in FrameView view, bool canTrace, string? noTraceReason, string? noLinesReason = null)
    {
        var shown = view.Picture.DebugView;
        PlainViews.Require(shown, canTrace, noTraceReason, noLinesReason);
        TraceView = shown == DebugView.Trace;
        Unlit = shown switch
        {
            DebugView.Unlit => UnlitView.Filled,
            DebugView.Wireframe => UnlitView.Lines,
            _ => UnlitView.Off,
        };
        ProbeView = shown == DebugView.Probes;
        HiddenView = shown == DebugView.Hidden;
        return PlainViews.Without(shown, view.Off);
    }

    /// <summary>
    /// Takes whether the frame's scene is empty, and returns the effects it leaves out for that besides
    /// <paramref name="viewOff"/>, the view's own.
    /// </summary>
    public RenderEffects TakeEmpty(in FrameView view, FrameDrawList draws, RenderEffects viewOff, RenderSettings settings)
    {
        Empty = EmptyScene.Is(view, draws);
        bool upscales = settings.UpscalerUsed == Upscaler.Fsr || settings.RenderScale < 1f;
        Needless = Empty ? EmptyScene.Off(view, upscales) & ~viewOff : RenderEffects.None;
        return Needless;
    }

    /// <summary>
    /// Takes the effects the frame leaves out, and the wind's reach and the fade rules that follow from them. The
    /// camera's picture is <paramref name="sceneHeight"/> pixels high, which gives draws their size on screen.
    /// </summary>
    public void Take(in FrameView view, RenderEffects viewOff, MaterialTable materials, float smallestPixels, int sceneHeight)
    {
        // Metering is left out of the shaders unless the view asked for it, so the fixed exposure stays as it was.
        Off = Exposure.ShaderOff(view.Picture.Post, viewOff & RenderEffects.All);
        WindReach = new WindReach(Wind.Strength(view.Weather.Wind, Off), materials.SwayOf);
        SmallestPixels = Off.HasFlag(RenderEffects.SizeCulling) || !Culls ? 0f : smallestPixels;

        // With no draw left out for being small, the ranges get no sizes on screen, so none is left out for its own.
        var (atOneUnit, perUnit) = Off.HasFlag(RenderEffects.SizeCulling) || !Culls ? default : Projection.PixelScale(view.Projection, sceneHeight);
        FadeRules = new FadeRules(view.CameraPosition, !Off.HasFlag(RenderEffects.Fades), materials.FadeOf)
        {
            Ranges = new RangeRules(atOneUnit, perUnit)
            {
                Off = Off.HasFlag(RenderEffects.VisibilityRanges),
                MergedOff = Off.HasFlag(RenderEffects.MergedModels),
                LevelsOff = Off.HasFlag(RenderEffects.SimplerModels),
            },
        };
    }

    /// <summary>
    /// How many pixels a simpler model may stray by in a view that allows <paramref name="error"/> at a mesh detail of 1,
    /// or 0, full detail, with <see cref="RenderEffects.SimplerModels"/> off.
    /// </summary>
    public float DetailError(float error, float meshDetailScale) =>
        Off.HasFlag(RenderEffects.SimplerModels) ? 0f : error / meshDetailScale;

    /// <summary>
    /// The point and spot lights the frame draws: none while <see cref="RenderEffects.LocalLights"/> is off. Bakes
    /// keep reading the view's own, so the switch never makes a bake stale.
    /// </summary>
    public ReadOnlySpan<LocalLight> DrawnLocalLights(in FrameView view) =>
        Off.HasFlag(RenderEffects.LocalLights) ? [] : view.LocalLights;

    /// <summary>Whether the camera is under the view's water, which it never is while <see cref="RenderEffects.Underwater"/> is off.</summary>
    public bool Underwater(in FrameView view) =>
        view.Weather.Water.Absorption != Vector3.Zero && !Off.HasFlag(RenderEffects.Underwater);

    /// <summary>How far the volumetric fog reaches under water, the shafts' distance, or null above water.</summary>
    public float? UnderwaterReach(in FrameView view) => Underwater(view) ? view.Weather.Water.ShaftDistance : null;

    /// <summary>
    /// The direction towards the sun that casts this frame's shadow, or null when none does or sun shadows are off.
    /// </summary>
    public Vector3? ShadowSun(in FrameView view)
    {
        if (view.Shadows.Radius <= 0f || Off.HasFlag(RenderEffects.SunShadows))
        {
            return null;
        }

        int lights = Math.Min(view.Lights.Length, FrameUniforms.MaxLights);
        for (int i = 0; i < lights; i++)
        {
            if (view.Lights[i].CastsShadow)
            {
                return view.Lights[i].Direction;
            }
        }

        return null;
    }
}
