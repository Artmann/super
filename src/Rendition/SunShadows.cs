using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The sun's shadow cascades for a frame: where each one's map lies, what each one draws, and recording them.
/// </summary>
internal sealed unsafe class SunShadows
{
    // How far a simpler model may stray in a shadow. Shadows are soft, so they can afford more than the camera.
    private const float ShadowDetailError = 2f;

    private readonly ShadowPass _pass;
    private readonly MeshStore _meshes;
    private readonly FrameSwitches _switches;
    private readonly MaterialTable _materials;
    private readonly DrawItem[][] _draws = new DrawItem[ShadowPass.MaxCascades][];
    private readonly int[] _counts = new int[ShadowPass.MaxCascades];
    private readonly Matrix4x4[] _matrices = new Matrix4x4[ShadowPass.MaxCascades];
    private readonly DetailView[] _views = new DetailView[ShadowPass.MaxCascades];

    // How many cascades this frame draws, none while no sun casts a shadow.
    private int _cascades;

    public SunShadows(ShadowPass pass, MeshStore meshes, FrameSwitches switches, MaterialTable materials)
    {
        _pass = pass;
        _meshes = meshes;
        _switches = switches;
        _materials = materials;
        for (int i = 0; i < _draws.Length; i++)
        {
            _draws[i] = [];
        }
    }

    /// <summary>
    /// What the shaders read as <c>frame.shadowSettings</c>: the sun shadows' strength, the share of the ambient
    /// occlusion a shadowed light takes, and the occlusion's contrast.
    /// </summary>
    public static Vector4 Settings(in FrameView view, RenderEffects off) => new(
        Math.Clamp(view.Shadows.Strength, 0f, 1f),
        Occlusion.Direct(view.ScreenSpace.Occlusion, off),
        Occlusion.Contrast(view.ScreenSpace.Occlusion),
        0f);

    /// <summary>
    /// The suns, and the shadow cascades of the first one that casts a shadow, at most
    /// <paramref name="maxCascades"/> of them. The sun in light slot
    /// <paramref name="bakedSun"/> is drawn by the bake instead.
    /// </summary>
    public void Write(FrameUniforms* uniforms, in FrameView view, ReadOnlySpan<Vector4> casters, int maxCascades, int bakedSun)
    {
        int count = Math.Min(view.Lights.Length, FrameUniforms.MaxLights);
        uniforms->CountBlock.LightCount = count;
        _cascades = Math.Min(ShadowCascades.CascadeCount(view.Shadows), maxCascades);
        bool castsShadow = false;
        uniforms->ShadowBlock.ShadowDepthScales = Vector4.One;
        // And in w, the cascades' resolution, which lays the casters' dither out from the world's origin (shadow_dither.glsl).
        uniforms->ShadowBlock.ShadowSettings = Settings(view, _switches.Off) with { W = _pass.Resolution };
        for (int i = 0; i < count; i++)
        {
            ref readonly var light = ref view.Lights[i];
            var direction = Vector3.Normalize(light.Direction);
            bool casts = !castsShadow && light.CastsShadow && view.Shadows.Radius > 0f && !_switches.Off.HasFlag(RenderEffects.SunShadows);
            if (casts)
            {
                uniforms->ShadowBlock.ShadowRadii = FitCascades(view, direction, casters, out uniforms->ShadowBlock.ShadowFade, out uniforms->ShadowBlock.ShadowDepthScales);
                uniforms->ShadowBlock.ShadowFade.W = ShadowCascades.ContactLength(view.Shadows, _switches.Off);
                for (int cascade = 0; cascade < _cascades; cascade++)
                {
                    uniforms->CameraBlock.ShadowMatrices[cascade] = _matrices[cascade];
                }

                castsShadow = true;
            }

            uniforms->Lights[i] = new GpuLight
            {
                Direction = new Vector4(direction, casts ? 1f : 0f),
                Radiance = new Vector4(light.Radiance, i == bakedSun ? 0f : -1f),
            };
        }

        // With no sun shadow there are no maps to look up, so nothing walks the cascades.
        _cascades = castsShadow ? _cascades : 0;
        uniforms->CountBlock.ShadowCascades = _cascades;
    }

    /// <summary>
    /// Works out each cascade's view for <see cref="Select"/>. After <see cref="Write"/>, which finds the sun.
    /// </summary>
    public void Aim(in FrameView view, float meshDetailScale)
    {
        for (int cascade = 0; cascade < Views.Length; cascade++)
        {
            float texelsPerUnit = _pass.Resolution / (2f * ShadowCascades.CascadeRadius(view.Shadows, cascade));
            _views[cascade] = new DetailView(
                _matrices[cascade], view.CameraPosition, 0f, texelsPerUnit, _switches.DetailError(ShadowDetailError, meshDetailScale), cull: _switches.Culls)
            {
                SmallestPixels = _switches.SmallestPixels,
                Shadow = true,
            };
        }
    }

