using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using D3D12Api = Silk.NET.Direct3D12.D3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>What the backend's parts share: the device, the queue, the views command lists name by id, the shaders and what the device made.</summary>
internal readonly record struct D3D12Native(
    ComPtr<ID3D12Device> Device, D3D12Queue Queue, IdTable<D3D12View> Views, D3D12Shaders Shaders, D3D12Resources Resources);

/// <summary>
/// The GPU layer on Direct3D 12. So far it makes buffers, textures, views, samplers and query sets, writes and reads
/// them, and plays copies and render passes that clear; pipelines and bind groups throw
/// <see cref="NotSupportedException"/> until the backend grows them. See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12Gpu : GpuDevice
{
    private readonly D3D12Api _api;

    public D3D12Gpu(D3D12Api api, ComPtr<ID3D12Device> device, GpuAbilities abilities, D3D12Health health)
    {
        Abilities = abilities;
        Health = health;
        _api = api;
        var views = new IdTable<D3D12View>();
        var fence = new D3D12Fence(device);
        // With validation on, the CPU writes copies of mapped buffers and only marked bytes reach the GPU, as on the web.
        var resources = new D3D12Resources(device, fence, views, copied: health.Validating);
        Native = new D3D12Native(device, new D3D12Queue(device, fence, resources, FrameRing.Count), views,
            new D3D12Shaders(D3D12Shaders.GameFolder), resources);
        Queue = Native.Queue;
    }

    public D3D12Native Native { get; }

    public override TextureId CreateTexture(in TextureDescription description) => Native.Resources.Textures.Create(description);

    public override ViewId CreateView(TextureId texture, in ViewDescription description) =>
        Native.Resources.Views.Create(texture, Native.Resources.Textures.Table[texture.Value], description);

    public override void Destroy(TextureId texture) => Native.Resources.Destroy(texture);

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) =>
        Native.Resources.Writes.Write(texture.Value, Native.Resources.Textures.Table[texture.Value], write, bytes);

    public override BufferId CreateBuffer(in BufferDescription description) => Native.Resources.Buffers.Create(description);

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => Native.Resources.Write(buffer, offset, bytes);

    public override void Destroy(BufferId buffer) => Native.Resources.Destroy(buffer);

    public override Span<byte> Mapped(BufferId buffer) => Native.Resources.Buffers.Mapped.Span(buffer);

    public override void MarkWritten(BufferId buffer, long offset, long length) => Native.Resources.Buffers.Mapped.Mark(buffer, offset, length);

    public override bool Read(BufferId buffer, Span<byte> bytes) => Native.Resources.Buffers.Read(buffer, bytes);

    public override SamplerId CreateSampler(in SamplerDescription description) => Native.Resources.Samplers.Create(description);

    public override ShaderId CreateShader(string name) => Native.Shaders.Create(name);

    public override ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null) => Native.Shaders.Create(code, stage, name);

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => throw D3D12Errors.Unsupported("make pipelines");

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => throw D3D12Errors.Unsupported("make pipelines");

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) => throw D3D12Errors.Unsupported("make bind groups");

    public override GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries) => throw D3D12Errors.Unsupported("make group layouts");

    public override BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds) => throw D3D12Errors.Unsupported("make bind groups");

    public override void Destroy(GroupLayoutId layout) => throw D3D12Errors.Unsupported("destroy group layouts");

    public override QuerySetId CreateQuerySet(int count) => Native.Resources.Queries.Create(count);

    public override bool Read(QuerySetId set, Span<ulong> nanoseconds) => Native.Resources.Queries.Read(set, nanoseconds);

    public override void Destroy(QuerySetId set) => Native.Resources.Queries.Destroy(set);

    public override void Destroy(PipelineId pipeline) => throw D3D12Errors.Unsupported("destroy pipelines");

    public override void Destroy(BindGroupId bindGroup) => throw D3D12Errors.Unsupported("destroy bind groups");

    public override void Dispose()
    {
        Native.Queue.WaitIdle();
        Native.Resources.Dispose();
        Native.Queue.Dispose();
        ((D3D12Health)Health).Dispose();
        Native.Device.Dispose();
        _api.Dispose();
    }
}
