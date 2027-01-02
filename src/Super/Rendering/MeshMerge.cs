using System.Numerics;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Rendition;

namespace Super;

/// <summary>One part of a merged mesh as content keeps it: a cooked model's name or a generated mesh, and where it stands.</summary>
internal readonly record struct MergedSource(object Item, Matrix4x4 World, Vector3 Tint);

/// <summary>A mesh to be merged from other models when it loads. See <see cref="ContentModels.Merged"/>.</summary>
internal sealed record MergedItem(MergedSource[] Sources, MergeOptions Options);

/// <summary>
/// Joins models into one mesh with one material, for a stand-in drawn from far away. Each part's triangles are
/// thinned on a grid first, and its colour goes in a small palette texture that the merged vertices point into, so
/// parts of many colours still make one draw.
/// </summary>
internal static class MeshMerge
{
    /// <summary>Triangles of one colour, in their model's own space.</summary>
    internal readonly record struct Piece(Vertex[] Vertices, uint[] Indices, Vector3 Color);

    /// <summary>Reads the cooked models <paramref name="item"/> names and merges every part into one mesh.</summary>
    /// <exception cref="InvalidOperationException">No triangle was left, because every part is glass or cut out.</exception>
    public static GeneratedMesh Merge(MergedItem item, IContentFiles files)
    {
        var shapes = new Dictionary<object, Piece[]>();
        var builder = new MergeBuilder();
        foreach (var source in item.Sources)
        {
            if (!shapes.TryGetValue(source.Item, out var pieces))
            {
                pieces = [.. PiecesOf(source.Item, files).Select(piece => Thinned(piece, item.Options.Divisions))];
                shapes.Add(source.Item, pieces);
            }

            foreach (var piece in pieces)
            {
                builder.Add(piece, source.World, source.Tint);
            }
        }

        return builder.Build(item.Options.Roughness);
    }

    private static IEnumerable<Piece> PiecesOf(object item, IContentFiles files) => item switch
    {
        string name => PiecesOf(ItemReads.LoadModel(name, files)),
        GeneratedMesh { Surface.Opacity: >= 1f } mesh => [new Piece(mesh.Vertices, mesh.Indices, mesh.Surface.Color)],
        _ => [],
    };

    /// <summary>A cooked model's solid parts, each in its material's colour. Glass and cut-out materials are left out.</summary>
    internal static IEnumerable<Piece> PiecesOf(ModelData model)
    {
        foreach (var part in model.Parts)
        {
            var material = model.Materials[part.Material];
            if ((material.Flags & MaterialFlags.Transparent) != 0 || material.AlphaCutoff > 0f)
            {
                continue;
            }

            var color = new Vector3(material.BaseColor.X, material.BaseColor.Y, material.BaseColor.Z);
            if (material.BaseColorTexture >= 0)
            {
                color *= AverageOf(model.Textures[material.BaseColorTexture]);
            }

            yield return new Piece(model.Vertices, model.Indices.AsSpan((int)part.FirstIndex, (int)part.IndexCount).ToArray(), color);
        }
    }

    /// <summary>A colour texture's average, in linear light, from its smallest level. White when it can't be read.</summary>
    internal static Vector3 AverageOf(TextureData texture)
    {
        int level = texture.Mips.Length - 1;
        int width = Math.Max(texture.Width >> level, 1);
        int height = Math.Max(texture.Height >> level, 1);
        ReadOnlySpan<byte> pixels;
        switch (texture.Format)
        {
            case TextureFormat.Rgba8:
                pixels = texture.Mips[level];
                break;
            case TextureFormat.Bc7:
                var decoded = new BcDecoder().DecodeRaw(texture.Mips[level], width, height, CompressionFormat.Bc7);
                pixels = System.Runtime.InteropServices.MemoryMarshal.AsBytes(decoded.AsSpan());
                break;
            default:
                return Vector3.One;
        }

        var sum = Vector3.Zero;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            sum += new Vector3(pixels[i], pixels[i + 1], pixels[i + 2]) / 255f;
        }

        var average = sum / Math.Max(pixels.Length / 4, 1);
        return texture.Kind == TextureKind.Color
            ? new Vector3(ToLinear(average.X), ToLinear(average.Y), ToLinear(average.Z))
            : average;
    }

    private static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    /// <summary>
    /// The piece with its vertices merged on a grid of <paramref name="divisions"/> cells along its longest side, and
    /// only the vertices its triangles still use. A piece that would lose every triangle keeps them all.
    /// </summary>
    private static Piece Thinned(Piece piece, int divisions)
    {
        uint[] indices = piece.Indices;
        float longest = LongestSide(piece);
        if (divisions > 0 && longest > 0f)
        {
            uint[] fewer = MeshThinning.OnGrid(piece.Vertices, indices, longest / divisions);
            indices = fewer.Length > 0 ? fewer : indices;
        }

        var remap = new Dictionary<uint, uint>();
        var vertices = new List<Vertex>();
        uint[] compact = new uint[indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            if (!remap.TryGetValue(indices[i], out uint index))
            {
                index = (uint)vertices.Count;
                remap.Add(indices[i], index);
                vertices.Add(piece.Vertices[indices[i]]);
            }

            compact[i] = index;
        }

        return new Piece([.. vertices], compact, piece.Color);
    }

    private static float LongestSide(Piece piece)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (uint index in piece.Indices)
        {
            min = Vector3.Min(min, piece.Vertices[index].Position);
            max = Vector3.Max(max, piece.Vertices[index].Position);
        }

        var size = max - min;
        return piece.Indices.Length == 0 ? 0f : MathF.Max(size.X, MathF.Max(size.Y, size.Z));
    }
}

