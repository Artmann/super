using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// What the capture from above draws into: the seven colour targets a surface shader writes, in the G-buffer's formats
/// and order, a depth, and the lit picture. They grow to the largest picture asked for and stay, so pictures of many
/// sizes don't stall the GPU; a picture is drawn into their first pixels. While no frame captures they are a single texel.
/// </summary>
internal sealed class OverheadTargets : IDisposable
{
    // Where the baked light and the baked shadow mask, or the daylight a surface takes, are among the colour targets, as
    // surface.glsl writes them.
    private const int BakedTarget = 4;
    private const int MaskTarget = 5;

    private readonly GpuDevice _gpu;
    private RenderTarget[] _colors = [];
    private RenderTarget? _depth;
    private RenderTarget? _picture;
    private RenderTarget? _outgrown;
    private GpuExtent _extent;

    public OverheadTargets(GpuDevice gpu)
    {
        _gpu = gpu;
        Make(new GpuExtent(1, 1));
    }

    /// <summary>
    /// The picture, as the game's compute shaders read it: the one the last capture was drawn into. In the frame the
    /// targets grow that is still the smaller one, which holds the capture that frame's shaders read.
    /// </summary>
    public ViewId Picture => (_outgrown ?? _picture)!.Id;

    /// <summary>Lets go of the picture the targets outgrew last frame, which waits for the GPU. Call it once a frame, before <see cref="Grow"/>.</summary>
    public void DropOutgrown()
    {
        if (_outgrown is null)
        {
            return;
        }

        // The frame in flight read it.
        _gpu.Queue.WaitIdle();
        _outgrown.Dispose();
        _outgrown = null;
    }

    /// <summary>
    /// Makes the targets again where they are too small for a picture this size, which waits for the GPU, and returns
    /// whether it did.
    /// </summary>
    public bool Grow(int width, int height)
    {
        if (width <= _extent.Width && height <= _extent.Height)
        {
            return false;
        }

        // Frames in flight still read the old targets. The picture is kept for this frame: it holds the last capture,
        // which this frame's compute shaders read before the new one is drawn.
        _gpu.Queue.WaitIdle();
        _outgrown?.Dispose();
        _outgrown = _picture;
        _picture = null;
        Release();
        Make(new GpuExtent(Math.Max((uint)width, _extent.Width), Math.Max((uint)height, _extent.Height)));
        return true;
    }

    /// <summary>Gives the lighting's group the targets it reads.</summary>
    public void Bind(ImageGroup inputs, PipelineId lighting) => inputs.Make(lighting, 1,
    [
        ("overheadBaseColor", _colors[0].Id),
        ("overheadNormal", _colors[1].Id),
        ("overheadEmissive", _colors[2].Id),
        ("overheadDepth", _depth!.Id),
        ("overheadBaked", _colors[BakedTarget].Id),
        ("overheadMask", _colors[MaskTarget].Id),
    ]);

    /// <summary>Begins the pass the surfaces are drawn in, every target cleared as the G-buffer's are, over the picture's pixels.</summary>
    public void BeginSurfaces(CommandList list, (int Width, int Height) size)
    {
        Span<ColorTarget> colors = stackalloc ColorTarget[_colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            // The baked shadow mask clears to fully lit, which is also all of the daylight.
            colors[i] = new ColorTarget(_colors[i].Id, LoadOp.Clear, i == MaskTarget ? Vector4.One : Vector4.Zero);
        }

        list.BeginRenderPass(colors, new DepthTarget(_depth!.Id, LoadOp.Clear, 0f, ReadOnly: false));
        Aim(list, size);
    }

    /// <summary>Begins the pass that lights the picture's pixels.</summary>
    public void BeginLighting(CommandList list, (int Width, int Height) size)
    {
        list.BeginRenderPass([new ColorTarget(_picture!.Id, LoadOp.Load, default)], null);
        Aim(list, size);
    }

    public void Dispose()
    {
        Release();
        _outgrown?.Dispose();
        _outgrown = null;
    }

    private void Release()
    {
        foreach (var color in _colors)
        {
            color.Dispose();
        }

        _depth?.Dispose();
        _picture?.Dispose();
    }

    private static void Aim(CommandList list, (int Width, int Height) size)
    {
        list.SetViewport(0f, 0f, size.Width, size.Height);
        list.SetScissor(0, 0, size.Width, size.Height);
    }

    private void Make(GpuExtent extent)
    {
        _extent = extent;
        var formats = GBufferPass.ColorFormats;
        _colors = new RenderTarget[formats.Length];
        for (int i = 0; i < formats.Length; i++)
        {
            _colors[i] = new RenderTarget(_gpu, formats[i], extent, TextureUsage.RenderTarget);
        }

        _depth = new RenderTarget(_gpu, GBuffer.DepthFormat, extent, TextureUsage.RenderTarget);
        _picture = new RenderTarget(_gpu, GBuffer.HdrFormat, extent, TextureUsage.RenderTarget | TextureUsage.Sampled);
    }
}
