using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The textures of the browser's GPU layer, with what each was made as, to check views and writes against. Without
/// <paramref name="readsBlocks"/> the GPU has no block-compressed formats, so those textures are unpacked as they're
/// written. See <see cref="UnpackedBlocks"/>.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebTextures(Func<int> nextId, bool readsBlocks)
{
    // How many rows are unpacked at a time, so a large texture never has all its pixels in the page's memory at once.
    private const int UnpackedRows = 64;

    private readonly Dictionary<int, TextureDescription> _made = [];

    public TextureId Create(in TextureDescription description)
    {
        int id = nextId();
        string dimension = description.Volume ? "3d" : "2d";
        int leftOut = LeftOut(description);
        // Every texture can be sampled, as the layer promises.
        WebCalls.CreateTexture(id, Math.Max(description.Width >> leftOut, 1), Math.Max(description.Height >> leftOut, 1), description.Layers, description.Mips - leftOut,
            Unpacked(description.Format)?.Name ?? WebFormats.Name(description.Format), WebFormats.Usage(description.Usage | TextureUsage.Sampled), dimension);
        _made[id] = description;
        return new TextureId(id);
    }

    public ViewId CreateView(TextureId texture, in ViewDescription description)
    {
        var made = Made(texture);
        var (mips, layers) = description.CoverIn(made);
        int leftOut = LeftOut(made);
        int first = Math.Max(description.BaseMip - leftOut, 0);
        int id = nextId();
        WebCalls.CreateView(id, texture.Value, WebFormats.Dimension(made, description, layers), first, Math.Max(description.BaseMip + mips - leftOut - first, 1),
            made.Volume ? 0 : description.BaseLayer, layers);
        return new ViewId(id);
    }

    public void Write(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes)
    {
        var made = Made(texture);
        int rows = write.RowsIn(made, bytes.Length);
        int width = Math.Max(made.Width >> write.Mip, 1);
        int block = GpuFormats.BlockRows(made.Format);
        int bytesPerRow = GpuFormats.Size(made.Format, width, block);
        if (Unpacked(made.Format) is { } plain)
        {
            int mip = write.Mip - LeftOut(made);
            for (int row = 0; mip >= 0 && row < rows; row += UnpackedRows)
            {
                int band = Math.Min(UnpackedRows, rows - row);
                var blocks = bytes.Slice(row / block * bytesPerRow, GpuFormats.Size(made.Format, width, band));
                WebCalls.WriteTexture(texture.Value, mip, write.Layer, write.FirstRow + row, width, band, width * plain.TexelSize,
                    UnpackedBlocks.Unpack(made.Format, blocks, width, band));
            }

            return;
        }

        // A block-compressed write covers whole blocks, as WebGPU counts the texels of a mip smaller than one.
        int texelsWide = (width + block - 1) / block * block;
        int texelRows = (rows + block - 1) / block * block;
        WebCalls.WriteTexture(texture.Value, write.Mip, write.Layer, write.FirstRow, texelsWide, texelRows, bytesPerRow, WebPageCalls.Writable(bytes));
    }

    public void Destroy(TextureId texture)
    {
        _made.Remove(texture.Value);
        WebCalls.DestroyTexture(texture.Value);
    }

    private (string Name, int TexelSize)? Unpacked(GpuFormat format) => readsBlocks ? null : UnpackedBlocks.For(format);

    private int LeftOut(in TextureDescription made) => Unpacked(made.Format) is null ? 0 : UnpackedBlocks.LeftOut(made);

    private TextureDescription Made(TextureId texture) =>
        _made.TryGetValue(texture.Value, out var made) ? made : throw new ArgumentException($"There is no texture {texture.Value}.", nameof(texture));
}