/// <summary>Collects placed pieces into one mesh and the palette of their colours.</summary>
internal sealed class MergeBuilder
{
    private readonly List<Vertex> _vertices = [];
    private readonly List<int> _texels = [];
    private readonly List<uint> _indices = [];
    private readonly Dictionary<uint, int> _palette = [];

    /// <summary>Adds a piece, moved by <paramref name="world"/> and coloured by its own colour times <paramref name="tint"/>.</summary>
    public void Add(MeshMerge.Piece piece, Matrix4x4 world, Vector3 tint)
    {
        int texel = TexelOf(piece.Color * tint);
        uint first = (uint)_vertices.Count;
        Matrix4x4.Invert(world, out var inverse);
        var normals = Matrix4x4.Transpose(inverse);
        foreach (ref readonly var vertex in piece.Vertices.AsSpan())
        {
            var tangent = Vector3.TransformNormal(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), world);
            _vertices.Add(new Vertex(
                Vector3.Transform(vertex.Position, world),
                Normalized(Vector3.TransformNormal(vertex.Normal, normals)),
                new Vector4(Normalized(tangent), vertex.Tangent.W),
                Vector2.Zero));
            _texels.Add(texel);
        }

        // A mirrored part's triangles would face inwards, so they're wound the other way.
        bool mirrored = world.GetDeterminant() < 0f;
        for (int i = 0; i + 2 < piece.Indices.Length; i += 3)
        {
            _indices.Add(first + piece.Indices[i]);
            _indices.Add(first + piece.Indices[mirrored ? i + 2 : i + 1]);
            _indices.Add(first + piece.Indices[mirrored ? i + 1 : i + 2]);
        }
    }

    /// <summary>The merged mesh, owning its palette texture.</summary>
    public GeneratedMesh Build(float roughness)
    {
        if (_indices.Count == 0)
        {
            throw new InvalidOperationException("Nothing was left to merge: every part is glass or cut out, and those are left out.");
        }

        int side = (int)MathF.Ceiling(MathF.Sqrt(_palette.Count));
        byte[] pixels = new byte[side * side * 4];
        foreach (var (color, texel) in _palette)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan(texel * 4), color);
        }

        var vertices = _vertices.ToArray();
        for (int i = 0; i < vertices.Length; i++)
        {
            // The middle of the texel, so nearest sampling can't slip to a neighbour.
            vertices[i].Uv = new Vector2(_texels[i] % side + 0.5f, _texels[i] / side + 0.5f) / side;
        }

        var palette = new GeneratedTexture(side, pixels) { Filter = TextureFilter.Nearest };
        return new GeneratedMesh(vertices, [.. _indices], palette, roughness);
    }

    private static Vector3 Normalized(Vector3 vector) =>
        vector.LengthSquared() > 1e-12f ? Vector3.Normalize(vector) : vector;

    // The palette texel that holds a linear colour, stored as sRGB bytes with full alpha.
    private int TexelOf(Vector3 color)
    {
        uint packed = Srgb(color.X) | (uint)Srgb(color.Y) << 8 | (uint)Srgb(color.Z) << 16 | 0xFF000000u;
        if (!_palette.TryGetValue(packed, out int texel))
        {
            texel = _palette.Count;
            _palette.Add(packed, texel);
        }

        return texel;
    }

    private static byte Srgb(float linear)
    {
        float c = Math.Clamp(linear, 0f, 1f);
        float encoded = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
        return (byte)MathF.Round(encoded * 255f);
    }
}

/// <summary>Checks the parts of a merged mesh and names it in the content.</summary>
internal static class MergedMeshes
{
    public static ModelRef Add(ContentItems items, IReadOnlyList<MergedPart> parts, MergeOptions options)
    {
        if (parts.Count == 0)
        {
            throw new ArgumentException("A merged mesh needs at least one part.", nameof(parts));
        }

        if (options.Divisions < 0)
        {
            throw new ArgumentException($"Divisions must be 0 or more, not {options.Divisions}.", nameof(options));
        }

        var sources = new MergedSource[parts.Count];
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i] = new MergedSource(Mergeable(items, parts[i].Model, i), parts[i].Transform.Matrix, parts[i].Tint ?? Vector3.One);
        }

        var model = items.AddReusable(new MergedItem(sources, options));
        items.Identities.MarkDynamic(model.Index);
        return model;
    }

    // The cooked model's name or the generated mesh a part names.
    private static object Mergeable(ContentItems items, ModelRef model, int part)
    {
        if (model.IsBuiltIn)
        {
            throw new ArgumentException(
                $"Part {part} is a built-in shape, which can't be merged. Make one with Shapes, such as Shapes.Box, and merge that.", "parts");
        }

        string field = $"parts[{part}]";
        ItemChecks.RequireNamed(items, model.Index, field);
        ItemChecks.RequireLoaded(items, model.Index, model.Generation, field);
        object item = items.Items[model.Index - 1];
        if (item is not (string or GeneratedMesh))
        {
            throw new ArgumentException($"{field} names {model.Index}, which is not a cooked model or a mesh made with content.Mesh.", field);
        }

        if (item is GeneratedMesh { IsFreed: true })
        {
            throw new ArgumentException(
                $"{field} was made with {nameof(GeneratedMesh.FreeAfterUpload)} and is on the GPU, so its triangles are gone.", field);
        }

        return item;
    }
}
