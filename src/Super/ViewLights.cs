using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// The lights of a frame, reached through <see cref="View.Lights"/>: suns, local lights, the lens flare they make, and how far and how
/// softly the shadows reach. Like the rest of a view, it holds only what this frame says.
/// </summary>
public sealed class ViewLights
{
    private readonly List<Sun> _suns = [];
    private readonly LocalLightList _lights = new();
    internal ViewLensFlare Flare { get; } = new();

    internal ViewLights()
    {
    }

    /// <summary>How wide the sun looks, in radians, unless <see cref="Shadows"/> says otherwise.</summary>
    public const float DefaultSunSize = 0.12f;

    /// <summary>The widest a sun can look, in radians. Wider would blur shadows away.</summary>
    public const float MaxSunSize = 0.5f;

    internal ReadOnlySpan<Sun> Suns => CollectionsMarshal.AsSpan(_suns);

    /// <summary>Every local light so far this frame.</summary>
    public ReadOnlySpan<LocalLight> DrawnLights => _lights.Items;

    internal float ShadowRadius { get; private set; }
    internal int ShadowCascades { get; private set; }
    internal float SunSize { get; private set; }
    internal float ShadowContact { get; private set; } = ShadowSettings.DefaultContactLength;
    internal float ShadowStrength { get; private set; } = 1f;

    /// <summary>How the frame's surfaces answer to light: the most they show, and how lights fade in daylight.</summary>
    public ViewLightResponse Response { get; } = new();

    /// <summary>
    /// Sets the lens flare: how strong it is, which ghosts, rings and streaks it is made of, and which bright lights
    /// flare besides the sun. Left alone, the sun flares with a subtle set, <see cref="LensFlareSettings.DefaultElements"/>,
    /// whenever it is on screen and not hidden. A <see cref="LensFlareSettings"/> component on an entity does the same.
    /// At most <see cref="LensFlareSettings.MaxElements"/> elements and <see cref="LensFlareSettings.MaxLights"/>
    /// lights fit. See "Lens flare" in docs/rendering.md.
    /// </summary>
    public void LensFlare(in LensFlareSettings settings) => Flare.Set(settings, nameof(settings));

    /// <summary>
    /// Makes a bright light flare this frame, such as a lamp or a muzzle flash, with the elements of
    /// <see cref="LensFlare"/>. The flare shows while the light is on screen, fades as something covers its
    /// <paramref name="radius"/> in metres, and takes its colour, so pass the light's linear colour times how bright
    /// it looks. With the lights in <see cref="LensFlareSettings.Lights"/>, at most
    /// <see cref="LensFlareSettings.MaxLights"/> flare a frame.
    /// </summary>
    public void FlareLight(Vector3 position, Vector3 color, float radius = 0.2f) =>
        Flare.Add(new LensFlareLight(position, color, radius), nameof(position));

    /// <summary>
    /// Adds a sun. The direction points from the ground towards it, and needn't be one
    /// unit long. Colors above 1 are brighter. One sun casts the shadows: the one added
    /// with <paramref name="shadows"/> set, or else the first. Marking two throws. The mode says how
    /// a bake treats it; see "Light modes" in docs/rendering.md.
    /// </summary>
    public void Sun(Vector3 direction, Vector3 color, bool shadows = false, LightMode mode = LightMode.Mixed)
    {
        LightChecks.Mode(mode, nameof(mode));

        if (shadows)
        {
            foreach (var sun in _suns)
            {
                if (sun.CastsShadows)
                {
                    throw new InvalidOperationException(
                        "Only one sun can cast shadows, and another already does this frame. Pass shadows: true to one sun only.");
                }
            }
        }

        _suns.Add(new Sun(Vector3.Normalize(direction), color, shadows, mode));
    }

    /// <summary>
    /// Adds a light that shines every way from a point, such as a candle or a torch. The key names it across frames,
    /// so its shadow stays as sharp as it moves; use a stable ID. A frame can have up to
    /// <see cref="LocalLight.MaxPerFrame"/> point and spot lights. See "Point and spot lights" in docs/rendering.md.
    /// </summary>
    public void Point(int key, in PointLight light)
    {
        _lights.Add(light.ToLocal(key), nameof(light));
    }

