using System.Numerics;

namespace Super;

/// <summary>
/// An emitter's nodes sorted into the stages every particle runs through: start speeds, the
/// forces folded into one drag and one steady pull, the floor, motions, then looks. Each node
/// keeps the salt that keeps its dice its own.
/// </summary>
internal sealed class ParticleStages
{
    private readonly (SpeedNode Node, uint Salt)[] _speeds;
    private readonly (MotionNode Node, uint Salt)[] _motions;
    private readonly (LookNode Node, uint Salt)[] _looks;
    private readonly (GravityNode Node, uint Salt)[] _unevenPulls;
    private readonly FloorNode? _floor;
    private readonly float _drag;
    private readonly Vector3 _pull;

    // A bounce is found by halving the time to it this often, and a particle bounces this
    // many times at most before it lies still: more than anyone can count in a puff.
    private const int BounceSteps = 24;
    private const int MostBounces = 8;

    // A particle leaving the floor slower than this, in metres per second, lies still.
    private const float RestSpeed = 0.05f;

    public ParticleStages(ParticleNode[] nodes)
    {
        _speeds = Salted<SpeedNode>(nodes);
        _motions = Salted<MotionNode>(nodes);
        _looks = Salted<LookNode>(nodes);
        _unevenPulls = [.. Salted<GravityNode>(nodes).Where(pull => pull.Node.Spread > 0f)];
        _floor = nodes.OfType<FloorNode>().LastOrDefault();
        var wind = Vector3.Zero;
        foreach (var node in nodes)
        {
            switch (node)
            {
                case DragNode drag:
                    _drag += drag.PerSecond;
                    break;
                case GravityNode gravity:
                    _pull += gravity.Pull;
                    break;
                case WindNode w:
                    wind += w.Velocity;
                    break;
            }
        }

        // Drag pulls a particle's speed towards the air's, which is the same as a steady
        // push of drag times the wind's speed.
        _pull += wind * _drag;
    }

