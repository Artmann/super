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
internal sealed class Boids
{
    private const int MaxNeighbours = 14;
    private const float SeparationWeight = 3.2f;
    private const float AlignmentWeight = 1.3f;
    private const float CohesionWeight = 0.9f;
    private const float TargetWeight = 0.35f;
    private const float MaxTurn = 7f; // Metres per second per second.
    private const int FishPerBatch = 256;
    public const float StrokesPerMetre = 2.4f;

    private readonly World _world;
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

    public Boids(World world, ReefSettings settings, RandomStream random, int schoolCount)
    {
        _world = world;
        _settings = settings;
        _targets = new SchoolTargets(settings, random, schoolCount);
        _bounds = new ReefBounds(settings);

        int fish = settings.Species.Sum(species => species.Count);
        _pushes = new Vector3[fish];
        _species = new int[fish];
        _fish = new Neighbour[fish];
        _near = new Neighbour[fish];
        _grid = new NeighbourGrid(settings.Radius, settings.SurfaceHeight, fish);
        _steerBatch = SteerBatch;
    }

    public void Update(float seconds)
    {
        int count = Gather();
        _targets.Move(_world);

        _fishThisTick = count;
        Parallel.For(0, (count + FishPerBatch - 1) / FishPerBatch, _steerBatch);
        MoveFish(seconds);
    }

    /// <summary>
    /// Copies every fish into the arrays the steering reads and into the grid, then lays them out in the grid's order so a
    /// fish reads its neighbours side by side, and gives how many there are.
    /// </summary>
    private int Gather()
    {
        _grid.Clear();
        int count = 0;
        foreach (var row in _world.Query<Transform, Velocity, Fish>())
        {
            _fish[count] = new Neighbour(row.First.Position, row.Second.Value, row.Third.School);
            _species[count] = row.Third.Species;
            _grid.Add(count, row.First.Position);
            count++;
        }

        _grid.Sort();
        var order = _grid.Order;
        for (int place = 0; place < order.Length; place++)
        {
            _near[place] = _fish[order[place]];
        }

        return count;
    }

    /// <summary>Turns each fish by its push, within its species' speeds, and moves it on, in order.</summary>
    private void MoveFish(float seconds)
    {
        int index = 0;
        foreach (var row in _world.Query<Transform, Velocity, Fish, Swim>())
        {
            var species = _settings.Species[row.Third.Species];
            var push = _pushes[index];
            float length = push.Length();
            if (length > MaxTurn)
            {
                push *= MaxTurn / length;
            }

            var velocity = row.Second.Value + push * seconds;
            float speed = velocity.Length();
            float limited = Math.Clamp(speed, species.MinSpeed, species.MaxSpeed);
            velocity = speed > 0f ? velocity * (limited / speed) : Vector3.UnitZ * limited;

            row.Second.Value = velocity;
            row.First = Transform.Facing(_bounds.Keep(row.First.Position + velocity * seconds), velocity / limited, species.Length);
            row.Fourth.Phase += limited * seconds * StrokesPerMetre / species.Length;
            index++;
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