    /// <summary>Adds a radial tube or a one-sided rectangle or disk. The cross product of its half axes faces the lit side.</summary>
    public void Area(int key, in AreaLight light)
    {
        float width = light.Right.Length();
        float height = light.Up.Length();
        if (!(width > 0f && height > 0f && width < light.Range && height < light.Range
            && MathF.Abs(Vector3.Dot(light.Right / width, light.Up / height)) < 0.001f))
        {
            throw new ArgumentException("Area light half axes must be perpendicular, nonzero and shorter than range.", nameof(light));
        }

        if (light.Tube && light.Disk)
        {
            throw new ArgumentException("Choose either a disk or a tube.", nameof(light));
        }

        _lights.Add(new LocalLight
        {
            Key = key,
            Position = light.Position,
            AreaRight = light.Right,
            AreaUp = light.Tube ? Vector3.Zero : light.Up,
            Disk = light.Disk,
            Cookie = light.Emission,
            Radiance = light.Color,
            Range = light.Range,
            Radius = light.Tube ? height : MathF.Min(width, height) * 0.5f,
            Mode = LightMode.Realtime,
        }, nameof(light));
    }

    /// <summary>
    /// Adds a light that shines one way in a cone, such as a lantern's beam. Otherwise it's like
    /// <see cref="Point"/>, though it costs a sixth as much shadow.
    /// </summary>
    public void Spot(int key, in SpotLight light)
    {
        LightChecks.Cone(light.Direction, light.InnerAngle, light.OuterAngle, nameof(light));
        _lights.Add(light.ToLocal(key), nameof(light));
    }

    /// <summary>
    /// Sets how far around the camera's target the sharpest shadows reach, in metres,
    /// and how many maps to draw, 1 to 4. Each map covers three times the radius of the
    /// one before, so a wide world keeps sharp shadows near the camera. A radius of 0 turns
    /// the sun's shadows off for the frame, such as while the sun gives no light: no map is
    /// drawn and nothing looks one up.
    /// <paramref name="sunSize"/> is how wide the sun looks, in radians, which sets how fast
    /// its shadows blur with distance from what casts them: 0 is hard, the real sun is about
    /// 0.01, and the default of 0.12 is a soft, hazy sun.
    /// <paramref name="contact"/> is how far, in metres, each pixel looks towards the sun on screen
    /// for something touching it, which darkens the last centimetres where things meet the ground
    /// that the maps are too coarse to see. It works only inside the first map's radius; 0 turns it off.
    /// <paramref name="strength"/> sets shadow darkness from 0 (unshadowed) to 1 (fully shadowed).
    /// </summary>
    public void Shadows(float radius, int cascades = 1, float sunSize = DefaultSunSize, float contact = ShadowSettings.DefaultContactLength, float strength = 1f)
    {
        if (!(radius >= 0f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(radius), radius, "The shadow radius must be 0 or more metres, and 0 turns the sun's shadows off.");
        }

        if (cascades is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(cascades), cascades, "There can be 1 to 4 shadow cascades.");
        }

        if (!(sunSize is >= 0f and <= MaxSunSize))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sunSize), sunSize, $"The sun's size must be from 0 to {MaxSunSize.ToString(CultureInfo.InvariantCulture)} radians.");
        }

        if (!(float.IsFinite(contact) && contact >= 0f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(contact), contact, "The contact shadows' length must be 0 or more metres, and 0 turns them off.");
        }

        if (!(strength is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(strength), strength, "The shadow strength must be from 0 to 1.");
        }

        ShadowStrength = strength;
        ShadowRadius = radius;
        ShadowCascades = cascades;
        SunSize = sunSize;
        ShadowContact = contact;
    }

    /// <summary>Forgets the last frame's lights and puts the shadows back as a frame starts.</summary>
    internal void Clear()
    {
        Response.Clear();
        _suns.Clear();
        _lights.Clear();
        Flare.Clear();
        ShadowRadius = 8f;
        ShadowCascades = 1;
        SunSize = DefaultSunSize;
        ShadowContact = ShadowSettings.DefaultContactLength;
        ShadowStrength = 1f;
    }
}
