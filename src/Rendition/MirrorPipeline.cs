using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// How the planar reflection draws: mirror.vert and mirror.frag, culled and two-sided, and a set of their own with the
/// light probes' atlases, the sun's cascades and the environment's irradiance. See <see cref="PlanarStage"/>.
/// </summary>
internal sealed unsafe class MirrorPipeline : IDisposable
{
    // Where the surface stands, faces and is skinned, and its texture coordinates: what mirror.vert reads.
    private static readonly VertexLayout[] MirrorVertices = SceneDraws.Reading(0, 1, 3, 4, 5);

    private readonly VulkanGpu _gpu;
    private readonly ResourceTable _resources;
    private readonly LitCaptureGroup _lights;
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];

    // The mirror's two layers and its depth, adopted into the layer; see Draw.
    private readonly AdoptedTarget[] _held;

    public MirrorPipeline((VulkanContext Context, VulkanGpu Gpu) device, DescriptorKit kit, ResourceTable resources)
    {
        _held = [new(device.Gpu), new(device.Gpu), new(device.Gpu)];
        _gpu = device.Gpu;
        _resources = resources;
        _lights = new LitCaptureGroup(device.Gpu, (kit.Linear, kit.Shadow), "mirrorSunShadow", environment: true);
        _list = new SceneList(device, kit.FrameGroup, resources, _lights.Layout);

        var hdr = new ColorTargetState(VulkanFormats.ToGpu(GBuffer.HdrFormat));
        _pipelines.Add(_list.Make(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("mirror.vert"),
            FragmentShader = _gpu.CreateShader("mirror.frag"),
            Targets = [hdr, hdr],
            Vertices = MirrorVertices,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        }));
    }

    /// <summary>
    /// Points the mirror at the light probes' atlases and the environment's irradiance, for the soft light, and at the
    /// sun's cascades. Call again, while the GPU is idle, whenever any is made anew.
    /// </summary>
    public void WriteSet(in LitCaptureTextures textures) => _lights.Write(textures);

    /// <summary>
    /// Draws the scene's solid surfaces into the mirror's targets, both layers cleared to nothing drawn and the depth to
    /// the far plane. <see cref="MirrorTargets"/> moves them to drawing first and on after, so they are adopted held.
    /// </summary>
    public void Draw(CommandBuffer cmd, DescriptorSet frameSet, in SceneGeometry geometry, MirrorTargets targets)
    {
        var into = _list.Begin();
        into.Commands.SetBindGroup(0, _gpu.Bridge.Adopt(frameSet));
        into.Commands.SetBindGroup(2, _lights.Id);
        var (color, depth, extent) = (targets.Color, targets.Depth, targets.Extent);
        ReadOnlySpan<ColorTarget> layers =
        [
            new(_held[0].ForHeld(color.LayerViews[0], color.Image, extent), LoadOp.Clear, default),
            new(_held[1].ForHeld(color.LayerViews[1], color.Image, extent), LoadOp.Clear, default),
        ];
        into.Commands.BeginRenderPass(layers, new DepthTarget(_held[2].ForHeld(depth.View, depth.Image, extent), LoadOp.Clear, 0f, ReadOnly: false));
        SceneDraws.Record(into, new ScenePipelines(_pipelines, _resources), geometry, new SceneDrawOptions(ScenePass.Opaque));
        into.Commands.EndPass();
        _list.Play(cmd);
    }

    public void Dispose()
    {
        foreach (var held in _held)
        {
            held.Dispose();
        }

        _list.Dispose();
        _lights.Dispose();
    }
}
