using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// A sampled texture the GPU layer made, with one or more layers of mips, and a view of all of it. Its bytes go in
/// through <see cref="GpuDevice.WriteTexture"/>: at once with the constructors that take data, which wait for the GPU,
/// or on the next frame with <see cref="Write"/> and <see cref="WriteRows"/>.
/// </summary>
internal sealed class GpuTexture : IDisposable
{
    private readonly GpuDevice _gpu;

    public readonly TextureId Id;
    public readonly ViewId WholeView;
    public readonly int Width;
    public readonly int Height;
    public readonly uint MipCount;
    public readonly uint Layers;
    public readonly GpuFormat Format;
    public readonly bool ComputeWritable;
    public TextureFilter Filter { get; init; }

    /// <summary>A single 2D texture, filled right away. Waits for the GPU.</summary>
    public GpuTexture(GpuDevice gpu, TextureData data)
        : this(gpu, DescriptionOf(data, 1))
    {
        Filter = data.Filter;
        Write([data]);
        gpu.Queue.Flush();
    }

    /// <summary>A 2D array of same-sized layers, filled right away. Waits for the GPU.</summary>
    public GpuTexture(GpuDevice gpu, ReadOnlySpan<TextureData> layers)
        : this(gpu, DescriptionOf(layers[0], layers.Length), new ViewDescription(Array: true))
    {
        Filter = layers[0].Filter;
        Write(layers);
        gpu.Queue.Flush();
    }

    /// <summary>A cube of six same-sized square faces in Vulkan's order, filled right away. Waits for the GPU.</summary>
    public static GpuTexture Cube(GpuDevice gpu, ReadOnlySpan<TextureData> faces)
    {
        if (faces.Length != 6)
        {
            throw new ArgumentException($"A cube has 6 faces, but {faces.Length} were given.", nameof(faces));
        }

        var texture = new GpuTexture(gpu, DescriptionOf(faces[0], 6) with { Cube = true }, new ViewDescription { Cube = true });
        texture.Write(faces);
        gpu.Queue.Flush();
        return texture;
    }

    /// <summary>
    /// An empty texture made as <paramref name="description"/>, which copies can always fill, seen through
    /// <paramref name="view"/>. Fill it with <see cref="Write"/> or <see cref="WriteRows"/>.
    /// </summary>
    public GpuTexture(GpuDevice gpu, in TextureDescription description, in ViewDescription view = default)
    {
        _gpu = gpu;
        Id = gpu.CreateTexture(description with { Usage = description.Usage | TextureUsage.CopyDestination });
        WholeView = gpu.CreateView(Id, view);
        Width = description.Width;
        Height = description.Height;
        MipCount = (uint)description.Mips;
        Layers = (uint)description.Layers;
        Format = description.Format;
        ComputeWritable = description.Usage.HasFlag(TextureUsage.Storage);
    }

    /// <summary>The layer's format for a texture's bytes: sRGB for colour, linear otherwise.</summary>
    public static GpuFormat FormatOf(TextureFormat format, TextureKind kind) => format switch
    {
        TextureFormat.Bc7 => kind == TextureKind.Color ? GpuFormat.Bc7RgbaUnormSrgb : GpuFormat.Bc7RgbaUnorm,
        TextureFormat.Bc5 => GpuFormat.Bc5RgUnorm,
        TextureFormat.Bc4 => GpuFormat.Bc4RUnorm,
        TextureFormat.Bc6h => GpuFormat.Bc6hRgbUfloat,
        TextureFormat.Rgba16f => GpuFormat.Rgba16Float,
        _ => kind == TextureKind.Color ? GpuFormat.Rgba8UnormSrgb : GpuFormat.Rgba8Unorm,
    };

    /// <summary>A texture as big as <paramref name="data"/>, with its mips and <paramref name="layers"/> layers.</summary>
    public static TextureDescription DescriptionOf(TextureData data, int layers) =>
        new(data.Width, data.Height, FormatOf(data.Format, data.Kind), TextureUsage.CopyDestination) { Mips = data.Mips.Length, Layers = layers };

    /// <summary>
    /// Writes every layer's mips, which must match the texture's size and mips, on the next frame, or sooner with
    /// <see cref="GpuQueue.Flush"/>.
    /// </summary>
    public void Write(ReadOnlySpan<TextureData> layers)
    {
        if (layers.Length != Layers)
        {
            throw new ArgumentException($"The texture has {Layers} layers, but {layers.Length} were given.", nameof(layers));
        }

        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            if (layer.Width != Width || layer.Height != Height || layer.Mips.Length != MipCount)
            {
                throw new ArgumentException(
                    $"Layer {i} is {layer.Width}x{layer.Height} with {layer.Mips.Length} mips, " +
                    $"but the texture is {Width}x{Height} with {MipCount} mips.", nameof(layers));
            }
        }

        for (int i = 0; i < layers.Length; i++)
        {
            for (int level = 0; level < layers[i].Mips.Length; level++)
            {
                _gpu.WriteTexture(Id, new TextureWrite(level, i), layers[i].Mips[level]);
            }
        }
    }

    /// <summary>
    /// Writes rows <paramref name="firstRow"/> on of the first mip of the first layer on the next frame. A band starts
    /// on a <see cref="RowUnit"/> and holds whole ones unless it reaches the bottom.
    /// </summary>
    public void WriteRows(int firstRow, int rows, ReadOnlySpan<byte> bytes) =>
        _gpu.WriteTexture(Id, new TextureWrite(FirstRow: firstRow, Rows: rows), bytes);

    /// <summary>
    /// Drops the writes still waiting for the texture, for one nothing will sample again but that is let go of only once
    /// the frames in flight are done, after the next frame would have copied into it.
    /// </summary>
    public void DropWrites() => _gpu.Queue.DropWrites(Id);

    public void Dispose() => _gpu.Destroy(Id);

    /// <summary>How many rows a band of the texture must hold, so each band but the last starts and ends on a block.</summary>
    public int RowUnit => GpuFormats.BlockRows(Format);

    /// <summary>The bytes of the first mip's rows from the top down to <paramref name="rows"/>, a whole number of <see cref="RowUnit"/>s or the full height.</summary>
    public int RowsSize(int rows) => GpuFormats.Size(Format, Width, rows);
}
