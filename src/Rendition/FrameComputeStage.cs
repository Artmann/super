using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Records the game's compute dispatches before the first scene pass, then the copies of the storage buffers the CPU
/// reads back.
/// </summary>
internal sealed class FrameComputeStage(SceneStores stores, RendererStorageBuffers buffers, Func<ViewId> overhead) : IDisposable
{
    private readonly Dictionary<string, (ComputePass Pass, ShaderLayout Layout)> _kernels = new(StringComparer.Ordinal);
    private readonly Binding[] _bindings = new Binding[FrameRing.Count * FrameComputeDispatch.MaxPerFrame];

    // The handles of the buffers a dispatch binds, in the order its shader declares them, worked out each frame here
    // so a dispatch whose buffers haven't changed allocates nothing.
    private readonly StorageBufferHandle[] _handles = new StorageBufferHandle[FrameShaderBuffer.MaxPerFrame];
    private readonly string[] _names = new string[FrameShaderBuffer.MaxPerFrame];

    private readonly ComputeImages _images = new(stores, overhead);
    private long _frame;

    /// <summary>How many frames the stage has prepared, which numbers the reads they ask for.</summary>
    internal long Frame => _frame;

    /// <summary>
    /// Makes or keeps each dispatch's bind group for this frame slot, and picks up the reads that have arrived. Runs
    /// before the frame is recorded, while the slot's last frame is done.
    /// </summary>
    public void Prepare(in FrameShaderInputs inputs)
    {
        _frame++;
        buffers.Collect();
        var dispatches = inputs.Compute;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dispatches.Length, FrameComputeDispatch.MaxPerFrame, nameof(inputs));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputs.Buffers.Length, FrameShaderBuffer.MaxPerFrame, nameof(inputs));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputs.Images.Length, FrameShaderImage.MaxPerFrame, nameof(inputs));
        int first = stores.Ring.Index * FrameComputeDispatch.MaxPerFrame;
        for (int i = 0; i < dispatches.Length; i++)
        {
            ref readonly var request = ref dispatches[i];
            if (!request.Groups.Valid)
            {
                throw new ArgumentException("A compute dispatch needs workgroup counts from 1 to 65535.", nameof(inputs));
            }

            var (pass, layout) = Kernel(request.Shader);
            var wanted = new Wanted(pass, Target(request, layout), _handles.AsSpan(0, Buffers(request.Shader, layout, inputs.Buffers)),
                _images.Resolve(request.Shader, layout, inputs.Images));
            int slot = first + i;
            int end = first + FrameComputeDispatch.MaxPerFrame;
            if (!Reuse(slot, end, wanted))
            {
                Park(slot, end);
                _bindings[slot] = Bind(wanted);
            }
        }
    }

    // Puts the slot's group that was made for these at the slot, and returns whether there was one. A frame may queue
    // other dispatches than the slot's last one did, so the group is looked for among the slot's later ones too.
    private bool Reuse(int slot, int end, in Wanted wanted)
    {
        for (int at = slot; at < end; at++)
        {
            if (Fits(_bindings[at], wanted))
            {
                (_bindings[slot], _bindings[at]) = (_bindings[at], _bindings[slot]);
                return true;
            }
        }

        return false;
    }

    // Empties the slot for a new group: the one in it moves to a later free place, for the frame it suits, or goes.
    private void Park(int slot, int end)
    {
        int free = slot + 1;
        while (free < end && _bindings[free].Group is not null)
        {
            free++;
        }

        if (free < end)
        {
            _bindings[free] = _bindings[slot];
        }
        else
        {
            _bindings[slot].Group?.Dispose();
        }

        _bindings[slot] = default;
    }

    // Whether the group was made for these. Handles are never used again once destroyed, unlike the GPU layer's buffer
    // ids, so a buffer made in place of a destroyed one never matches the group made for that one. A texture's slot is
    // used again, so its texture is compared too.
    private bool Fits(in Binding binding, in Wanted wanted) =>
        binding.Pass == wanted.Pass && binding.Texture == wanted.Texture && wanted.Handles.SequenceEqual(binding.Handles)
        && wanted.Images.SequenceEqual(binding.Images) && _images.Same(wanted.Images, binding.ImageTextures)
        && binding.Overhead == _images.Overhead(wanted.Images);

    // A bind group for what the dispatch wants, with its buffers under the names in _names.
    private Binding Bind(in Wanted wanted)
    {
        var group = new ImageGroup(stores.Gpu, default);
        try
        {
            var images = _images.Group(wanted.Images, wanted.Texture, out var textures);
            var bound = new (string Name, BufferId Buffer)[wanted.Handles.Length];
            for (int b = 0; b < bound.Length; b++)
            {
                bound[b] = (_names[b], buffers.BufferOf(wanted.Handles[b]));
            }

            group.Make(wanted.Pass.Pipeline, 0, images, bound);
            return new Binding(wanted.Pass, wanted.Texture, wanted.Handles.ToArray(), group)
            {
                Images = wanted.Images.ToArray(), ImageTextures = textures, Overhead = _images.Overhead(wanted.Images),
            };
        }
        catch
        {
            group.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Makes the kernels among <paramref name="names"/> again from their shaders, with the bindings they now declare,
    /// and returns how many there were. Their bind groups are made again as their slots come round.
    /// </summary>
    public int Reload(IReadOnlySet<string> names)
    {
        var changed = _kernels.Keys.Where(names.Contains).ToArray();
        if (changed.Length == 0)
        {
            return 0;
        }

        // The old pipelines and groups may still be in a frame in flight.
        stores.Gpu.Queue.WaitIdle();
        foreach (string shader in changed)
        {
            var (pass, _) = _kernels[shader];
            for (int i = 0; i < _bindings.Length; i++)
            {
                if (_bindings[i].Pass == pass)
                {
                    _bindings[i].Group?.Dispose();
                    _bindings[i] = default;
                }
            }

            pass.Dispose();
            _kernels.Remove(shader);
        }

        return changed.Length;
    }

    // The image the shader writes as outputImage: the dispatch's texture, which must be there when the shader declares it.
    private GpuTexture? Target(in FrameComputeDispatch request, ShaderLayout layout)
    {
        bool declared = layout.TryFind(ComputeImages.Output, out _);
        if (request.Texture is not { } handle)
        {
            return declared
                ? throw new ArgumentException($"Compute shader {request.Shader} writes {ComputeImages.Output}, so its dispatch needs a texture.")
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

        return declared ? texture : throw new ArgumentException($"Compute shader {request.Shader} has no {ComputeImages.Output} for its texture.");
    }

    // Fills _names and _handles with every storage buffer the shader declares, in its layout's order, from the frame's
    // buffers by name, and returns how many. One the frame doesn't have is an error, since an unbound buffer can't be
    // read; the frame's other buffers are for other shaders.
    private int Buffers(string shader, ShaderLayout layout, ReadOnlySpan<FrameShaderBuffer> frame)
    {
        int count = 0;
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

            _names[count] = name;
            _handles[count] = frame[found].Buffer;
            count++;
        }

        return count;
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
            buffers.RecordRead(list, buffer, _frame);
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

    // What a dispatch binds: its kernel, the texture it writes, and its buffers' and named textures' handles.
    private readonly ref struct Wanted(
        ComputePass pass, GpuTexture? texture, ReadOnlySpan<StorageBufferHandle> handles, ReadOnlySpan<TextureHandle> images)
    {
        public ComputePass Pass { get; } = pass;
        public GpuTexture? Texture { get; } = texture;
        public ReadOnlySpan<StorageBufferHandle> Handles { get; } = handles;
        public ReadOnlySpan<TextureHandle> Images { get; } = images;
    }

    private readonly record struct Binding(ComputePass? Pass, GpuTexture? Texture, StorageBufferHandle[]? Handles, ImageGroup? Group)
    {
        // The textures bound by name, as the frame named them and as the table held them when the group was made.
        public TextureHandle[]? Images { get; init; }
        public GpuTexture[]? ImageTextures { get; init; }

        // The capture from above the group reads, or 0 for none.
        public ViewId Overhead { get; init; }
    }
}
