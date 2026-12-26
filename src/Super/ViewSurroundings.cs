using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// What surrounds the world in a frame, reached through <see cref="View.Surroundings"/>: the sky and its fog, the
/// water the camera may be under, the puddles on the ground and the wind. Like the rest of a view, it holds only what
/// this frame says.
/// </summary>
public sealed class ViewSurroundings
{
    // How far a sky image's exposure goes either way, in stops; past it the image's half floats overflow or vanish.
    internal ViewSurroundings()
    {
    }

    internal UnderwaterSettings WaterSettings { get; private set; }
    internal PuddleSettings? PuddleSettings { get; private set; }
    internal ReflectionPlane? ReflectionPlaneSettings { get; private set; }

    internal OverheadCapture? OverheadCaptureSettings { get; private set; }
    internal WindSettings? WindSettings { get; private set; }
    internal SkySettings? SkySettings { get; private set; }
    internal Vector3? BackgroundRadiance { get; private set; }

    /// <summary>
    /// Sets the background's linear RGB radiance for this frame. With a sky set too, the colour shows behind the scene
    /// in place of the sky, which still lights it. Components must be finite and non-negative.
    /// </summary>
    public void Background(Vector3 radiance)
    {
        if (!(float.IsFinite(radiance.X) && float.IsFinite(radiance.Y) && float.IsFinite(radiance.Z)) ||
            radiance.X < 0f || radiance.Y < 0f || radiance.Z < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(radiance), radiance, "Background radiance must be finite and non-negative.");
        }

