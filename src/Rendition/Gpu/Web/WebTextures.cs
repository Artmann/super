using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>The textures of the browser's GPU layer, with what each was made as, to check views and writes against.</summary>
[SupportedOSPlatform("browser")]
internal sealed class WebTextures(Func<int> nextId)
{
    private readonly Dictionary<int, TextureDescription> _made = [];

    public TextureId Create(in TextureDescription description)
    {
        int id = nextId();
        string dimension = description.Volume ? "3d" : "2d";
        // Every texture can be sampled, as the layer promises.
        WebCalls.CreateTexture(id, description.Width, description.Height, description.Layers, description.Mips,
            WebFormats.Name(description.Format), WebFormats.Usage(description.Usage | TextureUsage.Sampled), dimension);
        _made[id] = description;
        return new TextureId(id);
    }

    public ViewId CreateView(TextureId texture, in ViewDescription description)
    {
        var made = Made(texture);
        var (mips, layers) = description.CoverIn(made);
        int id = nextId();
        WebCalls.CreateView(id, texture.Value, WebFormats.Dimension(made, description, layers), description.BaseMip, mips,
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

    private TextureDescription Made(TextureId texture) =>
        _made.TryGetValue(texture.Value, out var made) ? made : throw new ArgumentException($"There is no texture {texture.Value}.", nameof(texture));
}
