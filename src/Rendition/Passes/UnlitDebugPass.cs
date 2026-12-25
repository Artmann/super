using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// The unlit debug view (<see cref="DebugView.Unlit"/>), which the wireframe view (<see cref="DebugView.Wireframe"/>)
/// shows its lines through: unlit_debug.frag writes the G-buffer's base colour into the lit HDR target, in place of the
/// lighting pass, and sky blue where nothing was drawn. It reads the G-buffer through the lighting pass's group, so it
/// needs no group of its own, and goes through the GPU layer, so it works on every backend.
/// </summary>
internal sealed class UnlitDebugPass : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly PipelineId _pipeline;

    /// <param name="gpu">The GPU layer.</param>
    /// <param name="frameSetLayout">Group 0: the frame's uniforms, which the shader doesn't read.</param>
    /// <param name="lightingGroup">Group 1: the lighting pass's textures, among them the base colour and the depth.</param>
    public UnlitDebugPass(GpuDevice gpu, GroupLayoutId frameSetLayout, GroupLayoutId lightingGroup)
    {
        _gpu = gpu;
        _pipeline = _gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("fullscreen.vert"),
            FragmentShader = _gpu.CreateShader("unlit_debug.frag"),
            Targets = [new ColorTargetState(GBuffer.HdrFormat)],
            Groups = [frameSetLayout, lightingGroup],
        });
    }

    /// <summary>Writes every pixel of the lit image from the G-buffer in <paramref name="lightingGroup"/>.</summary>
    public void Record(CommandList list, GBuffer targets, BindGroupId frameSet, BindGroupId lightingGroup)
    {
        list.BeginRenderPass([new ColorTarget(targets.Hdr.Id, LoadOp.DontCare, default)], null);
        list.SetPipeline(_pipeline);
        list.SetBindGroups([frameSet, lightingGroup]);
        list.Draw(3, 1, 0, 0);
        list.EndPass();
    }

    public void Dispose()
    {
        _gpu.Destroy(_pipeline);
    }
}
