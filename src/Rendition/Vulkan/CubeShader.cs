using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// A compute shader, run through the GPU layer, that writes one level of an <see cref="EnvironmentCube"/>, eight by
/// eight texels a group and one face per z, with <typeparamref name="TConstants"/> as its push constants. Its callers
/// make its bind groups for <see cref="Pipeline"/>, binding the level it writes as <c>target</c>.
/// </summary>
internal sealed class CubeShader<TConstants> : IDisposable where TConstants : unmanaged
{
    private readonly ComputePass _pass;

    public CubeShader(VulkanGpu gpu, string shader) => _pass = new ComputePass(gpu, shader);

    /// <summary>The pipeline the shader's bind groups are made for.</summary>
    public PipelineId Pipeline => _pass.Pipeline;

    /// <summary>
    /// Writes the whole of one level of <paramref name="target"/> with <paramref name="group"/> set. The layer moves the
    /// level to General for the dispatch and back to rest ready to sample.
    /// </summary>
    public void Record(CommandList list, BindGroupId group, CubeLevel target, TConstants constants)
    {
        int groups = (int)(target.Size + 7) / 8;
        _pass.Record(list, [group], MemoryMarshal.AsBytes(new ReadOnlySpan<TConstants>(in constants)), (groups, groups, 6));
    }

    public void Dispose() => _pass.Dispose();
}
