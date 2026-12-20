using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>
/// A model's vertices and indices as a <c>.rmodel</c> file keeps them: one run of bytes per attribute, with what a
/// mesh doesn't use left out and the directions packed small. A cooked model keeps them in an object of their own,
/// so models that differ only in their materials share one copy.
/// </summary>
internal static class ModelGeometry
{
    private const uint Magic = 0x4F454752; // "RGEO"

    // What the bytes hold. A mesh with no skin or no second UVs leaves those runs out. Normals and tangents are packed
    // into four bytes each when every one of them has length 1, which is all a cooked model has, and are whole otherwise.
    private const byte Skin = 1;
    private const byte SecondUvs = 2;
    private const byte PackedNormals = 4;
    private const byte PackedTangents = 8;
    private const byte SmallIndices = 16;
    private const byte Known = Skin | SecondUvs | PackedNormals | PackedTangents | SmallIndices;

    // How far from length 1 a direction may be and still be packed, since unpacking gives exactly length 1 back.
    private const float UnitSlack = 1e-3f;

    public static byte[] Pack(Vertex[] vertices, uint[] indices)
    {
        byte flags = Flags(vertices);
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(flags);
        writer.Write(vertices.Length);
        writer.Write(indices.Length);
        Write(writer, vertices, v => v.Position);
        Write(writer, vertices, v => v.Uv);
        if ((flags & Skin) != 0)
        {
            Write(writer, vertices, v => v.Joints);
            Write(writer, vertices, v => v.Weights);
        }

        if ((flags & SecondUvs) != 0)
        {
            Write(writer, vertices, v => v.Uv2);
        }

        WriteDirections(writer, vertices, flags);
        if ((flags & SmallIndices) != 0)
        {
            Write(writer, indices, i => (ushort)i);
        }
        else
        {
            writer.Write(MemoryMarshal.AsBytes(indices.AsSpan()));
        }

        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Reads what <see cref="Pack"/> wrote from <paramref name="stream"/>. <paramref name="name"/> is only for messages.</summary>
    public static (Vertex[] Vertices, uint[] Indices) Unpack(Stream stream, string name)
    {
        Span<byte> header = stackalloc byte[13];
        stream.ReadExactly(header);
        byte flags = header[4];
        int vertexCount = MemoryMarshal.Read<int>(header[5..]);
        int indexCount = MemoryMarshal.Read<int>(header[9..]);
        if (MemoryMarshal.Read<uint>(header) != Magic || (flags & ~Known) != 0 || vertexCount < 0 || indexCount < 0)
        {
            throw new InvalidDataException($"{name} is damaged: its geometry doesn't start as geometry does. Cook it again.");
        }

        var vertices = new Vertex[vertexCount];
        Read<Vector3>(stream, vertices, (ref v, value) => v.Position = value);
        Read<Vector2>(stream, vertices, (ref v, value) => v.Uv = value);
        if ((flags & Skin) != 0)
        {
            Read<uint>(stream, vertices, (ref v, value) => v.Joints = value);
            Read<uint>(stream, vertices, (ref v, value) => v.Weights = value);
        }

        if ((flags & SecondUvs) != 0)
        {
            Read<Vector2>(stream, vertices, (ref v, value) => v.Uv2 = value);
        }

        ReadDirections(stream, vertices, flags);
        var indices = new uint[indexCount];
        if ((flags & SmallIndices) != 0)
        {
            Read<ushort>(stream, indices, (ref i, value) => i = value);
        }
        else
        {
            stream.ReadExactly(MemoryMarshal.AsBytes(indices.AsSpan()));
        }

        return (vertices, indices);
    }

    private static byte Flags(Vertex[] vertices)
    {
        int flags = PackedNormals | PackedTangents | (vertices.Length <= ushort.MaxValue + 1 ? SmallIndices : 0);
        foreach (ref readonly var vertex in vertices.AsSpan())
        {
            if (vertex.Joints != 0 || vertex.Weights != 0)
            {
                flags |= Skin;
            }

            if (vertex.Uv2 != Vector2.Zero)
            {
                flags |= SecondUvs;
            }

            if (!IsUnit(vertex.Normal))
            {
                flags &= ~PackedNormals;
            }

            var tangent = vertex.Tangent;
            if (!IsUnit(new Vector3(tangent.X, tangent.Y, tangent.Z)) || MathF.Abs(tangent.W) != 1f)
            {
                flags &= ~PackedTangents;
            }
        }

        return (byte)flags;
    }

    // False for NaN too, so a broken direction is kept as it is and not turned into a sound one.
    private static bool IsUnit(Vector3 direction) => MathF.Abs(direction.Length() - 1f) <= UnitSlack;

    private static void WriteDirections(BinaryWriter writer, Vertex[] vertices, byte flags)
    {
        if ((flags & PackedNormals) != 0)
        {
            Write(writer, vertices, v => PackDirection(v.Normal, 1f));
        }
        else
        {
            Write(writer, vertices, v => v.Normal);
        }

        if ((flags & PackedTangents) != 0)
        {
            Write(writer, vertices, v => PackDirection(new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z), v.Tangent.W));
        }
        else
        {
            Write(writer, vertices, v => v.Tangent);
        }
    }

