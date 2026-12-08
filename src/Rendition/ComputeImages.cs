using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The textures a compute dispatch binds by the names its shader gives them, besides the texture it writes as
/// <see cref="Output"/>: worked out each frame into arrays kept here, so a dispatch whose textures haven't changed
/// allocates nothing. An <c>image2D</c> is written, so its texture must have been made for compute writes; a
/// <c>sampler2D</c> is read smoothed and repeating, whatever the texture's own edges.
/// </summary>
internal sealed class ComputeImages(SceneStores stores, Func<ViewId> overhead)
{
    /// <summary>The name a compute shader gives the texture its dispatch writes.</summary>
    public const string Output = "outputImage";

    // Stands among the handles for the frame's capture from above, which is the renderer's own and no texture of the table.
    private static readonly TextureHandle OverheadPicture = new(-1);

    private readonly TextureHandle[] _handles = new TextureHandle[FrameShaderImage.MaxPerFrame];
    private readonly (string Name, bool Written)[] _names = new (string, bool)[FrameShaderImage.MaxPerFrame];
    private SamplerId _sampler;

    /// <summary>
    /// The handle of every texture the shader declares besides its output, in its layout's order, from the frame's
    /// images by name. One the frame doesn't have is an error, since an unbound texture can't be read.
    /// </summary>
    public ReadOnlySpan<TextureHandle> Resolve(string shader, ShaderLayout layout, ReadOnlySpan<FrameShaderImage> frame)
    {
        int count = 0;
        foreach (var (name, binding) in layout.Bindings)
        {
            if (binding.Kind is not (ResourceKind.StorageImage or ResourceKind.ImageWithSampler) || name == Output)
            {
                continue;
            }

            bool written = binding.Kind == ResourceKind.StorageImage;
            _names[count] = (name, written);
            _handles[count] = !written && name == OverheadCapture.TextureName ? OverheadPicture : Bound(shader, name, written, frame);
            count++;
        }

        return _handles.AsSpan(0, count);
    }

    /// <summary>The capture from above when a shader with these textures reads it, or 0.</summary>
    public ViewId Overhead(ReadOnlySpan<TextureHandle> images) => images.Contains(OverheadPicture) ? overhead() : default;

    /// <summary>Whether the table's slots still hold the textures a group was made for. A texture's slot is used again.</summary>
    public bool Same(ReadOnlySpan<TextureHandle> images, GpuTexture[]? made)
    {
        for (int i = 0; i < images.Length; i++)
        {
            if (images[i] != OverheadPicture && !ReferenceEquals(stores.Resources.Textures.TextureAt(images[i].Index), made![i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A bind group's images for the handles <see cref="Resolve"/> gave last, then <paramref name="output"/> when the
    /// dispatch writes one, with the table's <paramref name="textures"/> they are views of.
    /// </summary>
    public GroupImage[] Group(ReadOnlySpan<TextureHandle> images, GpuTexture? output, out GpuTexture[] textures)
    {
        var group = new GroupImage[images.Length + (output is null ? 0 : 1)];
        textures = new GpuTexture[images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            var (name, written) = _names[i];
            if (images[i] == OverheadPicture)
            {
                group[i] = new GroupImage(name, overhead(), Sampler());
                continue;
            }

            textures[i] = stores.Resources.Textures.TextureAt(images[i].Index);
            group[i] = written
                ? new GroupImage(name, textures[i].WholeView, Use: GroupImageUse.Written)
                : new GroupImage(name, textures[i].WholeView, Sampler());
        }

        if (output is not null)
        {
            group[^1] = new GroupImage(Output, output.WholeView, Use: GroupImageUse.Written);
        }

        return group;
    }

    // The frame's texture of that name, which must be live, and made for compute writes when the shader writes it.
    private TextureHandle Bound(string shader, string name, bool written, ReadOnlySpan<FrameShaderImage> frame)
    {
        int found = 0;
        while (found < frame.Length && frame[found].Name != name)
        {
            found++;
        }

        if (found == frame.Length)
        {
            throw new ArgumentException($"Compute shader {shader} reads texture '{name}', which the frame doesn't bind.");
        }

        var handle = frame[found].Texture;
        var textures = stores.Resources.Textures;
        if (!textures.IsLive(handle.Index))
        {
            throw new ArgumentException($"The texture '{name}' of compute shader {shader} does not exist.");
        }

        return written && !textures.TextureAt(handle.Index).ComputeWritable
            ? throw new ArgumentException($"Compute shader {shader} writes texture '{name}', which was not created for compute writes.")
            : handle;
    }

    private SamplerId Sampler()
    {
        if (_sampler.Value == 0)
        {
            _sampler = stores.Gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear, SamplerAddress.Repeat));
        }

        return _sampler;
    }
}
