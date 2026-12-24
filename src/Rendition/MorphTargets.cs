using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;

namespace Rendition;

/// <summary>How far one target at full weight moves one vertex, and turns its normal and tangent, in the mesh's own space.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MorphDelta(int Vertex, int Target, Vector3 Position, Vector3 Normal = default, Vector3 Tangent = default);

/// <summary>
/// A mesh's morph targets, also called blend shapes, such as a face's smile and blink. Only the vertices a target moves
/// are kept. A draw gives each target a weight, and its vertices move by the sum of their deltas times the weights,
/// before the skeleton moves them. See "Morph targets" in docs/design/rendition.md.
/// </summary>
public sealed class MorphTargets
{
    // A matrix holds this many numbers of a table or of a draw's weights.
    private const int PerMatrix = 16;

    /// <param name="names">Each target's name, by its number.</param>
    /// <param name="deltas">In any order, but with at most one for each vertex and target.</param>
    public MorphTargets(string[] names, MorphDelta[] deltas)
    {
        Names = names;
        Deltas = [.. deltas.OrderBy(delta => delta.Vertex).ThenBy(delta => delta.Target)];
        for (int i = 0; i < Deltas.Length; i++)
        {
            var delta = Deltas[i];
            if (delta.Vertex < 0 || delta.Target < 0 || delta.Target >= names.Length)
            {
                throw new ArgumentException($"A delta is for vertex {delta.Vertex} and target {delta.Target}, but there are {names.Length} targets.", nameof(deltas));
            }

            if (i > 0 && delta.Vertex == Deltas[i - 1].Vertex && delta.Target == Deltas[i - 1].Target)
            {
                throw new ArgumentException($"Target {names[delta.Target]} moves vertex {delta.Vertex} twice.", nameof(deltas));
            }
        }
    }

    public string[] Names { get; }

    /// <summary>What the targets move, by vertex and then by target.</summary>
    public MorphDelta[] Deltas { get; }

    /// <summary>The furthest any vertex goes with every target at full weight and all of them pulling the same way.</summary>
    internal float Reach => Deltas.Length == 0 ? 0f : Deltas.GroupBy(delta => delta.Vertex).Max(vertex => vertex.Sum(delta => delta.Position.Length()));

    /// <summary>How many matrices of the frame's bones hold the weights of this many targets, after a draw's skin matrices.</summary>
    public static int WeightMatrices(int targets) => (targets + PerMatrix - 1) / PerMatrix;

    /// <summary>
    /// The deltas as skinning.glsl reads them: for each vertex, and one past the last, where its deltas start in the
    /// table, sixteen numbers to a matrix, and then a matrix for each delta.
    /// </summary>
    internal Matrix4x4[] Table(int vertexCount)
    {
        if (Deltas.Length > 0 && Deltas[^1].Vertex >= vertexCount)
        {
            throw new ArgumentException($"A morph target moves vertex {Deltas[^1].Vertex}, but the mesh has {vertexCount}.");
        }

        int head = WeightMatrices(vertexCount + 1);
        var table = new Matrix4x4[head + Deltas.Length];
        var starts = MemoryMarshal.Cast<Matrix4x4, float>(table.AsSpan(0, head));
        int next = 0;
        for (int vertex = 0; vertex <= vertexCount; vertex++)
        {
            starts[vertex] = head + next;
            while (next < Deltas.Length && Deltas[next].Vertex == vertex)
            {
                next++;
            }
        }

        for (int i = 0; i < Deltas.Length; i++)
        {
            var (_, target, position, normal, tangent) = Deltas[i];
            table[head + i] = new Matrix4x4(
                position.X, position.Y, position.Z, target,
                normal.X, normal.Y, normal.Z, 0f,
                tangent.X, tangent.Y, tangent.Z, 0f,
                0f, 0f, 0f, 0f);
        }

        return table;
    }

