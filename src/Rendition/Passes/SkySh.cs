using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Rendition.Passes;

/// <summary>
/// Projects the sky cube the light probes read past the scene onto L1 spherical harmonics, per colour, into a 64-byte
/// buffer that chunks.glsl reads at set 0, binding 12: four vec4s, coefficient k's red, green and blue and its
/// luminance, unscaled by the environment's intensity. sky_sh.comp reads the cube's 16² mip, each texel weighted by its
/// solid angle, as a compute pass of the GPU layer. Recorded only on frames that draw a chunk's bake. See "Chunk
/// transfer" in docs/design.md.
/// </summary>
internal sealed class SkySh : IDisposable
{
    /// <summary>The buffer's size: four coefficients of four floats.</summary>
    public const int Size = 4 * 16;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly BufferId _buffer;
    private readonly ViewId _sky;
    private readonly ComputePass _pass;
    private readonly BindGroupId _group;
    private readonly CommandList _commands = new();

    /// <param name="sky">The sky cube, which keeps its view for the renderer's life and rests in the shader-read layout.</param>
    public SkySh((VulkanContext Context, VulkanGpu Gpu) device, ImageView sky)
    {
        var (context, gpu) = device;
        _context = context;
        _gpu = gpu;
        _buffer = gpu.CreateBuffer(new BufferDescription(Size, BufferUsage.Storage | BufferUsage.CopySource | BufferUsage.CopyDestination));
        // No sky light until the first projection.
        gpu.WriteBuffer(_buffer, 0, new byte[Size]);

        _pass = new ComputePass(gpu, "sky_sh.comp");
        _sky = gpu.Bridge.Adopt(new AdoptedView(sky, default, default));
        var sampler = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        _group = gpu.CreateBindGroup(_pass.Pipeline, 0, [Bind.Image("sky", _sky, sampler), Bind.Buffer("projected", _buffer)]);
    }

    /// <summary>The projected sky, for the frame's set 0, binding 12.</summary>
    public Buffer Handle => _gpu.Bridge.BufferOf(_buffer).Handle;

    /// <summary>
    /// Projects the sky. The layer's barriers keep the write after the scene's earlier frames' reads, and the G-buffer
    /// pass's read after the write.
    /// </summary>
    public void Record(CommandBuffer cmd)
    {
        _commands.Reset();
        _pass.Record(_commands, [_group], [], (1, 1, 1));
        _gpu.Bridge.Play(_commands, cmd);
    }

    /// <summary>Projects the sky now and waits, then reads the coefficients back. Stalls the GPU, so for tests.</summary>
    public Vector4[] Project()
    {
        var read = _gpu.CreateBuffer(new BufferDescription(Size, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        var bytes = new byte[Size];
        try
        {
            _gpu.SubmitLikeAFrame(_context, cmd =>
            {
                Record(cmd);
                _commands.Reset();
                _commands.CopyToBuffer(_buffer, 0, read, 0, Size);
                _gpu.Bridge.Play(_commands, cmd);
                _gpu.ReadBuffer(read, bytes);
            });
            if (!_gpu.ReadBuffer(read, bytes))
            {
                throw new InvalidOperationException("The projected sky wasn't read back after its submit was waited for.");
            }
        }
        finally
        {
            _gpu.Destroy(read);
        }

        return MemoryMarshal.Cast<byte, Vector4>(bytes).ToArray();
    }

    public void Dispose()
    {
        _gpu.Destroy(_group);
        _gpu.Bridge.Release(_sky);
        _pass.Dispose();
        _gpu.Destroy(_buffer);
    }
}
