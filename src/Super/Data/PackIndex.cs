using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Super;

/// <summary>
/// Where one object lies in a pack file: which pack, where its bytes start, how many are stored and how many the object
/// has. An object that deflate made smaller is stored deflated, and any other as it is, so the two sizes differ only for
/// a deflated one.
/// </summary>
internal readonly record struct PackedObject(int Pack, long Offset, int Stored, int Size)
{
    public bool Deflated => Stored != Size;
}

/// <summary>
/// The index of a published folder's pack files, <c>packs.index</c>: the packs in <c>packs/</c> and where each object
/// lies in them. A published game's content is a few pack files rather than a file per object, so it's small and quick
/// to copy or upload, and every object is still read on its own.
/// </summary>
internal sealed class PackIndex
{
    public const string FileName = "packs.index";

    private const uint Magic = 0x4b415053; // "SPAK"
    private const int Version = 1;
    private const int HashBytes = 32;

    public PackIndex(IReadOnlyList<string> packs, IReadOnlyDictionary<string, PackedObject> objects)
    {
        Packs = packs;
        Objects = objects;
    }

    /// <summary>The pack files' names, such as <c>0f3a….pack</c>, which <see cref="PackedObject.Pack"/> counts into.</summary>
    public IReadOnlyList<string> Packs { get; }

    /// <summary>Every packed object by its hash.</summary>
    public IReadOnlyDictionary<string, PackedObject> Objects { get; }

    /// <summary>Where a pack lives under the content folder.</summary>
    public static string PackPath(string name) => $"packs/{name}";

    /// <summary>
    /// Whether the bytes start as an index does. A server with no index may answer with something else than a 404, such
    /// as the page it shows for every address it doesn't know.
    /// </summary>
    public static bool Starts(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == Magic;

    /// <summary>Reads an index. <paramref name="where"/> names the file in the error when it can't be read.</summary>
    /// <exception cref="ContentException">The bytes aren't an index this version reads.</exception>
    public static PackIndex Parse(byte[] bytes, string where)
    {
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8);
            if (reader.ReadUInt32() != Magic || reader.ReadInt32() != Version)
            {
                throw Fail(where);
            }

            // A count the bytes can't hold is damage, and mustn't be made room for.
            int count = reader.ReadInt32();
            if ((uint)count > (uint)bytes.Length)
            {
                throw Fail(where);
            }

            var packs = new string[count];
            for (int i = 0; i < packs.Length; i++)
            {
                packs[i] = reader.ReadString();
                if (packs[i].Length == 0 || packs[i].AsSpan().IndexOfAny('/', '\\') >= 0 || packs[i].StartsWith('.'))
                {
                    throw Fail(where);
                }
            }

            return new PackIndex(packs, ReadObjects(reader, packs.Length, where));
        }
        catch (Exception exception) when (exception is EndOfStreamException or OverflowException or ArgumentException)
        {
            throw Fail(where);
        }
    }

    /// <summary>Reads where each object lies, refusing one that names a pack the index doesn't have or sizes that can't be.</summary>
    private static Dictionary<string, PackedObject> ReadObjects(BinaryReader reader, int packs, string where)
    {
        int count = reader.ReadInt32();
        if ((uint)count > (uint)(reader.BaseStream.Length / HashBytes))
        {
            throw Fail(where);
        }

        var objects = new Dictionary<string, PackedObject>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string hash = Convert.ToHexStringLower(reader.ReadBytes(HashBytes));
            var packed = new PackedObject(reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt32());
            if (hash.Length != HashBytes * 2 || (uint)packed.Pack >= (uint)packs || packed.Offset < 0 || packed.Stored < 0 || packed.Size < packed.Stored)
            {
                throw Fail(where);
            }

            objects[hash] = packed;
        }

        return objects;
    }

    /// <summary>Writes the index with the objects in ordinal order of their hashes, so the same packs always give the same bytes.</summary>
    public byte[] Serialize()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(Packs.Count);
            foreach (string pack in Packs)
            {
                writer.Write(pack);
            }

            writer.Write(Objects.Count);
            foreach (var (hash, packed) in Objects.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.Write(Convert.FromHexString(hash));
                writer.Write(packed.Pack);
                writer.Write(packed.Offset);
                writer.Write(packed.Stored);
                writer.Write(packed.Size);
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// The object's bytes from the bytes its pack stores for it. <paramref name="what"/> names the object in the error
    /// when the stored bytes don't inflate to the object's size.
    /// </summary>
    /// <exception cref="ContentException">The stored bytes are damaged.</exception>
    public static byte[] Unpack(byte[] stored, PackedObject packed, string what)
    {
        if (stored.Length != packed.Stored)
        {
            throw Damaged(what);
        }

        if (!packed.Deflated)
        {
            return stored;
        }

        var bytes = new byte[packed.Size];
        try
        {
            using var inflate = new DeflateStream(new MemoryStream(stored, writable: false), CompressionMode.Decompress);
            inflate.ReadExactly(bytes);
            if (inflate.ReadByte() >= 0)
            {
                throw Damaged(what);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
        {
            throw Damaged(what);
        }

        return bytes;
    }

    private static ContentException Damaged(string what) =>
        new([$"{what} is damaged in its pack file. Publish the game again, or copy it again from where it was published."]);

    private static ContentException Fail(string where) =>
        new([$"{where} isn't a pack index this version of Super reads. Publish the game again."]);
}
