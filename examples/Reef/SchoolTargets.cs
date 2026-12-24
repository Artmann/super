using System.Numerics;
using Super;

namespace Reef;

/// <summary>A school, and the spot in the open water it's heading for.</summary>
internal record struct School(int Number, Vector3 Target);

/// <summary>Where the random numbers that pick the schools' targets have got to. In the world, so the same world always picks the same.</summary>
internal record struct SchoolDice(RandomState State);

/// <summary>Where each school is heading: a spot in the open water, picked again once the school gets there.</summary>
internal sealed class SchoolTargets(ReefSettings settings, RandomStream random)
{
    private const float TargetReached = 8f;

    // What the world says this tick, copied out for the fish to read from every core.
    private Vector3[] _targets = [];
    private Entity[] _schools = [];

    /// <summary>Puts <paramref name="count"/> schools in the world, each heading somewhere, and the dice that pick where they head next.</summary>
    public static void Spawn(World world, ReefSettings settings, RandomStream random, int count)
    {
        for (int i = 0; i < count; i++)
        {
            world.Spawn(new School(i, Pick(settings, random)));
        }

        world.Spawn(new SchoolDice(random.State));
    }

    /// <summary>Which way <paramref name="school"/>'s target is from <paramref name="position"/>, as a unit vector, or zero when it's there.</summary>
    public Vector3 Toward(int school, Vector3 position)
    {
        var toTarget = _targets[school] - position;
        float length = toTarget.Length();
        return length > 0.001f ? toTarget / length : Vector3.Zero;
    }

    /// <summary>
    /// Reads where the schools are heading. A school heads somewhere new on reaching its goal, using the first member as
    /// its stand-in, and the fish steer for the new spot at once.
    /// </summary>
    public void Move(ReadOnlyWorld world, Changes changes)
    {
        Read(world);
        random.State = world.Only<SchoolDice>().State;
        bool rolled = false;
        Span<bool> checkedSchool = stackalloc bool[_targets.Length];
        foreach (var row in world.Query<Transform, Fish>())
        {
            int school = row.Second.School;
            if (checkedSchool[school])
            {
                continue;
            }

            checkedSchool[school] = true;
            if (Vector3.DistanceSquared(row.First.Position, _targets[school]) < TargetReached * TargetReached)
            {
                _targets[school] = Pick(settings, random);
                changes.Set(_schools[school], new School(school, _targets[school]));
                rolled = true;
            }
        }

        if (rolled)
        {
            changes.Set(world.Single<SchoolDice>(), new SchoolDice(random.State));
        }
    }

    private void Read(ReadOnlyWorld world)
    {
        int count = world.Count<School>();
        if (_targets.Length != count)
        {
            _targets = new Vector3[count];
            _schools = new Entity[count];
        }

        foreach (var row in world.Query<School>())
        {
            _targets[row.First.Number] = row.First.Target;
            _schools[row.First.Number] = row.Entity;
        }
    }

    /// <summary>A spot in the open water, clear of the seabed and the surface, for a school to head for.</summary>
    public static Vector3 Pick(ReefSettings settings, RandomStream random)
    {
        var spot = random.InsideCircle(settings.Radius * 0.8f);
        float ground = Seabed.Height(spot.X, spot.Y);
        return new Vector3(spot.X, random.Between(ground + 4f, settings.SurfaceHeight - 5f), spot.Y);
    }
}
