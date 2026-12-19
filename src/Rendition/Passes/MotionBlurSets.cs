using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>What motion blur reads: the picture it blurs, and the scene's depth and motion.</summary>
internal readonly record struct MotionBlurReads(ViewId Source, ViewId Depth, ViewId Motion)
{
    /// <summary>Blurs <paramref name="source"/> by the motion and depth in <paramref name="targets"/>.</summary>
    public static MotionBlurReads Of(ViewId source, GBuffer targets) => new(source, targets.Depth.Id, targets.Motion.Id);
}

/// <summary>
/// The layers motion blur works in: the longest streak in each 8x8 block of the scene and in each tile, and the blurred
/// picture before it is copied back.
/// </summary>
internal sealed class MotionBlurLayers : IDisposable
{
    public MotionBlurLayers(GpuDevice gpu, GpuExtent scene, GpuExtent display)
    {
        uint tile = (uint)MotionBlurConstants.TileFor((int)scene.Width);
        Blocks = new RenderTarget(gpu, GBuffer.MotionFormat, Cover(scene, 8), TextureUsage.RenderTarget);
        Tiles = new RenderTarget(gpu, GBuffer.MotionFormat, Cover(scene, tile), TextureUsage.RenderTarget);
        Blurred = new RenderTarget(gpu, GBuffer.HdrFormat, display, TextureUsage.RenderTarget);
    }

    public RenderTarget Blocks { get; }

    public RenderTarget Tiles { get; }

    public RenderTarget Blurred { get; }

    public void Dispose()
    {
        Blocks.Dispose();
        Tiles.Dispose();
        Blurred.Dispose();
    }

    // How many squares `side` pixels wide it takes to cover the scene.
    private static GpuExtent Cover(GpuExtent scene, uint side) =>
        new(Math.Max((scene.Width + side - 1) / side, 1), Math.Max((scene.Height + side - 1) / side, 1));
}

/// <summary>
/// The bind groups motion blur's passes read. The streaks, depth and motion are read through a nearest sampler, and the
/// picture through a linear one, since the gather samples between its pixels.
/// </summary>
internal sealed class MotionBlurSets : IDisposable
{
    private readonly SamplerId _point;

    public MotionBlurSets(GpuDevice gpu)
    {
        _point = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        var linear = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        Reduce = new ImageGroup(gpu, linear);
        Tiles = new ImageGroup(gpu, linear);
        Gather = new ImageGroup(gpu, linear);
        Apply = new ImageGroup(gpu, linear);
    }

    public ImageGroup Reduce { get; }

    public ImageGroup Tiles { get; }

    public ImageGroup Gather { get; }

    public ImageGroup Apply { get; }

    /// <summary>Points the groups for <paramref name="pipelines"/> at what they read. Frames still in flight must have finished.</summary>
    public void Write(in MotionBlurReads reads, MotionBlurLayers layers, (PipelineId Reduce, PipelineId Tiles, PipelineId Gather, PipelineId Apply) pipelines)
    {
        var depth = new GroupImage("depthTexture", reads.Depth, _point);
        var motion = new GroupImage("motionTexture", reads.Motion, _point);
        Reduce.Make(pipelines.Reduce, 1, [depth, motion]);
        Tiles.Make(pipelines.Tiles, 1, [new GroupImage("blockTexture", layers.Blocks.Id, _point)]);
        Gather.Make(pipelines.Gather, 1,
            [("colorTexture", reads.Source), depth, motion, new GroupImage("tileTexture", layers.Tiles.Id, _point)]);
        Apply.Make(pipelines.Apply, 1, [new GroupImage("blurredTexture", layers.Blurred.Id, _point)]);
    }

    public void Dispose()
    {
        Reduce.Dispose();
        Tiles.Dispose();
        Gather.Dispose();
        Apply.Dispose();
    }
}
