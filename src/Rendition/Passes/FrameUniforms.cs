using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Rendition.Passes;

[StructLayout(LayoutKind.Sequential)]
internal struct GpuLight
{
    /// <summary>xyz points towards the light; w is 1 when it casts the shadow.</summary>
    public Vector4 Direction;

    /// <summary>rgb: colour times brightness; w: its channel of the baked shadow mask, or -1 for none.</summary>
    public Vector4 Radiance;
}

/// <summary>One reflection probe as the shaders read it. Must match ReflectionProbe in Shaders/light_data.glsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuReflectionProbe
{
    /// <summary>xyz is where it was captured; w is the distance over which it fades out.</summary>
    public Vector4 Position;

    /// <summary>xyz: the box's near corner; w: the probe's cube in the cube array.</summary>
    public Vector4 BoxMin;
    public Vector4 BoxMax;
}

[InlineArray(FrameUniforms.MaxLights)]
internal struct GpuLightArray
{
    private GpuLight _first;
}

[InlineArray(ShadowPass.MaxCascades)]
internal struct ShadowMatrixArray
{
    private Matrix4x4 _first;
}

[InlineArray(ProbeCascades.Count)]
internal struct ProbeCascadeOriginArray
{
    private Vector4 _first;
}

/// <summary>
/// Per-frame shader data. Must match the Frame block in Shaders/common.glsl, which lists the same fields in the same
/// order; here the runs that belong together are grouped in the blocks of FrameUniformBlocks.cs, at the same offsets.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FrameUniforms
{
    public const int MaxLights = 8;

    public FrameCameraBlock CameraBlock;
    public FrameBackgroundBlock BackgroundBlock;

    public FrameGradeBlock GradeBlock;
    public FrameWaterBlock WaterBlock;
    public FrameShadowBlock ShadowBlock;

    public FrameClusterBlock ClusterBlock;

    /// <summary>x: how far ambient occlusion looks, in metres; y: its strength, 0 to 1.</summary>
    public Vector4 Occlusion;

    public FrameProbeBlock ProbeBlock;
    public FrameSkyBlock SkyBlock;
    public FrameToneBlock ToneBlock;
    public FrameWeatherBlock WeatherBlock;
    public FrameBakedBlock BakedBlock;
    public FrameOutlineBlock OutlineBlock;
    public FrameAirBlock AirBlock;
    public FrameCountBlock CountBlock;
    public GpuLightArray Lights;
    public FrameSunBlock SunBlock;
    public FrameScreenBlock ScreenBlock;
    public FrameCloudBlock CloudBlock;
    public FrameSurfaceBlock SurfaceBlock;
}

