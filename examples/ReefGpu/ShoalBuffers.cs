using System.Numerics;
using System.Runtime.InteropServices;
using Reef;
using Super;

namespace ReefGpu;

/// <summary>
/// The buffers the shoal's compute shaders read and write, by the names shoal_common.glsl gives them. The fish, their
/// kinds and the water are written once; the schools' targets whenever one moves on.
/// </summary>
internal sealed class ShoalBuffers
{
    /// <summary>How wide a grid cell is, in metres: at least the furthest any fish sees. Cell in shoal_common.glsl.</summary>
    public const float Cell = 5f;

    /// <summary>The most fish a cell holds. Fish past it still swim, but the others in their cell don't see them.</summary>
    public const int CellCapacity = 48;

    private const int NeighbourSize = 32; // A fish as its neighbours see it: Neighbour in shoal_common.glsl.
    private const int PlacingSize = 80; // A Placing in placings.glsl.

    private readonly ShaderBuffer _fish;
    private readonly ShaderBuffer _snapshot;
    private readonly ShaderBuffer _species;
    private readonly ShaderBuffer _schools;
    private readonly ShaderBuffer _water;
    private readonly ShaderBuffer _cellCounts;
    private readonly ShaderBuffer _cells;

    /// <summary>Buffers for <paramref name="fish"/>, in the order given, swimming in <paramref name="settings"/>' water.</summary>
    public ShoalBuffers(ReefSettings settings, StartingFish[] fish, int schools)
    {
        int columns = (int)(settings.Radius * 2f / Cell) + 3;
        int layers = (int)(settings.SurfaceHeight / Cell) + 3;
        CellCount = columns * columns * layers;
        int slots = Math.Max(1, fish.Length);

        _fish = new ShaderBuffer(slots * FishGpu.Size);
        _snapshot = new ShaderBuffer(slots * NeighbourSize);
        _species = new ShaderBuffer(Math.Max(1, settings.Species.Count) * SpeciesGpu.Size);
        _schools = new ShaderBuffer(Math.Max(1, schools) * 16);
        _water = new ShaderBuffer(WaterGpu.Size);
        _cellCounts = new ShaderBuffer(CellCount * sizeof(uint));
        _cells = new ShaderBuffer(CellCount * CellCapacity * sizeof(uint));
        Placings = new ShaderBuffer(slots * PlacingSize);

        _fish.Write<FishGpu>(0, fish.Select(start => new FishGpu(start)).ToArray());
        _species.Write<SpeciesGpu>(0, settings.Species.Select(kind => new SpeciesGpu(kind)).ToArray());
        _water.Write<WaterGpu>(0, [new WaterGpu(settings.Radius, settings.SurfaceHeight, columns, layers, (uint)fish.Length)]);
    }

    /// <summary>How many cells the grid has.</summary>
    public int CellCount { get; }

    /// <summary>Where each fish is drawn, as the steering left it.</summary>
    public ShaderBuffer Placings { get; }

    public void WriteTargets(ReadOnlySpan<Vector4> targets) => _schools.Write(0, targets);

    /// <summary>Hands every buffer to this frame's compute shaders.</summary>
    public void Bind(ViewShaderInputs inputs)
    {
        inputs.Buffer("fish", _fish);
        inputs.Buffer("snapshot", _snapshot);
        inputs.Buffer("species", _species);
        inputs.Buffer("schools", _schools);
        inputs.Buffer("water", _water);
        inputs.Buffer("cellCounts", _cellCounts);
        inputs.Buffer("cells", _cells);
        inputs.Buffer("placings", Placings);
    }

    /// <summary>One fish: Fish in shoal_common.glsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct FishGpu(StartingFish start)
    {
        public const int Size = 48;

        public readonly Vector3 Position = start.Position;
        public readonly uint Species = (uint)start.Species;
        public readonly Vector3 Velocity = start.Velocity;
        public readonly uint School = (uint)start.School;
        public readonly Vector4 Phase = new(start.Phase, 0f, 0f, 0f);
    }

    /// <summary>One kind of fish: Kind in shoal_common.glsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SpeciesGpu(Species species)
    {
        public const int Size = 32;

        public readonly float Length = species.Length;
        public readonly float MinSpeed = species.MinSpeed;
        public readonly float MaxSpeed = species.MaxSpeed;
        public readonly float Personal = species.Personal;
        public readonly float Sight = species.Sight;
        public readonly Vector3 Unused = Vector3.Zero;
    }

    /// <summary>The water and the grid: Water in shoal_common.glsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct WaterGpu(float radius, float surface, int columns, int layers, uint fish)
    {
        public const int Size = 32;

        public readonly float Radius = radius;
        public readonly float Surface = surface;
        public readonly int Columns = columns;
        public readonly int Layers = layers;
        public readonly uint Fish = fish;
        public readonly int CellCapacity = ShoalBuffers.CellCapacity;
        public readonly Vector2 Unused = Vector2.Zero;
    }
}