        BackgroundRadiance = radiance;
    }

    /// <summary>
    /// Sets the sky: a gradient from the ground up through the horizon to straight up, and
    /// haze and fog that set distant things back in it, or a physical or photographed sky in its place. Without one
    /// the world sits in a plain grey studio. Water, when set, takes over the sky.
    /// </summary>
    public void Sky(in SkySettings settings)
    {
        SkyChecks.Check(settings);
        SkySettings = settings;
    }

    /// <summary>Puts the whole view underwater.</summary>
    public void Water(in UnderwaterSettings settings) => WaterSettings = settings;

    /// <summary>
    /// Lets water stand at <paramref name="level"/>, a height in metres, on every surface whose material asks for
    /// puddles. Whatever lies below it, counting the material's height map so hollows fill first, turns into a rippled
    /// mirror that darkens as it deepens, and for <paramref name="band"/> metres above it the surface is damp: darker
    /// and smoother at the waterline, dry at the band's top. <see cref="GraphicsSurfaces.Puddles"/> turns it off. See
    /// docs/rendering.md.
    /// </summary>
    public void Puddles(float level, float band = Rendition.PuddleSettings.DefaultBand) =>
        Puddles(level, band, 0f);

    /// <summary>Also sets how strongly raindrops disturb standing water, from zero to one.</summary>
    public void Puddles(float level, float band, float rain)
    {
        if (!(rain >= 0f && rain <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(rain), rain, "Rain must be between zero and one.");
        }

        if (!float.IsFinite(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "The water level must be a height in metres.");
        }

        if (!(float.IsFinite(band) && band >= 0f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(band), band, "The damp band above the water must be 0 or more metres, and 0 leaves no damp band.");
        }

        PuddleSettings = new PuddleSettings(level, band) { Rain = rain };
    }

    /// <summary>
    /// Mirrors the scene in the flat, level plane at <paramref name="height"/> metres, such as a wet floor or a calm
    /// pool: surfaces lying in it that face up and are smooth enough show the scene from a camera mirrored under the
    /// plane, so they reflect what is off screen or hidden too, blurred by their roughness. Puddles set the plane at
    /// their level by themselves; this takes over from them. <see cref="GraphicsLighting.PlanarReflections"/> turns it
    /// off. See docs/rendering.md.
    /// </summary>
    public void ReflectionPlane(float height)
    {
        CheckPlaneHeight(height);
        ReflectionPlaneSettings = new ReflectionPlane(height);
    }

    /// <summary>
    /// Captures only opaque materials marked <see cref="SurfaceFeatures.ReflectionSource"/> into a planar reflection
    /// for custom transparent shaders. The texture keeps the viewport aspect ratio and is refreshed whenever the
    /// camera moves or zooms. Call each frame the capture is needed. This takes over from the standard mirror.
    /// <paramref name="region"/>, when given, draws only the part of the screen the surfaces that read it cover, and
    /// leaves out what reflects outside it; see <see cref="Rendition.PlanarRegion"/>.
    /// </summary>
    public void CaptureReflectionSources(float height, int textureHeight, int refreshInterval = 1,
        PlanarRegion? region = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(textureHeight, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(refreshInterval, 1);
        CheckPlaneHeight(height);
        if (region is { } part && !(part.Width > 0f && part.Height > 0f
            && part.X >= 0f && part.Y >= 0f && part.X + part.Width <= 1.0001f && part.Y + part.Height <= 1.0001f))
        {
            throw new ArgumentOutOfRangeException(nameof(region), region,
                "The region must lie inside the screen, in fractions from 0 to 1, and have a size.");
        }

        ReflectionPlaneSettings = new ReflectionPlane(height)
        {
            SourceCaptureHeight = textureHeight,
            RefreshInterval = refreshInterval,
            Region = region,
        };
    }

    /// <summary>
    /// Takes a picture of the lit scene straight down this frame, for the game's compute shaders: the opaque surfaces
    /// marked <see cref="SurfaceFeatures.OverheadSource"/> inside <paramref name="capture"/>'s rectangle and heights,
    /// drawn through their own shaders and lit by the suns and the point and spot lights, but not the sky. A compute
    /// shader reads it the frame after as the <c>sampler2D</c> it names <c>overheadCapture</c>: the colour each surface
    /// sends up, and in alpha how high it stands over the capture's bottom, 0 where nothing was drawn. Call it in each
    /// frame that needs a picture. See docs/rendering.md.
    /// </summary>
    public void CaptureFromAbove(in OverheadCapture capture)
    {
        capture.Check();
        OverheadCaptureSettings = capture;
    }

    private static void CheckPlaneHeight(float height)
    {
        if (!float.IsFinite(height))
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "The reflection plane's height must be a number of metres.");
        }
    }

    /// <summary>
    /// Lets the wind blow along the ground towards <paramref name="direction"/>, swaying every surface whose material
    /// asks for it, and its shadow with it. <paramref name="strength"/> is how far, in metres, it leans the tip of grass
    /// 1 m tall at a gust's peak: 0.1 is a breeze, 0.35 a fresh wind and 1 a gale. Gusts roll across the ground
    /// downwind; <paramref name="gustiness"/> runs from 0 for a steady wind to 1 for one that drops to a fifth of its
    /// strength between them. <see cref="GraphicsSurfaces.Wind"/> turns it off. See docs/rendering.md.
    /// </summary>
    public void Wind(Vector3 direction, float strength, float gustiness = Rendition.WindSettings.DefaultGustiness)
    {
        if (!(float.IsFinite(direction.X) && float.IsFinite(direction.Y) && float.IsFinite(direction.Z)))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "The wind's direction must be finite.");
        }

        if (!(float.IsFinite(strength) && strength >= 0f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(strength), strength, "The wind's strength must be 0 or more metres, and 0 is a calm.");
        }

        if (strength > 0f && direction.X * direction.X + direction.Z * direction.Z < 1e-12f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(direction), direction, "The wind must blow along the ground, so its direction needs some x or z.");
        }

        if (!(gustiness is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(gustiness), gustiness, "The wind's gustiness must be from 0 for steady to 1 for gusty.");
        }

        WindSettings = new WindSettings(direction, strength, gustiness);
    }

    /// <summary>Forgets the last frame's surroundings as a frame starts.</summary>
    internal void Clear()
    {
        WaterSettings = default;
        PuddleSettings = null;
        ReflectionPlaneSettings = null;
        OverheadCaptureSettings = null;
        WindSettings = null;
        SkySettings = null;
        BackgroundRadiance = null;
    }

    // The sky's brightness, its haze and how clear a physical sky is.
}
