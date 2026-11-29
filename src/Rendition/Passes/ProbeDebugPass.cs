using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The probe debug view (<see cref="DebugView.Probes"/>): after glass and particles, probe_debug.vert draws a small
/// sphere round every light probe of the finest cascade and of the fixed grid into the lit HDR target, and
/// probe_debug.frag shades it from the probe's own irradiance tile, through the GPU layer. It reads the atlases
/// through the lighting pass's group, so it needs no group of its own and works on any GPU that runs the probes, traced
/// or not. The layer moves Hdr and depth to drawing and back.
/// See "Light probes" in docs/design.md.
/// </summary>
internal sealed class ProbeDebugPass : IDisposable
{
    // Must match probe_debug.vert.
    private const uint Segments = 12;
    private const uint Rings = 8;

    /// <summary>Vertices in one sphere: two triangles for each quad of its segments and rings.</summary>
    public const uint VerticesPerSphere = Segments * Rings * 6;

    private readonly VulkanGpu _gpu;
    private readonly PipelineId _pipeline;

    /// <param name="gpu">The GPU layer.</param>
    /// <param name="frameSetLayout">Group 0: the frame's uniforms, which say where the probes are.</param>
    /// <param name="lightingGroup">Group 1: the lighting pass's textures, among them the probe atlases.</param>
    public ProbeDebugPass(VulkanGpu gpu, GroupLayoutId frameSetLayout, GroupLayoutId lightingGroup)
    {
        _gpu = gpu;

        // Opaque, so the spheres hide each other and anything behind them: reversed-Z, nearer is greater. The frame set is
        // made outside the layer, so its layout is lent; the lighting group is the layer's own.
        _pipeline = _gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("probe_debug.vert"),
            FragmentShader = _gpu.CreateShader("probe_debug.frag"),
            Targets = [new ColorTargetState(GBuffer.HdrFormat)],
            Depth = new DepthState(GBuffer.DepthFormat, CompareFunction.Greater, Write: true),
            Cull = CullMode.Back,
            Groups = [frameSetLayout, lightingGroup],
        });
    }

    /// <summary>
    /// Draws <paramref name="spheres"/> spheres over the lit image: the finest cascade's probes, then the fixed grid's.
    /// Depth is written while the spheres draw, so they hide each other.
    /// </summary>
    public void Record(CommandList list, GBuffer targets, BindGroupId frameSet, BindGroupId lightingGroup, uint spheres)
    {
        list.BeginRenderPass(
            [new ColorTarget(targets.Hdr.Id, LoadOp.Load, default)],
            new DepthTarget(targets.Depth.Id, LoadOp.Load, 0f, ReadOnly: false));
        list.SetPipeline(_pipeline);
        list.SetBindGroups([frameSet, lightingGroup]);
        list.Draw((int)VerticesPerSphere, (int)spheres, 0, 0);
        list.EndPass();
    }

    public void Dispose()
    {
        _gpu.Destroy(_pipeline);
    }
}
