using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// How much of each flaring light is seen, worked out on the GPU by lens_flare_visibility.comp from the depth in a
/// small disc round the light, and kept in a buffer lens_flare.vert reads, so nothing comes back to the CPU. Under
/// anti-aliasing the buffer keeps the last four frames' visibility and the flare takes the most of them, so the jitter
/// of a light seen through leaves doesn't make it flicker. A cut starts the four frames afresh.
/// </summary>
internal sealed unsafe class LensFlareVisibility : IDisposable
{
    /// <summary>The floats each light has in the buffer: four frames, the visibility drawn with, and pads.</summary>
    private const int SourceFloats = 8;

    private const ulong BufferSize = LensFlareSettings.MaxSources * SourceFloats * sizeof(float);

    /// <summary>Must match Constants in lens_flare_visibility.comp.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public Vector4 Source0;
        public Vector4 Source1;
        public Vector4 Source2;
        public Vector4 Source3;
        public float Aspect;
        public int Count;
        public int Slot;
        public int Flags;
    }

    private readonly VulkanGpu _gpu;
    private readonly BufferId _bufferId;
    private readonly ComputePass _pass;
    private readonly CommandList _commands = new();
    private readonly ImageGroup _group;
    private readonly LensFlareHistory _history = new();
    private (ViewId Depth, ViewId Clouds) _reads;

    /// <summary>
    /// Taps reading depth through <paramref name="depthSampler"/>. Their group's layout is shared with the flare's
    /// draw, which reads the buffer too.
    /// </summary>
    public LensFlareVisibility(VulkanGpu gpu, SamplerId depthSampler)
    {
        _gpu = gpu;
        _bufferId = gpu.CreateBuffer(new BufferDescription((long)BufferSize, BufferUsage.Storage | BufferUsage.CopyDestination));
        Layout = gpu.CreateGroupLayout(
        [
            new GroupEntry("visibility", 0, ResourceKind.StorageBuffer, ShaderStages.Compute | ShaderStages.Vertex),
            new GroupEntry("depthTexture", 1, ResourceKind.ImageWithSampler, ShaderStages.Compute),
            new GroupEntry("cloudPictureTexture", 2, ResourceKind.ImageWithSampler, ShaderStages.Compute),
        ]);
        _group = new ImageGroup(gpu, depthSampler);
        _pass = new ComputePass(gpu, "lens_flare_visibility.comp", [Layout]);

        // Nothing seen until the first frame looks, which starts the frames afresh anyway.
        gpu.WriteBuffer(_bufferId, 0, new byte[BufferSize]);
    }

    /// <summary>The buffer, which the compute and vertex shaders read, the scene's depth and the clouds' picture.</summary>
    public GroupLayoutId Layout { get; }

    /// <summary>The group of <see cref="Layout"/>, once the depth and the clouds are both known.</summary>
    public BindGroupId Group => _group.Id;

    /// <summary>Points the taps at the scene's depth. Only call it while no frame in flight uses the group.</summary>
    public void SetDepth(ViewId depth)
    {
        _reads.Depth = depth;
        MakeGroup();
    }

    /// <summary>
    /// Points the sun's taps at the clouds' picture, whose alpha says how much of the sky they let through. Only call
    /// it while no frame in flight uses the group.
    /// </summary>
    public void SetClouds(ViewId picture)
    {
        _reads.Clouds = picture;
        MakeGroup();
    }

    /// <inheritdoc cref="LensFlareHistory.Take"/>
    public void Take(ReadOnlySpan<FlareSource> sources, bool hold, bool historyReady, bool clouds) =>
        _history.Take(sources, hold, historyReady, clouds);

    /// <summary>Records the taps for the lights <see cref="Take"/> was given, after the scene's depth is drawn.</summary>
    public void Record(CommandBuffer cmd, ReadOnlySpan<FlareSource> sources, float aspect)
    {
        var (slot, flags) = _history.Record(sources);
        var constants = new Constants
        {
            Source0 = Pack(sources, 0),
            Source1 = Pack(sources, 1),
            Source2 = Pack(sources, 2),
            Source3 = Pack(sources, 3),
            Aspect = aspect,
            Count = sources.Length,
            Slot = slot,
            Flags = flags,
        };
        // A compute pass sees the depth drawn and the buffer read before it, and the flare's draw after it sees the buffer.
        _commands.Reset();
        _pass.Record(_commands, [Group], new ReadOnlySpan<byte>(&constants, sizeof(Constants)), (sources.Length, 1, 1));
        _gpu.Bridge.Play(_commands, cmd);
    }

    /// <inheritdoc cref="LensFlareHistory.Skip"/>
    public void Skip() => _history.Skip();

    public void Dispose()
    {
        _pass.Dispose();
        _group.Dispose();
        _gpu.Destroy(Layout);
        _gpu.Destroy(_bufferId);
    }

    // The group binds every entry, so it waits for both images. Depth rests read-only after glass, the picture in General.
    private void MakeGroup()
    {
        if (_reads.Depth.Value != 0 && _reads.Clouds.Value != 0)
        {
            _group.Make(Layout,
                [
                    new GroupImage("depthTexture", _reads.Depth, Use: GroupImageUse.Depth),
                    new GroupImage("cloudPictureTexture", _reads.Clouds, Use: GroupImageUse.Stored),
                ],
                [("visibility", _bufferId)]);
        }
    }

    private static Vector4 Pack(ReadOnlySpan<FlareSource> sources, int index)
    {
        if (index >= sources.Length)
        {
            return Vector4.Zero;
        }

        var source = sources[index];
        return new Vector4(source.Uv, source.Depth, source.Radius);
    }
}