    /// <summary>
    /// Writes a draw's weights after its skin matrices, which take all but the last <see cref="WeightMatrices"/> of
    /// <paramref name="bones"/>, and says in the first skin matrix where they and the <paramref name="table"/> are. A
    /// skin matrix's fourth column moves nothing, so there is room for it there.
    /// </summary>
    internal static void Write(Span<Matrix4x4> bones, int table, ReadOnlySpan<float> weights)
    {
        int joints = bones.Length - WeightMatrices(weights.Length);
        if (joints < 1)
        {
            throw new ArgumentException($"{weights.Length} weights need {WeightMatrices(weights.Length)} matrices after at least one skin matrix, not {bones.Length} in all.", nameof(bones));
        }

        bones[0].M14 = table;
        bones[0].M24 = joints;
        var numbers = MemoryMarshal.Cast<Matrix4x4, float>(bones[joints..]);
        numbers.Clear();
        weights.CopyTo(numbers);
    }
}

/// <summary>
/// Every live mesh's morph table, end to end, as each frame slot's bone buffer holds them after the frame's own bones.
/// A table keeps its place while its mesh lives, since last frame's bones name it too.
/// </summary>
internal sealed class MorphTables
{
    /// <summary>Where the tables start in a slot's bone buffer: after this frame's bones and last frame's.</summary>
    public const int First = 2 * Renderer.MaxBones;

    private readonly List<(int Start, Matrix4x4[] Table)> _tables = [];

    /// <summary>Counts the tables added, so a slot knows when its copy is old.</summary>
    public int Version { get; private set; }

    /// <summary>How many matrices the tables span.</summary>
    public int Length => _tables.Count == 0 ? 0 : _tables[^1].Start + _tables[^1].Table.Length;

    /// <summary>Puts a table in the first gap it fits, and returns where in the bone buffer it starts.</summary>
    public int Add(Matrix4x4[] table)
    {
        int start = 0;
        int at = 0;
        while (at < _tables.Count && _tables[at].Start - start < table.Length)
        {
            start = _tables[at].Start + _tables[at].Table.Length;
            at++;
        }

        _tables.Insert(at, (start, table));
        Version++;
        return First + start;
    }

    /// <summary>Gives back the place of the table that <see cref="Add"/> put at <paramref name="start"/>.</summary>
    public void Remove(int start) => _tables.RemoveAll(table => table.Start == start - First);

    /// <summary>
    /// Copies the tables into a slot's bone buffer when one was added since the slot last had them, making a larger
    /// buffer first if they won't fit. True when it did, since the slot's group must then be made again over it.
    /// </summary>
    public unsafe bool WriteTo(ref FrameSlot frame, GpuDevice gpu)
    {
        if (frame.MorphVersion == Version)
        {
            return false;
        }

        long start = (long)First * sizeof(Matrix4x4);
        long bytes = (long)Length * sizeof(Matrix4x4);
        bool grows = start + bytes > frame.Bones.Size;
        if (grows)
        {
            frame.Bones.Dispose();
            frame.Bones = CpuBuffer.Create(gpu, start + bytes, BufferUsage.Storage);
        }

        CopyTo(frame.Bones.Items<Matrix4x4>(start, Length));
        frame.Bones.Mark(start, bytes);
        frame.MorphVersion = Version;
        return grows;
    }

    /// <summary>Copies every table to its place in <paramref name="into"/>.</summary>
    public void CopyTo(Span<Matrix4x4> into)
    {
        foreach (var (start, table) in _tables)
        {
            table.CopyTo(into[start..]);
        }
    }
}

/// <summary>Giving a draw its weights, an extension of <see cref="RendererAssets"/>.</summary>
public static class RendererMorphs
{
    /// <summary>
    /// Morphs a draw of <paramref name="mesh"/>, which <see cref="RendererAssets.CreateModel"/> made with
    /// <see cref="ModelData.Morphs"/>: writes its targets' <paramref name="weights"/> after the draw's skin matrices, and
    /// points the first of those at them.
    /// </summary>
    /// <param name="bones">
    /// The draw's <see cref="DrawItem.Bones"/> in the frame's bones: its skin matrices, already written, or one identity
    /// matrix for a model with no skeleton, and then <see cref="MorphTargets.WeightMatrices"/> more for the weights.
    /// </param>
    public static void Morph(this RendererAssets assets, MeshHandle mesh, Span<Matrix4x4> bones, ReadOnlySpan<float> weights) =>
        MorphTargets.Write(bones, assets.Meshes.MorphTableOf(mesh), weights);
}
