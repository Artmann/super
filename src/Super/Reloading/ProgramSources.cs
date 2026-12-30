using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Super;

/// <summary>A source file a program was built from, and the checksum of what it held then.</summary>
internal sealed record SourceDocument(string Path, HashAlgorithmName Algorithm, byte[] Checksum)
{
    /// <summary>Whether a file with these bytes is the one that was built.</summary>
    public bool WasBuiltFrom(ReadOnlySpan<byte> bytes) =>
        CryptographicOperations.HashData(Algorithm, bytes).AsSpan().SequenceEqual(Checksum);
}

/// <summary>
/// Finds the source files of a program and the libraries beside it, from the debug information a build leaves next to
/// them.
/// </summary>
internal static class ProgramSources
{
    // How a PDB names its checksums. See "Document Table" in the portable PDB specification.
    private static readonly Guid Sha1 = new("ff1816ec-aa5e-4d10-87f7-6f4963833460");
    private static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");

    /// <summary>
    /// The source files of a program and of every library in its folder that it uses. Anything without debug
    /// information is left out, as the runtime's own libraries are. The files needn't be on this machine.
    /// </summary>
    public static IReadOnlyList<SourceDocument> Read(string program)
    {
        var documents = new List<SourceDocument>();
        string folder = Path.GetDirectoryName(program)!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { program };
        var waiting = new Queue<string>(seen);
        while (waiting.TryDequeue(out string? library))
        {
            foreach (string name in ReadOne(library, documents))
            {
                string path = Path.Combine(folder, name + ".dll");
                if (seen.Add(path))
                {
                    waiting.Enqueue(path);
                }
            }
        }

        return documents;
    }

    /// <summary>Adds the source files of one library, and returns the names of those it uses.</summary>
    private static IReadOnlyList<string> ReadOne(string path, List<SourceDocument> documents)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var library = new PEReader(File.OpenRead(path));
            if (!library.HasMetadata)
            {
                return [];
            }

            if (library.TryOpenAssociatedPortablePdb(path, pdb => File.Exists(pdb) ? File.OpenRead(pdb) : null, out var provider, out _))
            {
                using (provider)
                {
                    AddDocuments(provider!.GetMetadataReader(), documents);
                }
            }

            var metadata = library.GetMetadataReader();
            return [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];
        }
        catch (BadImageFormatException)
        {
            return [];
        }
    }

    private static void AddDocuments(MetadataReader pdb, List<SourceDocument> documents)
    {
        foreach (var handle in pdb.Documents)
        {
            var document = pdb.GetDocument(handle);
            var algorithm = pdb.GetGuid(document.HashAlgorithm);
            if (algorithm == Sha256 || algorithm == Sha1)
            {
                documents.Add(new SourceDocument(
                    pdb.GetString(document.Name),
                    algorithm == Sha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1,
                    pdb.GetBlobBytes(document.Hash)));
            }
        }
    }
}
