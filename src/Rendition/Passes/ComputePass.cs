using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// Runs one compute shader through the GPU layer. Each <see cref="Record"/> is a compute pass of its own with one
/// dispatch, and every dispatch sees what the ones before it wrote.
/// </summary>
internal sealed class ComputePass : IDisposable
{
    private readonly GpuDevice _device;

    /// <summary>
    /// A pass running <paramref name="shader"/>, such as <c>exposure.comp</c>, with the shared group layouts in
    /// <paramref name="layouts"/>, as <see cref="FullscreenPass"/> takes them.
    /// </summary>
    public ComputePass(GpuDevice device, string shader, ReadOnlySpan<GroupLayoutId> layouts = default)
    {
        _device = device;
        Pipeline = device.CreateComputePipeline(new ComputePipelineDescription { Shader = device.CreateShader(shader), Groups = layouts });
    }

    /// <summary>The pass's pipeline, which its bind groups are made for.</summary>
    public PipelineId Pipeline { get; }

    /// <summary>
    /// Records one dispatch of <paramref name="workgroups"/>, with
    /// each of <paramref name="groups"/> set at its index, where an id of 0 leaves that group unset.
    /// </summary>
    public void Record(CommandList commands, ReadOnlySpan<BindGroupId> groups, ReadOnlySpan<byte> constants, (int X, int Y, int Z) workgroups)
    {
        commands.BeginComputePass();
        commands.SetPipeline(Pipeline);
        commands.SetBindGroups(groups);
        if (!constants.IsEmpty)
        {
            commands.SetConstants(constants);
        }

        commands.Dispatch(workgroups.X, workgroups.Y, workgroups.Z);
        commands.EndPass();
    }

    public void Dispose() => _device.Destroy(Pipeline);
}
