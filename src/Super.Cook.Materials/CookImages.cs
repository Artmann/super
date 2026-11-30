using System.Security.Cryptography;
using Super.Materials;
using StbImageSharp;

namespace Super.Cook.Materials;

/// <summary>
/// Reads the pictures a graph asks for through <see cref="CookInput.Read"/>, so the cook tracks them. A path is relative
/// to <paramref name="folder"/>, the folder of the graph or variant from the source's folder, such as <c>../materials/</c>.
/// When <paramref name="reads"/> is given, each picture's path and the SHA-256 of its bytes is added to it, once.
/// </summary>
internal sealed class CookImages(CookInput input, string folder, List<(string Path, byte[] Hash)>? reads = null) : IImageSource
{
    private NamedColors? _palette;

    public DecodedImage Read(string path)
    {
        byte[] bytes = ReadKept(path);

        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException($"{path} is not an image this can read.", exception);
        }

        float[] rgba = new float[image.Data.Length];
        for (int i = 0; i < rgba.Length; i++)
        {
            rgba[i] = image.Data[i] / 255f;
        }

        return new DecodedImage(image.Width, image.Height, rgba);
    }

    /// <summary>The palette at the content's root is read like an image, so a change to it runs the graph again.</summary>
    public (float R, float G, float B) PaletteColor(string name)
    {
        if (_palette is null)
        {
            // The path from the graph's folder up to the root.
            int depth = MaterialGraphs.RootName(input.Name, folder + "graph").Count(c => c == '/');
            string path = string.Concat(Enumerable.Repeat("../", depth)) + NamedColors.FileName;
            byte[] bytes;
            try
            {
                bytes = ReadKept(path);
            }
            catch (FileNotFoundException)
            {
                throw new InvalidOperationException($"Palette(\"{name}\") needs {NamedColors.FileName} at the root of the content, and there is none.");
            }

            _palette = NamedColors.Parse(bytes);
        }

        var color = _palette.TryGet(name, out var found) ? found : throw new InvalidOperationException(_palette.Missing(name));
        return (color.R, color.G, color.B);
    }

    // Reads a file by its path from the graph's folder, noting it and its hash once.
    private byte[] ReadKept(string path)
    {
        byte[] bytes = input.Read(folder + path);
        if (reads is not null)
        {
            byte[] hash = SHA256.HashData(bytes);
            lock (reads)
            {
                if (!reads.Any(read => read.Path == path))
                {
                    reads.Add((path, hash));
                }
            }
        }

        return bytes;
    }
}
