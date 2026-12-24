using System.Numerics;
using Super;

namespace Reef;

/// <summary>
/// Schooling. Each fish looks only at nearby fish: it keeps its distance, matches their
/// heading and drifts towards their middle. A grid finds the neighbours, so the cost
/// grows with the number of fish rather than with its square. The grid and its arrays
/// are allocated once. Fish decide on all cores from the same snapshot, then move in
/// order, so the result doesn't depend on how the work was shared out.
/// </summary>
internal sealed class Boids : IChangeSystem
{
    private const int MaxNeighbours = 14;
    private const float SeparationWeight = 3.2f;
    private const float AlignmentWeight = 1.3f;
    private const float CohesionWeight = 0.9f;
    private const float TargetWeight = 0.35f;
    private const int FishPerBatch = 256;

    private readonly ReefSettings _settings;
    private readonly SchoolTargets _targets;
    private readonly ReefBounds _bounds;
    private readonly NeighbourGrid _grid;
    private readonly Vector3[] _pushes;
    private readonly int[] _species;

    // The fish as the query gives them, then laid out in the grid's order.
    private readonly Neighbour[] _fish;
    private readonly Neighbour[] _near;
    private readonly Action<int> _steerBatch;
    private int _fishThisTick;

    public Boids(ReefSettings settings, GameRandom random)
    {
        _settings = settings;
        _targets = new SchoolTargets(settings, random.Stream("schools"));
        _bounds = new ReefBounds(settings);

        int fish = settings.Species.Sum(species => species.Count);
        _pushes = new Vector3[fish];
        _species = new int[fish];
        _fish = new Neighbour[fish];
        _near = new Neighbour[fish];
        _grid = new NeighbourGrid(settings.Radius, settings.SurfaceHeight, fish);
        _steerBatch = SteerBatch;
    }

    public Effects Effects { get; } = new Effects().Sets<Velocity>().Sets<Transform>().Sets<Swim>().Sets<School>().Sets<SchoolDice>();

    /// <summary>How every fish should move this tick, and where the schools that got to their goals head next.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        int count = Gather(world);
        _targets.Move(world, changes);

        _fishThisTick = count;
        Parallel.For(0, (count + FishPerBatch - 1) / FishPerBatch, _steerBatch);
        MoveFish(world, changes, time.TickSeconds);
        return changes;
    }

    /// <summary>
    /// Copies every fish into the arrays the steering reads and into the grid, then lays them out in the grid's order so a
    /// fish reads its neighbours side by side, and gives how many there are.
    /// </summary>
    private int Gather(ReadOnlyWorld world)
    {
        _grid.Clear();
        int count = 0;
        foreach (var chunk in world.Chunks<Transform, Velocity, Fish>())
        {
            var transforms = chunk.Read<Transform>();
            var velocities = chunk.Read<Velocity>();
            var fish = chunk.Read<Fish>();
            for (int i = 0; i < chunk.Entities.Length; i++)
            {
                ref readonly var position = ref transforms[i].Position;
                _fish[count] = new Neighbour(position, velocities[i].Value, fish[i].School);
                _species[count] = fish[i].Species;
                _grid.Add(count, position);
                count++;
            }
        }

        _grid.Sort();
        var order = _grid.Order;
        for (int place = 0; place < order.Length; place++)
        {
            _near[place] = _fish[order[place]];
        }

        return count;
    }

    /// <summary>Moves every fish on by the push it decided on, a step at a time for all of them.</summary>
    private void MoveFish(ReadOnlyWorld world, Changes changes, float seconds)
    {
        int start = 0;
        foreach (var chunk in world.Chunks<Transform, Velocity, Fish, Swim>())
        {
            var fish = chunk.Read<Fish>();
            var velocities = changes.Edit<Velocity>(chunk);
            Swimming.Turn(velocities, _pushes.AsSpan(start, fish.Length), fish, _settings.Species, seconds);
            Swimming.Glide(changes.Edit<Transform>(chunk), velocities, _bounds, seconds);
            Swimming.Stroke(changes.Edit<Swim>(chunk), velocities, fish, _settings.Species, seconds);
            start += fish.Length;
        }
    }

    // Batches go through the fish in the grid's order, so the fish in a batch look at much the same neighbours.
    private void SteerBatch(int batch)
    {
        var order = _grid.Order;
        int end = Math.Min((batch + 1) * FishPerBatch, _fishThisTick);
        for (int place = batch * FishPerBatch; place < end; place++)
        {
            int fish = order[place];
            _pushes[fish] = Steer(place, _settings.Species[_species[fish]]);
        }
    }

    private Vector3 Steer(int place, Species species)
    {
        ref readonly var self = ref _near[place];
        var flock = Look(place, species);

        var push = flock.Away * SeparationWeight;
        if (flock.Schoolmates > 0)
        {
            push += (flock.Heading / flock.Schoolmates - self.Velocity) * AlignmentWeight;
            push += (flock.Middle / flock.Schoolmates - self.Position) * CohesionWeight;
        }

        push += _targets.Toward(self.School, self.Position) * species.MaxSpeed * TargetWeight;
        return push + _bounds.AvoidEdges(self.Position);
    }

    /// <summary>
    /// What the fish at <paramref name="place"/> in the grid's order sees of the others in the cells its sight reaches, up
    /// to <see cref="MaxNeighbours"/>. Cells beyond its sight hold no fish it could see, so leaving them out changes
    /// nothing but the time.
    /// </summary>
    private Flock Look(int place, Species species)
    {
        var flock = new Flock();
        Span<NeighbourGrid.Run> runs = stackalloc NeighbourGrid.Run[NeighbourGrid.MostRuns];
        int count = _grid.RunsAround(_near[place].Position, species.Sight, runs);
        for (int i = 0; i < count && flock.Seen < MaxNeighbours; i++)
        {
            LookInRun(place, runs[i], species, ref flock);
        }

        return flock;
    }

    private void LookInRun(int place, NeighbourGrid.Run run, Species species, ref Flock flock)
    {
        ref readonly var self = ref _near[place];
        float sightSquared = species.Sight * species.Sight;
        float personalSquared = species.Personal * species.Personal;
        for (int other = run.Start; other < run.End && flock.Seen < MaxNeighbours; other++)
        {
            ref readonly var near = ref _near[other];
            var offset = self.Position - near.Position;
            float squared = offset.LengthSquared();
            if (other == place || squared >= sightSquared || squared == 0f)
            {
                continue;
            }

            flock.Seen++;
            if (squared < personalSquared)
            {
                flock.Away += offset / squared;
            }

            if (near.School == self.School)
            {
                flock.Heading += near.Velocity;
                flock.Middle += near.Position;
                flock.Schoolmates++;
            }
        }
    }

    /// <summary>A fish as its neighbours see it, kept in the grid's order.</summary>
    private readonly record struct Neighbour(Vector3 Position, Vector3 Velocity, int School);

    /// <summary>The sums a fish steers by: away from those too close, and towards its schoolmates' heading and middle.</summary>
    private struct Flock
    {
        public Vector3 Away;
        public Vector3 Heading;
        public Vector3 Middle;
        public int Schoolmates;
        public int Seen;
    }
}
