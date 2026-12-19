using System.IO.Compression;
using System.Security.Cryptography;

namespace Super.Cook;

/// <summary>
/// Writes cooked objects into pack files, for a published game. Each object is deflated on its own, so a game reads one
/// without the rest, and stored as it is when deflate doesn't make it smaller, as with a sound. A pack is named by the
/// hash of its bytes, so a server or a browser that has one never has a stale one, and a new pack starts when the next
/// object would take one over the size limit, so no file is too big for a host.
/// </summary>
internal sealed class PackWriter(string cooked, long limit)
{
    /// <summary>How many objects are deflated at once, which bounds what's held in memory.</summary>
    private const int Batch = 32;

    private readonly List<string> _packs = [];
    private readonly Dictionary<string, PackedObject> _objects = new(StringComparer.Ordinal);

    /// <summary>The bytes of the packs written so far.</summary>
    public long Bytes { get; private set; }

    /// <summary>How many packs were written so far.</summary>
    public int Packs => _packs.Count;

    /// <summary>The index of everything written so far.</summary>
    public PackIndex Index() => new([.. _packs], new Dictionary<string, PackedObject>(_objects, StringComparer.Ordinal));

    /// <summary>
    /// Writes the objects, in the order given, to packs in the <c>packs</c> folder of <paramref name="folder"/>, and
    /// returns the pack files, with the size of the objects before packing.
    /// </summary>
    public (List<string> Files, long ObjectBytes) Write(IReadOnlyList<string> hashes, string folder)
    {
        string packs = Path.Combine(folder, "packs");
        Directory.CreateDirectory(packs);
        var files = new List<string>();
        long objectBytes = 0;
        OpenPack? open = null;
        try
        {
            for (int start = 0; start < hashes.Count; start += Batch)
            {
                var batch = new (byte[] Stored, int Size)[Math.Min(Batch, hashes.Count - start)];
                Parallel.For(0, batch.Length, i => batch[i] = Deflated(hashes[start + i]));
                for (int i = 0; i < batch.Length; i++)
                {
                    if (open is not null && open.Length > 0 && open.Length + batch[i].Stored.Length > limit)
                    {
                        files.Add(Close(open, packs));
                        open = null;
                    }

                    open ??= new OpenPack(packs);
                    _objects[hashes[start + i]] = new PackedObject(_packs.Count, open.Length, batch[i].Stored.Length, batch[i].Size);
                    open.Write(batch[i].Stored);
                    objectBytes += batch[i].Size;
                }
            }

            if (open is not null)
            {
                files.Add(Close(open, packs));
                open = null;
            }
        }
        finally
        {
            open?.Discard();
        }

        return (files, objectBytes);
    }

    /// <summary>The bytes to store for an object, and the object's size.</summary>
    private (byte[] Stored, int Size) Deflated(string hash)
    {
        byte[] bytes = File.ReadAllBytes(CacheObjects.PathOf(cooked, hash));
        using var stream = new MemoryStream(bytes.Length / 2);
        using (var deflate = new DeflateStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(bytes);
        }

        // An object stored as it is has the same stored size as its own, which is how a reader tells the two apart.
        return stream.Length < bytes.Length ? (stream.ToArray(), bytes.Length) : (bytes, bytes.Length);
    }

    /// <summary>Names the pack by its hash and puts it in place, and returns its path.</summary>
    private string Close(OpenPack open, string packs)
    {
        string name = open.Finish() + ".pack";
        string path = Path.Combine(packs, name);
        File.Move(open.Path, path, overwrite: true);
        _packs.Add(name);
        Bytes += open.Length;
        return path;
    }

    /// <summary>A pack being written, under a temporary name until its hash is known.</summary>
    private sealed class OpenPack(string folder)
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly FileStream _stream = new(System.IO.Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1 << 20);

        public string Path => _stream.Name;

        public long Length { get; private set; }

        public void Write(byte[] bytes)
        {
            _stream.Write(bytes);
            _hash.AppendData(bytes);
            Length += bytes.Length;
        }

        /// <summary>Closes the file and gives the first half of its hash, which is plenty to tell a game's packs apart.</summary>
        public string Finish()
        {
            _stream.Dispose();
            string hash = Convert.ToHexStringLower(_hash.GetHashAndReset());
            _hash.Dispose();
            return hash[..32];
        }

        public void Discard()
        {
            _stream.Dispose();
            _hash.Dispose();
            File.Delete(Path);
        }
    }
}