/// <summary>One point or spot light as the shaders read it. Must match LocalLight in Shaders/light_data.glsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuLocalLight
{
    /// <summary>xyz: where it is; w: its range.</summary>
    public Vector4 PositionRange;

    /// <summary>rgb: colour times brightness; w: its first shadow tile, or -1 for none.</summary>
    public Vector4 RadianceShadow;

    /// <summary>xyz: which way a spot shines; w: the cosine of its outer angle, or -2 for a point light.</summary>
    public Vector4 DirectionCone;

    /// <summary>
    /// x: one over the cosines between the inner and outer angles, for the spot's fade; y: its radius; z: how strongly it
    /// lights the volumetric fog; w: its shadow flags, made by <see cref="ShadowFlags"/>: 1 when it casts a shadow, with a
    /// tile or not, plus twice one more than its channel of the baked shadow mask, so nothing there means no channel.
    /// </summary>
    public Vector4 Fade;

    /// <summary>
    /// x: the exponent of a drawn falloff, or 0 to dim by the square of the distance; y: where that falloff starts to
    /// fade, as a share of the range; z: its core; w: how far the light wraps round a surface, 0 to 1.
    /// <see cref="FalloffOf"/> makes it.
    /// </summary>
    public Vector4 Falloff;

    /// <summary>
    /// xyz: the cookie's right axis, scaled so that over the distance along the direction it spans the picture; w: one
    /// more than its cookie's slot, or 0 for none. <see cref="CookieOf"/> makes it.
    /// </summary>
    public Vector4 Cookie;

    public void ApplyEmission(in LocalLight light)
    {
        bool tube = light.AreaUp == Vector3.Zero;
        if (tube)
        {
            DirectionCone.W = -5f;
        }

        var samples = (tube ? light.Cookie?.Strips : light.Cookie?.Quadrants) ?? Vector4.One;
        float mean = Vector4.Dot(samples, Vector4.One) * 0.25f;
        var weights = mean > 0f ? samples / mean : Vector4.Zero;
        RadianceShadow = new Vector4(light.Radiance * mean, RadianceShadow.W);
        Fade.X = weights.X;
        Falloff.Y = weights.Y;
        Falloff.Z = weights.Z;
        Cookie.W = weights.W;
    }

    /// <summary><see cref="Cookie"/> for a light whose cookie is in <paramref name="slot"/>, -1 for none.</summary>
    public static Vector4 CookieOf(in LocalLight light, int slot)
    {
        if (slot < 0)
        {
            return default;
        }

        var direction = Vector3.Normalize(light.Direction);
        var reference = MathF.Abs(direction.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitZ;
        var right = Vector3.Normalize(Vector3.Cross(direction, reference));
        if (float.IsFinite(light.CookieRoll))
        {
            right = Vector3.Transform(right, Quaternion.CreateFromAxisAngle(direction, light.CookieRoll));
        }

        return new Vector4(right * (0.5f / MathF.Tan(light.OuterAngle)), slot + 1);
    }

    /// <summary><see cref="Falloff"/> for a light: all zero for a physical light that doesn't wrap.</summary>
    public static Vector4 FalloffOf(in LocalLight light)
    {
        float wrap = float.IsFinite(light.Wrap) ? Math.Clamp(light.Wrap, 0f, 1f) : 0f;
        if (light.Falloff is not { } falloff || !(falloff.Curve > 0f) || !float.IsFinite(falloff.Curve))
        {
            return new Vector4(0f, 0f, 0f, wrap);
        }

        float start = float.IsFinite(falloff.FadeStart) ? Math.Clamp(falloff.FadeStart, 0f, LightFalloff.MostFadeStart) : 0f;
        float core = float.IsFinite(falloff.Core) ? MathF.Max(falloff.Core, 0f) : 0f;
        return new Vector4(falloff.Curve, start, core, wrap);
    }

    /// <summary>
    /// Packs whether a light casts a shadow and its channel of the baked shadow mask, -1 for none, into
    /// <see cref="Fade"/>'s w. localCastsShadow and localMaskChannel in Shaders/light_data.glsl read it back.
    /// </summary>
    public static float ShadowFlags(bool castsShadow, int maskChannel) => (castsShadow ? 1 : 0) + 2 * (maskChannel + 1);

    /// <summary>Whether the light casts a shadow, with a tile or not, as <see cref="Fade"/>'s w holds it.</summary>
    public readonly bool CastsShadow => ((int)Fade.W & 1) != 0;

    /// <summary>The light's channel of the baked shadow mask, or -1 for none, as <see cref="Fade"/>'s w holds it.</summary>
    public readonly int MaskChannel => ((int)Fade.W >> 1) - 1;
}

/// <summary>Where one view of a light sits in the shadow atlas. Must match ShadowTile in Shaders/light_data.glsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuShadowTile
{
    /// <summary>World to the tile's clip space, reversed-Z between its near and far planes.</summary>
    public Matrix4x4 Matrix;

    /// <summary>xy: the tile's corner in the atlas; zw: its size, both as fractions of the atlas.</summary>
    public Vector4 Rect;

    /// <summary>x, y: the near and far planes; z: the projection's scale, 1 / tan of half the view.</summary>
    public Vector4 Depth;
}
