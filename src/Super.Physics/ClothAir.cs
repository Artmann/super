using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// The air around cloth: the world's newest <see cref="Wind"/>, with the same gusts that sway grass, and still air
/// where there is none. Before each step it pushes every triangle of a sheet along its facing by how fast the air
/// crosses it, so a banner fills and flaps in a wind and slows down as it swings through still air. The push is as on a
/// flat plate, half the air's density times the fabric's <see cref="Fabric.Drag"/> times the crossing speed squared,
/// shared out over the triangle's points, and never more than enough to stop the air crossing it, so a long step can't
/// overshoot. Air meeting a triangle at a slant also lifts it across the air's path, in the plane of the air and the
/// triangle's facing, by the fabric's <see cref="Fabric.Lift"/> times the crossing speed times the speed along it: most
/// at 45 degrees, none head on or edge on. The lift never carries a point further across than the air moves.
/// </summary>
internal readonly struct ClothAir
{
    /// <summary>How fast the air moves, in metres a second, for each 1 of the wind's strength: 0.35, a fresh breeze, is 7 m/s.</summary>
    public const float SpeedPerStrength = 20f;

    /// <summary>How heavy a cubic metre of air is, in kilograms.</summary>
    public const float Density = 1.2f;

    private readonly Vector3 _downwind;
    private readonly float _speed;
    private readonly float _gustiness;

    private ClothAir(Vector3 downwind, float speed, float gustiness)
    {
        _downwind = downwind;
        _speed = speed;
        _gustiness = gustiness;
    }

    /// <summary>Whether a wind blows, so cloth must stay awake.</summary>
    public bool Blows => _speed > 0f;

    /// <summary>The air of the world's newest <see cref="Wind"/>, or still air without one.</summary>
    public static ClothAir Of(World world)
    {
        if (Newest.Of<Wind>(world) is not { } holder)
        {
            return default;
        }

        var wind = world.Get<Wind>(holder);
        var along = new Vector3(wind.Direction.X, 0f, wind.Direction.Z);
        if (!(wind.Strength > 0f) || along.LengthSquared() < 1e-12f)
        {
            return default;
        }

        return new ClothAir(Vector3.Normalize(along), wind.Strength * SpeedPerStrength, wind.Gustiness);
    }

    /// <summary>How fast the air moves at <paramref name="place"/>, <paramref name="time"/> seconds in.</summary>
    public Vector3 At(Vector3 place, float time) =>
        _speed > 0f ? _downwind * (_speed * Rendition.Passes.Wind.GustFactor(place, _downwind, _gustiness, time)) : Vector3.Zero;

    /// <summary>Pushes the sheet's free points for a step of <paramref name="seconds"/>.</summary>
    public unsafe void Push(LiveCloth live, float seconds, float time)
    {
        float drag = live.Fabric.Drag;
        float lift = live.Fabric.Lift;
        if (drag <= 0f && lift <= 0f)
        {
            return;
        }

        live.Read();
        var velocities = live.Velocities;
        for (int i = 0; i < velocities.Length; i++)
        {
            fixed (Vector3* velocity = &velocities[i])
            {
                SoftBodies.GetVertexVelocity(live.Motion, (uint)i, velocity);
            }
        }

        Array.Clear(live.Pushes);
        Array.Clear(live.Shares);
        float reach = 0.5f * Density * seconds / live.Fabric.MassPerSquareMetre;
        foreach (var face in live.Faces)
        {
            Blow(live, face, reach * drag, reach * lift, time);
        }

        for (int i = 0; i < velocities.Length; i++)
        {
            if (live.Pinned[i] || live.Shares[i] == 0)
            {
                continue;
            }

            var velocity = velocities[i] + (live.Pushes[i] / live.Shares[i]);
            SoftBodies.SetVertexVelocity(live.Motion, (uint)i, &velocity);
        }
    }

    private void Blow(LiveCloth live, in SoftBodySharedSettings.Face face, float drag, float lift, float time)
    {
        var (a, b, c) = (face.Vertex1, face.Vertex2, face.Vertex3);
        var points = live.Points;
        var across = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
        float length = across.Length();
        if (length < 1e-9f)
        {
            return;
        }

        var facing = across / length;
        var velocities = live.Velocities;
        var air = At((points[a] + points[b] + points[c]) / 3f, time) - ((velocities[a] + velocities[b] + velocities[c]) / 3f);
        float crossing = Vector3.Dot(air, facing);
        var push = facing * (MathF.Min(drag * MathF.Abs(crossing), 1f) * crossing);
        float speed = air.Length();
        if (speed > 1e-6f)
        {
            // Across the air, towards the side it presses on, as long as the air along the triangle: speed cos a.
            var aside = (facing * speed) - (air * (crossing / speed));
            push += aside * (MathF.Min(lift * speed, 1f) * crossing / speed);
        }

        Add(live, a, push);
        Add(live, b, push);
        Add(live, c, push);
    }

    private static void Add(LiveCloth live, uint point, Vector3 push)
    {
        live.Pushes[point] += push;
        live.Shares[point]++;
    }
}
