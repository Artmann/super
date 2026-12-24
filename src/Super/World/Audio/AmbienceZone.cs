using System.Globalization;
using System.Numerics;

namespace Super;

/// <summary>
/// Plays an entity's <see cref="Ambience"/> only near a place: a box or a sphere, placed and turned by the entity's
/// <see cref="Transform"/>, or round the world's origin without one. The camera hears it in full inside, less and less
/// over <see cref="Fade"/> metres outside, and not at all beyond. A zone of higher <see cref="Priority"/> quiets the
/// ones under it, and the ambiences with no zone, as much as it's heard itself, so a cabin can quiet the forest round
/// it. Make one with <see cref="Box"/> or <see cref="Sphere"/>.
/// </summary>
public readonly record struct AmbienceZone
{
    /// <summary>The box's size along its own x, y and z, in metres. Zero for a sphere.</summary>
    public Vector3 Size { get; private init; }

    /// <summary>The sphere's radius, in metres. Zero for a box.</summary>
    public float Radius { get; private init; }

    /// <summary>Whether it's a sphere rather than a box.</summary>
    public bool IsSphere { get; private init; }

    /// <summary>How far outside the shape, in metres, it fades to nothing. 0 cuts it off at the edge.</summary>
    public float Fade { get; private init; }

    /// <summary>Zones of a higher priority quiet the ones under it. Ambiences without a zone count as priority 0.</summary>
    public int Priority { get; init; }

    /// <summary>A box this big, in metres, centred on the entity, fading over <paramref name="fade"/> metres.</summary>
    public static AmbienceZone Box(Vector3 size, float fade)
    {
        if (!(size.X >= 0f && size.Y >= 0f && size.Z >= 0f) || !float.IsFinite(size.X + size.Y + size.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, string.Create(CultureInfo.InvariantCulture, $"An ambience zone's size must be 0 or more on each side, not {size}."));
        }

        return new AmbienceZone { Size = size, Fade = CheckedFade(fade) };
    }

    /// <summary>A sphere of this radius, in metres, round the entity, fading over <paramref name="fade"/> metres.</summary>
    public static AmbienceZone Sphere(float radius, float fade)
    {
        if (!(radius >= 0f) || !float.IsFinite(radius))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, string.Create(CultureInfo.InvariantCulture, $"An ambience zone's radius must be 0 or more, not {radius}."));
        }

        return new AmbienceZone { Radius = radius, IsSphere = true, Fade = CheckedFade(fade) };
    }

    private static float CheckedFade(float fade)
    {
        if (!(fade >= 0f) || !float.IsFinite(fade))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, string.Create(CultureInfo.InvariantCulture, $"An ambience zone's fade must be 0 or more, not {fade}."));
        }

        return fade;
    }
}

/// <summary>How much of each zone's ambience the camera hears.</summary>
internal static class AmbienceZoneWeights
{
    /// <summary>
    /// The entity's zone's priority and how much of it the camera hears, before the zones above quiet it. An entity
    /// with no zone is heard everywhere.
    /// </summary>
    public static (int Priority, float Weight) Of(World world, Entity entity, Vector3 listener, float blend)
    {
        if (!world.Has<AmbienceZone>(entity))
        {
            return (0, 1f);
        }

        AmbienceZone zone = world.Get<AmbienceZone>(entity);
        Vector3 position = Vector3.Zero;
        Quaternion rotation = Quaternion.Identity;
        if (world.Has<Transform>(entity) && !Matrix4x4.Decompose(WorldFrame.WorldMatrix(world, entity, blend), out _, out rotation, out position))
        {
            // A zero scale leaves no turn to find, so the zone keeps the world's axes.
            rotation = Quaternion.Identity;
        }

        return (zone.Priority, Weight(zone, position, rotation, listener));
    }

    /// <summary>
    /// 1 inside the zone placed at <paramref name="position"/> and turned by <paramref name="rotation"/>, falling in a
    /// straight line to 0 at its fade's far edge, measured from the nearest point of the shape.
    /// </summary>
    public static float Weight(in AmbienceZone zone, Vector3 position, Quaternion rotation, Vector3 listener)
    {
        Vector3 local = Vector3.Transform(listener - position, Quaternion.Inverse(rotation));
        float outside = zone.IsSphere
            ? MathF.Max(local.Length() - zone.Radius, 0f)
            : Vector3.Max(Vector3.Abs(local) - zone.Size / 2f, Vector3.Zero).Length();
        if (outside <= 0f)
        {
            return 1f;
        }

        return zone.Fade > 0f ? MathF.Max(1f - outside / zone.Fade, 0f) : 0f;
    }

    /// <summary>
    /// Quiets each zone by the loudest zone of a higher priority: one heard at three quarters leaves a quarter of the
    /// ones under it. The zones above are taken as heard before any quieting, so the order doesn't matter.
    /// </summary>
    public static void Mute(Span<(int Priority, float Weight)> zones)
    {
        Span<float> above = zones.Length <= 64 ? stackalloc float[zones.Length] : new float[zones.Length];
        for (int i = 0; i < zones.Length; i++)
        {
            above[i] = 0f;
            foreach (var other in zones)
            {
                if (other.Priority > zones[i].Priority)
                {
                    above[i] = MathF.Max(above[i], other.Weight);
                }
            }
        }

        for (int i = 0; i < zones.Length; i++)
        {
            zones[i].Weight *= 1f - above[i];
        }
    }
}