    /// <summary>The nodes of one stage in the order they were added, each with a salt from its place among all the nodes.</summary>
    private static (T Node, uint Salt)[] Salted<T>(ParticleNode[] nodes)
        where T : ParticleNode
    {
        var staged = new List<(T, uint)>();
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i] is T node)
            {
                staged.Add((node, SaltOf(i)));
            }
        }

        return [.. staged];
    }

    /// <summary>The salt of the node at this place among all the nodes, clear of the shape's and the count's.</summary>
    public static uint SaltOf(int place) => (uint)(place + 2) * 64;

    /// <summary>
    /// Where a particle is in the world <paramref name="age"/> seconds after its birth: thrown from
    /// its start by the speeds, slowed and pulled by the forces, bounced off the floor, then moved
    /// by the motions in turn.
    /// </summary>
    public Vector3 PositionAt(uint particle, float age, Vector3 local, Vector3 outward, in ParticlePlacement placement)
    {
        var velocity = Vector3.Zero;
        foreach (var (node, salt) in _speeds)
        {
            velocity += node.Speed(new ParticleDice(particle, salt), outward);
        }

        var pull = _pull;
        foreach (var (node, salt) in _unevenPulls)
        {
            pull += node.Pull * (node.Spread * new ParticleDice(particle, salt).Signed(0));
        }

        var flight = new Flight(Vector3.Transform(local, placement.ToWorld), Vector3.TransformNormal(velocity, placement.ToWorld), pull, _drag);
        if (_floor is null)
        {
            return Moved(particle, age, flight.PositionAfter(age), placement);
        }

        // A particle born under the floor starts on it, and a motion can't push one back under.
        float floor = placement.ToWorld.Translation.Y + _floor.Height;
        var position = Moved(particle, age, Bounced(flight with { Start = flight.Start with { Y = Math.Max(flight.Start.Y, floor) } }, age, floor), placement);
        position.Y = Math.Max(position.Y, floor);
        return position;
    }

    private Vector3 Moved(uint particle, float age, Vector3 position, in ParticlePlacement placement)
    {
        foreach (var (node, salt) in _motions)
        {
            position = node.Move(new ParticleDice(particle, salt), age, position, placement.MotionCentre);
        }

        return position;
    }

    /// <summary>
    /// Where a flight is after this long over a floor at this height in the world. Nothing is
    /// kept from frame to frame, so every bounce up to now is found again: the flight is below
    /// the floor from the moment it lands, which halving the time finds, and from there a new
    /// flight starts with its speed turned back up.
    /// </summary>
    private Vector3 Bounced(Flight flight, float age, float floor)
    {
        for (int bounce = 0; bounce < MostBounces; bounce++)
        {
            var end = flight.PositionAfter(age);
            if (end.Y >= floor)
            {
                return end;
            }

            float before = 0f;
            float after = age;
            for (int step = 0; step < BounceSteps; step++)
            {
                float middle = 0.5f * (before + after);
                if (flight.PositionAfter(middle).Y >= floor)
                {
                    before = middle;
                }
                else
                {
                    after = middle;
                }
            }

            var landed = flight.PositionAfter(before);
            var speed = flight.VelocityAfter(before);
            var away = new Vector3(speed.X * (1f - _floor!.Friction), -speed.Y * _floor.Bounce, speed.Z * (1f - _floor.Friction));
            landed.Y = floor;
            if (away.Y < RestSpeed)
            {
                return Slid(landed, away, flight.Pull, age - before);
            }

            flight = flight with { Start = landed, Velocity = away };
            age -= before;
        }

        return flight.Start;
    }

    /// <summary>
    /// Where a particle with no bounce left is after sliding this long from where it landed. The
    /// floor's friction times the pull down slows it evenly, so it goes v t - a t² / 2 and stops
    /// after v / a. Without friction or a pull down it never slows.
    /// </summary>
    private Vector3 Slid(Vector3 landed, Vector3 away, Vector3 pull, float seconds)
    {
        var along = new Vector3(away.X, 0f, away.Z);
        float speed = along.Length();
        float slowing = _floor!.Friction * Math.Max(-pull.Y, 0f);
        if (speed < 1e-6f)
        {
            return landed;
        }

        float time = slowing > 0f ? Math.Min(seconds, speed / slowing) : seconds;
        return landed + along * ((time - 0.5f * slowing * time * time / speed));
    }

    /// <summary>
    /// A thrown particle's flight: drag slowing the start speed while a steady force pulls. In
    /// closed form the travel is v (1 - e^-kt) / k, and the pull's share is g (t - that) / k.
    /// </summary>
    private readonly record struct Flight(Vector3 Start, Vector3 Velocity, Vector3 Pull, float Drag)
    {
        public Vector3 PositionAfter(float seconds)
        {
            if (Drag > 0f)
            {
                float travelled = (1f - MathF.Exp(-Drag * seconds)) / Drag;
                return Start + Velocity * travelled + Pull * ((seconds - travelled) / Drag);
            }

            return Start + Velocity * seconds + Pull * (0.5f * seconds * seconds);
        }

        public Vector3 VelocityAfter(float seconds)
        {
            if (Drag > 0f)
            {
                float kept = MathF.Exp(-Drag * seconds);
                return Velocity * kept + Pull * ((1f - kept) / Drag);
            }

            return Velocity + Pull * seconds;
        }
    }

    /// <summary>
    /// How a particle looks at this age and fraction of its life: the looks in turn, starting
    /// from one metre wide, white and solid, turned by <paramref name="rotation"/>.
    /// </summary>
    public ParticleLook AppearanceAt(uint particle, float age, float life, float rotation)
    {
        var look = new ParticleLook { Size = 1f, Color = Vector3.One, Opacity = 1f, Rotation = rotation };
        foreach (var (node, salt) in _looks)
        {
            node.Apply(new ParticleDice(particle, salt), age, life, ref look);
        }

        return look;
    }
}