    /// <summary>
    /// Picks the draws of each cascade, whose views <see cref="Aim"/> worked out, going by what
    /// <paramref name="measured"/> holds of them, and keeps how many there are in all in <see cref="DrawCount"/>. Touches
    /// nothing else the frame uses, so another core can do it. A draw near swapping to a finer version is drawn twice,
    /// cross-fading, so every cascade has room for two of each.
    /// </summary>
    public void Select(ReadOnlySpan<DrawItem> draws, DrawBalls measured)
    {
        Array.Clear(_counts);
        int shadowCount = 0;
        for (int cascade = 0; cascade < Views.Length; cascade++)
        {
            // Only the cascades in use grow, so a scene with fewer keeps no lists it doesn't fill.
            ReusedArrays.Grow(ref _draws[cascade], draws.Length * 2);
            _counts[cascade] = ShadowCasters.Keep(
                _draws[cascade].AsSpan(0, DrawSelection.Select(_views[cascade], draws, measured, _draws[cascade])), _materials, MaterialFlags.NoShadows);
            shadowCount += _counts[cascade];
        }

        DrawCount = shadowCount;
    }

    /// <summary>How many draws <see cref="Select"/> picked for all the cascades.</summary>
    public int DrawCount { get; private set; }

    /// <summary>Each cascade's view this frame, which placed copies are culled by; none while no sun casts a shadow.</summary>
    public ReadOnlySpan<DetailView> Views => _views.AsSpan(0, _cascades);

    /// <summary>The triangles the cascades draw this frame.</summary>
    public long Triangles()
    {
        long triangles = 0;
        for (int cascade = 0; cascade < _cascades; cascade++)
        {
            triangles += DrawSelection.Triangles(_draws[cascade].AsSpan(0, _counts[cascade]));
        }

        return triangles;
    }

    /// <summary>
    /// Draws the sun's shadow cascades, each cleared first, leaving them to <see cref="Finish"/>. The maps are shared
    /// between frames in flight, and the layer waits for the previous frame's reads before drawing over them. Every
    /// cascade draws what <paramref name="placed"/> keeps for it.
    /// </summary>
    public void Record(CommandList list, BindGroupId frameSet, InstanceBuffer instances, PlacedCopies? placed = null)
    {
        for (int cascade = 0; cascade < _cascades; cascade++)
        {
            var casters = _draws[cascade].AsSpan(0, _counts[cascade]);
            _pass.Record(list, frameSet, new SceneGeometry(casters, _meshes.MeshSlots, _meshes.DetailSlots, instances) { Placed = placed?.Shadow(cascade) ?? default }, cascade);
        }
    }

    /// <summary>
    /// Draws the grass's blades over the nearest cascades the casters were drawn into, timed as a pass of their own.
    /// When no sun casts a shadow the maps aren't drawn, or even cleared, and nothing reads them, but the lighting pass
    /// still binds them, resting ready to read as the layer made them.
    /// </summary>
    public void Finish(CommandList list, BindGroupId frameSet, GrassStage grass)
    {
        if (_cascades > 0 && grass.Active)
        {
            Span<ViewId> cascades = stackalloc ViewId[Math.Min(_cascades, GrassStage.ShadowCascades)];
            for (int cascade = 0; cascade < cascades.Length; cascade++)
            {
                cascades[cascade] = _pass.Cascade(cascade);
            }

            grass.RecordShadows(list, frameSet, cascades);
        }
    }

    /// <summary>
    /// Places each cascade's map. In a perspective view each ball takes the next slice of
    /// what the camera sees, starting at the camera, so none of it is spent behind. Its radius
    /// never changes as the camera turns, and its centre moves in whole texels, so edges don't
    /// shimmer. A parallel view keeps every cascade centred on the settings' centre. Returns
    /// each cascade's radius, and how shadows fade out with distance.
    /// </summary>
    private Vector4 FitCascades(
        in FrameView view, Vector3 direction, ReadOnlySpan<Vector4> casters, out Vector4 fade, out Vector4 depthScales)
    {
        var radii = Vector4.Zero;
        depthScales = Vector4.One;
        float? spread = ShadowCascades.Spread(view.Projection);
        Matrix4x4.Invert(view.View, out var world);
        var eye = world.Translation;
        var forward = Vector3.Normalize(-new Vector3(world.M31, world.M32, world.M33));
        float start = 0f;
        for (int cascade = 0; cascade < _cascades; cascade++)
        {
            float radius = ShadowCascades.CascadeRadius(view.Shadows, cascade);
            var center = view.Shadows.Center;
            float reach = radius;
            if (spread is { } opening)
            {
                (float along, start) = ShadowCascades.FitSlice(start, radius, opening);
                center = eye + forward * along;

                // Reach towards the sun at least as far as a cascade round the target would,
                // so tall things out of view, like the edge of a wood in a low sun, still cast.
                reach = radius + MathF.Max(Vector3.Dot(view.Shadows.Center - center, direction), 0f);

                // And far enough to take in whatever stands up-sun of it, like a tree out of
                // frame whose shade falls on a wall in it.
                reach = ShadowCascades.CasterReach(center, radius, direction, reach, casters);
            }

            _matrices[cascade] = ShadowCascades.CreateMatrix(direction, center, radius, reach, _pass.Resolution);
            radii[cascade] = radius;
            depthScales[cascade] = ShadowCascades.DepthScale(radius, reach);
        }

        // The last slice ends where shadows do, and they fade out over its last part rather
        // than stopping at a line. A parallel view has no such end, so only the map's edge fades.
        fade = spread is null
            ? new Vector4(float.MaxValue, float.MaxValue, ShadowPass.HandOver, 0f)
            : new Vector4(start * (1f - ShadowPass.FadeShare), start, ShadowPass.HandOver, 0f);
        return radii;
    }
}
