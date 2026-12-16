using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using D3D12Api = Silk.NET.Direct3D12.D3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>A view the backend can draw to: the image it is of and its render target descriptor.</summary>
internal readonly record struct D3D12View(ComPtr<ID3D12Resource> Resource, CpuDescriptorHandle Target);

/// <summary>What the backend's parts share: the device, the queue, the views command lists name by id, and the shaders.</summary>
internal readonly record struct D3D12Native(ComPtr<ID3D12Device> Device, D3D12Queue Queue, IdTable<D3D12View> Views, D3D12Shaders Shaders);

/// <summary>
/// The GPU layer on Direct3D 12. So far it draws only what a frame needs to clear the window; everything else throws
/// <see cref="NotSupportedException"/> until the backend grows it. See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12Gpu : GpuDevice
{
    private readonly D3D12Api _api;

    public D3D12Gpu(D3D12Api api, ComPtr<ID3D12Device> device, GpuAbilities abilities)
        : base(abilities)
    {
        _api = api;
        var views = new IdTable<D3D12View>();
        Native = new D3D12Native(device, new D3D12Queue(device, views, FrameRing.Count), views, new D3D12Shaders(D3D12Shaders.GameFolder));
        Queue = Native.Queue;
    }

    public D3D12Native Native { get; }

    public override TextureId CreateTexture(in TextureDescription description) => throw D3D12Errors.Unsupported("make textures");

    public override ViewId CreateView(TextureId texture, in ViewDescription description) => throw D3D12Errors.Unsupported("make texture views");

    public override void Destroy(TextureId texture) => throw D3D12Errors.Unsupported("destroy textures");

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) => throw D3D12Errors.Unsupported("write textures");

    public override BufferId CreateBuffer(in BufferDescription description) => throw D3D12Errors.Unsupported("make buffers");

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => throw D3D12Errors.Unsupported("write buffers");

    public override void Destroy(BufferId buffer) => throw D3D12Errors.Unsupported("destroy buffers");

    public override Span<byte> Mapped(BufferId buffer) => throw D3D12Errors.Unsupported("map buffers");

    public override void MarkWritten(BufferId buffer, long offset, long length) => throw D3D12Errors.Unsupported("map buffers");

    public override bool Read(BufferId buffer, Span<byte> bytes) => throw D3D12Errors.Unsupported("read buffers back");

    public override SamplerId CreateSampler(in SamplerDescription description) => throw D3D12Errors.Unsupported("make samplers");

    public override ShaderId CreateShader(string name) => Native.Shaders.Create(name);

    public override ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null) => throw D3D12Errors.Unsupported("make shaders from code");

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => throw D3D12Errors.Unsupported("make pipelines");

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => throw D3D12Errors.Unsupported("make pipelines");

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) => throw D3D12Errors.Unsupported("make bind groups");

    public override GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries) => throw D3D12Errors.Unsupported("make group layouts");

    public override BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds) => throw D3D12Errors.Unsupported("make bind groups");

    public override void Destroy(GroupLayoutId layout) => throw D3D12Errors.Unsupported("destroy group layouts");

    public override QuerySetId CreateQuerySet(int count) => throw D3D12Errors.Unsupported("time the GPU");

    public override bool Read(QuerySetId set, Span<ulong> nanoseconds) => throw D3D12Errors.Unsupported("time the GPU");

    public override void Destroy(QuerySetId set) => throw D3D12Errors.Unsupported("time the GPU");

    public override void Destroy(PipelineId pipeline) => throw D3D12Errors.Unsupported("destroy pipelines");

    public override void Destroy(BindGroupId bindGroup) => throw D3D12Errors.Unsupported("destroy bind groups");

    public override void Dispose()
    {
        Native.Queue.WaitIdle();
        Native.Queue.Dispose();
        Native.Device.Dispose();
        _api.Dispose();
    }
}
