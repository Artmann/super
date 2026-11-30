using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>Records the game's compute dispatches before the first scene pass.</summary>
internal sealed class FrameComputeStage(SceneStores stores) : IDisposable
{
    private readonly Dictionary<string, ComputePass> _kernels = new(StringComparer.Ordinal);
    private readonly Binding[] _bindings = new Binding[FrameRing.Count * FrameComputeDispatch.MaxPerFrame];

    public void Prepare(ReadOnlySpan<FrameComputeDispatch> dispatches)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dispatches.Length, FrameComputeDispatch.MaxPerFrame, nameof(dispatches));
        int first = stores.Ring.Index * FrameComputeDispatch.MaxPerFrame;
        for (int i = 0; i < dispatches.Length; i++)
        {
            ref readonly var request = ref dispatches[i];
            var texture = Target(request);
            var pass = Kernel(request.Shader);
            ref var binding = ref _bindings[first + i];
            if (binding.Pass != pass || binding.Texture != texture)
            {
                binding.Group?.Dispose();
                var group = new ImageGroup(stores.Gpu, default);
                try
                {
                    group.Make(pass.Pipeline, 0, [new GroupImage("outputImage", texture.WholeView, Use: GroupImageUse.Written)]);
                    binding = new Binding(pass, texture, group);
                }
                catch
                {
                    group.Dispose();
                    binding = default;
                    throw;
                }
            }
        }
    }

    private GpuTexture Target(in FrameComputeDispatch request)
    {
        var textures = stores.Resources.Textures;
        if (!request.Groups.Valid || !textures.IsLive(request.Texture.Index))
        {
            throw new ArgumentException("A compute dispatch needs valid workgroup counts and a live storage texture.", nameof(request));
        }

        var texture = textures.TextureAt(request.Texture.Index);
        if (!texture.ComputeWritable)
        {
            throw new ArgumentException("The texture was not created for compute writes.", nameof(request));
        }

        return texture;
    }

    private ComputePass Kernel(string shader)
    {
        if (string.IsNullOrEmpty(shader) || !shader.EndsWith(".comp", StringComparison.Ordinal) || Path.GetFileName(shader) != shader)
        {
            throw new ArgumentException("A compute shader must be a file name ending in .comp.", nameof(shader));
        }

        if (!_kernels.TryGetValue(shader, out var pass))
        {
            pass = new ComputePass(stores.Gpu, shader);
            _kernels.Add(shader, pass);
        }

        return pass;
    }

    public void Record(CommandList list, ReadOnlySpan<FrameComputeDispatch> dispatches)
    {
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
    }

    public void Dispose()
    {
        foreach (var binding in _bindings)
        {
            binding.Group?.Dispose();
        }

        foreach (var pass in _kernels.Values)
        {
            pass.Dispose();
        }
    }

    private readonly record struct Binding(ComputePass? Pass, GpuTexture? Texture, ImageGroup? Group);
}
