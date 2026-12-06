using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Records the game's compute dispatches before the first scene pass, then the copies of the storage buffers the CPU
/// reads back.
/// </summary>
internal sealed class FrameComputeStage(SceneStores stores, RendererStorageBuffers buffers) : IDisposable
{
    private const string OutputImage = "outputImage";

    private readonly Dictionary<string, (ComputePass Pass, ShaderLayout Layout)> _kernels = new(StringComparer.Ordinal);
    private readonly Binding[] _bindings = new Binding[FrameRing.Count * FrameComputeDispatch.MaxPerFrame];
    private long _frame;

    /// <summary>
    /// Makes or keeps each dispatch's bind group for this frame slot, and picks up the reads that have arrived. Runs
    /// before the frame is recorded, while the slot's last frame is done.
    /// </summary>
    public void Prepare(in FrameShaderInputs inputs)
    {
        buffers.Collect(++_frame);
        var dispatches = inputs.Compute;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dispatches.Length, FrameComputeDispatch.MaxPerFrame, nameof(inputs));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputs.Buffers.Length, FrameShaderBuffer.MaxPerFrame, nameof(inputs));
        int first = stores.Ring.Index * FrameComputeDispatch.MaxPerFrame;
        for (int i = 0; i < dispatches.Length; i++)
        {
            ref readonly var request = ref dispatches[i];
            if (!request.Groups.Valid)
            {
                throw new ArgumentException("A compute dispatch needs workgroup counts from 1 to 65535.", nameof(inputs));
            }

            var (pass, layout) = Kernel(request.Shader);
            var texture = Target(request, layout);
            var bound = Buffers(request.Shader, layout, inputs.Buffers);
            ref var binding = ref _bindings[first + i];
            if (binding.Pass == pass && binding.Texture == texture && binding.Buffers.AsSpan().SequenceEqual(bound))
            {
                continue;
            }

            binding.Group?.Dispose();
            binding = default;
            var group = new ImageGroup(stores.Gpu, default);
            try
            {
                ReadOnlySpan<GroupImage> images = texture is null ? [] : [new GroupImage(OutputImage, texture.WholeView, Use: GroupImageUse.Written)];
                group.Make(pass.Pipeline, 0, images, bound);
                binding = new Binding(pass, texture, bound, group);
            }
            catch
            {
                group.Dispose();
                throw;
            }
        }
    }

    // The image the shader writes as outputImage: the dispatch's texture, which must be there when the shader declares it.
    private GpuTexture? Target(in FrameComputeDispatch request, ShaderLayout layout)
    {
        bool declared = layout.TryFind(OutputImage, out _);
        if (request.Texture is not { } handle)
        {
            return declared
                ? throw new ArgumentException($"Compute shader {request.Shader} writes {OutputImage}, so its dispatch needs a texture.")
                : null;
        }

        var textures = stores.Resources.Textures;
        if (!textures.IsLive(handle.Index))
        {
            throw new ArgumentException($"The texture of compute shader {request.Shader} does not exist.");
        }

        var texture = textures.TextureAt(handle.Index);
        if (!texture.ComputeWritable)
        {
            throw new ArgumentException("The texture was not created for compute writes.");
        }

        return declared ? texture : throw new ArgumentException($"Compute shader {request.Shader} has no {OutputImage} for its texture.");
    }

    // Every storage buffer the shader declares, from the frame's buffers by name. One the frame doesn't have is an error,
    // since an unbound buffer can't be read; the frame's other buffers are for other shaders.
    private (string Name, BufferId Buffer)[] Buffers(string shader, ShaderLayout layout, ReadOnlySpan<FrameShaderBuffer> frame)
    {
        var bound = new List<(string, BufferId)>();
        foreach (var (name, binding) in layout.Bindings)
        {
            if (binding.Kind != ResourceKind.StorageBuffer)
            {
                continue;
            }

            int found = IndexOf(frame, name);
            if (found < 0)
            {
                throw new ArgumentException($"Compute shader {shader} reads storage buffer '{name}', which the frame doesn't bind.");
            }

            bound.Add((name, buffers.BufferOf(frame[found].Buffer)));
        }

        // In name order, so the same buffers compare equal from frame to frame.
        bound.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return [.. bound];
    }

    private static int IndexOf(ReadOnlySpan<FrameShaderBuffer> buffers, string name)
    {
        for (int i = 0; i < buffers.Length; i++)
        {
            if (buffers[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    // The kernel's pass, and the bindings its shader declares, read from its unoptimized build as the GPU layer reads them.
    private (ComputePass Pass, ShaderLayout Layout) Kernel(string shader)
    {
        if (string.IsNullOrEmpty(shader) || !shader.EndsWith(".comp", StringComparison.Ordinal) || Path.GetFileName(shader) != shader)
        {
            throw new ArgumentException("A compute shader must be a file name ending in .comp.", nameof(shader));
        }

        if (!_kernels.TryGetValue(shader, out var kernel))
        {
            kernel = (new ComputePass(stores.Gpu, shader), ShaderLayout.Load(shader));
            _kernels.Add(shader, kernel);
        }

        return kernel;
    }

    /// <summary>Records the dispatches in order, then a copy of each buffer the CPU reads back.</summary>
    public void Record(CommandList list, in FrameShaderInputs inputs)
    {
        var dispatches = inputs.Compute;
        int first = stores.Ring.Index * FrameComputeDispatch.MaxPerFrame;
        for (int i = 0; i < dispatches.Length; i++)
        {
            ref readonly var request = ref dispatches[i];
            ref readonly var binding = ref _bindings[first + i];
            var parameters = request.Parameters;
            var constants = MemoryMarshal.AsBytes(new ReadOnlySpan<System.Numerics.Vector4>(in parameters));
            var groups = request.Groups;
            binding.Pass!.Record(list, [binding.Group!.Id], constants, (groups.X, groups.Y, groups.Z));
        }

        foreach (var buffer in inputs.ReadBacks)
        {
            buffers.RecordRead(list, buffer);
        }
    }

    public void Dispose()
    {
        foreach (var binding in _bindings)
        {
            binding.Group?.Dispose();
        }

        foreach (var (pass, _) in _kernels.Values)
        {
            pass.Dispose();
        }
    }

    private readonly record struct Binding(ComputePass? Pass, GpuTexture? Texture, (string Name, BufferId Buffer)[] Buffers, ImageGroup? Group);
}