    private static void ReadDirections(Stream stream, Vertex[] vertices, byte flags)
    {
        if ((flags & PackedNormals) != 0)
        {
            Read<uint>(stream, vertices, (ref v, value) => v.Normal = UnpackDirection(value, out _));
        }
        else
        {
            Read<Vector3>(stream, vertices, (ref v, value) => v.Normal = value);
        }

        if ((flags & PackedTangents) != 0)
        {
            Read<uint>(stream, vertices, (ref v, value) =>
            {
                var direction = UnpackDirection(value, out float sign);
                v.Tangent = new Vector4(direction, sign);
            });
        }
        else
        {
            Read<Vector4>(stream, vertices, (ref v, value) => v.Tangent = value);
        }
    }

    /// <summary>
    /// A direction of length 1 in four bytes: folded onto an octahedron and flattened to a square, with x in the low 16
    /// bits and y in the next 15. The top bit is set when <paramref name="sign"/> is negative, which a tangent uses for
    /// the side its bitangent is on. That is finer than a hundredth of a degree.
    /// </summary>
    internal static uint PackDirection(Vector3 direction, float sign)
    {
        float sum = MathF.Abs(direction.X) + MathF.Abs(direction.Y) + MathF.Abs(direction.Z);
        float x = direction.X / sum;
        float y = direction.Y / sum;
        if (direction.Z < 0f)
        {
            // The lower half folds out to the corners of the square.
            float foldedX = (1f - MathF.Abs(y)) * (x >= 0f ? 1f : -1f);
            y = (1f - MathF.Abs(x)) * (y >= 0f ? 1f : -1f);
            x = foldedX;
        }

        uint packedX = (uint)MathF.Round((x * 0.5f + 0.5f) * 65535f);
        uint packedY = (uint)MathF.Round((y * 0.5f + 0.5f) * 32767f);
        return packedX | (packedY << 16) | (sign < 0f ? 0x80000000u : 0u);
    }

    internal static Vector3 UnpackDirection(uint packed, out float sign)
    {
        sign = (packed & 0x80000000u) != 0 ? -1f : 1f;
        float x = (packed & 0xFFFF) / 65535f * 2f - 1f;
        float y = ((packed >> 16) & 0x7FFF) / 32767f * 2f - 1f;
        float z = 1f - MathF.Abs(x) - MathF.Abs(y);
        float fold = MathF.Max(-z, 0f);
        x += x >= 0f ? -fold : fold;
        y += y >= 0f ? -fold : fold;
        return Vector3.Normalize(new Vector3(x, y, z));
    }

    private delegate void Set<TItem, TValue>(ref TItem item, TValue value);

    // One attribute of every item, as a run of its own, which packs far smaller than the attributes interleaved.
    private static void Write<TItem, TValue>(BinaryWriter writer, TItem[] items, Func<TItem, TValue> get) where TValue : unmanaged
    {
        var values = new TValue[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            values[i] = get(items[i]);
        }

        writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));
    }

    private static void Read<TValue>(Stream stream, Vertex[] vertices, Set<Vertex, TValue> set) where TValue : unmanaged =>
        Read<Vertex, TValue>(stream, vertices, set);

    private static void Read<TValue>(Stream stream, uint[] indices, Set<uint, TValue> set) where TValue : unmanaged =>
        Read<uint, TValue>(stream, indices, set);

    private static void Read<TItem, TValue>(Stream stream, TItem[] items, Set<TItem, TValue> set) where TValue : unmanaged
    {
        var values = new TValue[items.Length];
        stream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan()));
        for (int i = 0; i < items.Length; i++)
        {
            set(ref items[i], values[i]);
        }
    }
}
