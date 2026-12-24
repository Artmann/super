using System.Numerics;

namespace Super;

/// <summary>Persistent targets on one pose, evaluated after the manual joint turns.</summary>
internal sealed class PoseIk
{
    private readonly List<PoseReach> _reaches = [];
    private readonly List<ChainReach> _chains = [];
    private readonly List<PoseLook> _looks = [];
    private FootPlacement? _feet;

    internal void Draw(DebugDraw draw, Matrix4x4 world, float size)
    {
        foreach (var reach in _reaches)
        {
            draw.Sphere(Vector3.Transform(reach.Target, world), size, Color.Red, SkeletonDebug.Look);
            if (reach.Options.Pole is { } pole)
            {
                draw.Sphere(Vector3.Transform(pole, world), size, Color.Blue, SkeletonDebug.Look);
            }
        }

        foreach (var chain in _chains)
        {
            draw.Sphere(Vector3.Transform(chain.Target, world), size, Color.Red, SkeletonDebug.Look);
        }

        foreach (var look in _looks)
        {
            draw.Sphere(Vector3.Transform(look.Target, world), size, Color.Green, SkeletonDebug.Look);
        }
    }

    internal int Version { get; private set; }
    internal bool Active => _looks.Count > 0 || _reaches.Count > 0 || _chains.Count > 0 || _feet is not null;

    internal void Clear()
    {
        _reaches.Clear();
        _looks.Clear();
        _chains.Clear();
        _feet = null;
        Version++;
    }

    internal void Solve(SkeletonSpace space, Matrix4x4 fromModel, Quaternion rootTurn)
    {
        foreach (var look in _looks)
        {
            space.Look(look.Chain, Vector3.Transform(look.Target, fromModel), look.Weight, look.MaxAngle);
        }

        foreach (var chain in _chains)
        {
            chain.Chain.Solve(space, Vector3.Transform(chain.Target, fromModel), chain.Solver, chain.Weight);
        }

        _feet?.Solve(space, fromModel, rootTurn);
        foreach (var reach in _reaches)
        {
            space.Reach(reach.Bones, reach.Point, reach.Weight, Vector3.Transform(reach.Target, fromModel),
                reach.Options.InSkeleton(fromModel, rootTurn));
        }
    }

    /// <summary>
    /// Turns a chain to look at a target in the model's space, taking away any look the chain had. A weight of 0
    /// leaves it with none. The pose checks the chain and the numbers.
    /// </summary>
    internal void Look(GazeJoints look, Vector3 target, float weight, float maxAngle)
    {
        // A loop, not RemoveAll, since a look is set every frame and its lambda would allocate.
        for (int i = _looks.Count - 1; i >= 0; i--)
        {
            if (_looks[i].Chain == look)
            {
                _looks.RemoveAt(i);
            }
        }

        if (weight > 0f)
        {
            _looks.Add(new PoseLook(look, target, weight, maxAngle));
        }

        Version++;
    }

    /// <summary>
    /// Bends a limb towards a goal in the model's space, taking away any reach the limb had.
    /// A weight of 0 leaves it with none. The pose checks the limb and the numbers.
    /// </summary>
    internal void Reach(LimbJoints limb, Vector3 goal, float weight, Vector3 point, ReachOptions options)
    {
        for (int i = _reaches.Count - 1; i >= 0; i--)
        {
            if (_reaches[i].Bones == limb)
            {
                _reaches.RemoveAt(i);
            }
        }

        if (weight > 0f)
        {
            _reaches.Add(new PoseReach(limb, goal, weight, point, options));
        }

        Version++;
    }

    internal void Plant(FootPlacement? placement)
    {
        _feet = placement;
        Version++;
    }

    internal void Chain(ChainReach reach)
    {
        for (int i = _chains.Count - 1; i >= 0; i--)
        {
            if (_chains[i].Chain == reach.Chain)
            {
                _chains.RemoveAt(i);
            }
        }

        if (reach.Weight > 0)
        {
            _chains.Add(reach);
        }

        Version++;
    }

    private readonly record struct PoseReach(LimbJoints Bones, Vector3 Target, float Weight, Vector3 Point, ReachOptions Options);

    private readonly record struct PoseLook(GazeJoints Chain, Vector3 Target, float Weight, float MaxAngle);
}
