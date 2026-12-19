using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Passes;
using Instance = Rendition.Gpu.Tests.TestMesh.Instance;

namespace Rendition.Gpu.Tests;

/// <summary>
/// Compute on every backend: dispatches that write a storage image or a draw's arguments, and the passes after them
/// that read what they wrote. Each test runs once on Vulkan and, on Windows, once on Direct3D 12.
/// </summary>
[Collection(DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerComputeBackendGpuTests(VulkanIfAny gpu)
{
    private const int Size = 4;
    private const int DrawSize = 64;
    private const int RowPitch = 256;

    private static readonly byte[] Black = [0, 0, 0, 255];
    private static readonly byte[] Red = [255, 0, 0, 255];
    private static readonly byte[] Green = [0, 255, 0, 255];

    public static TheoryData<GpuBackend> Backends => GpuLayerBackendGpuTests.Backends;

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_compute_pass_writes_a_storage_image(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.Storage | TextureUsage.CopySource));
        var view = device.CreateView(texture, default);
        using var fill = new ComputePass(device, "test_fill.comp");
        var group = device.CreateBindGroup(fill.Pipeline, 0, [Bind.StorageImage("outputImage", view)]);

        device.Queue.SubmitNow(list => fill.Record(list, [group], MemoryMarshal.AsBytes<float>([1f / 255f, 0f]), (1, 1, 1)));
        byte[] rows = GpuLayerBackendGpuTests.ReadRows(device, new TextureCopy(texture, 0, 0, 0, Size, Size, 0, 1));

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                Assert.Equal(new byte[] { (byte)x, (byte)y, 0, 255 }, rows.AsSpan(y * RowPitch + x * 4, 4).ToArray());
            }
        }

        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    // A texture only compute writes rests where compute writes it, which Direct3D 12 can't sample from: the draw that
    // samples it has to move it first, as Vulkan's General layout lets it skip.
    [Theory]
    [MemberData(nameof(Backends))]
    public void A_texture_only_compute_writes_is_sampled_by_the_next_draw(GpuBackend backend) =>
        SampledAfterFill(backend, TextureUsage.Storage);

    // The environment's cubes are drawn to and written by compute; such a texture rests ready to sample, as on Vulkan.
    [Theory]
    [MemberData(nameof(Backends))]
    public void A_texture_drawn_to_and_written_by_compute_is_sampled_by_the_next_draw(GpuBackend backend) =>
        SampledAfterFill(backend, TextureUsage.Storage | TextureUsage.RenderTarget);

    [Theory]
    [MemberData(nameof(Backends))]
    public void An_indirect_draw_draws_as_many_instances_as_a_dispatch_wrote(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = device.CreateTexture(new TextureDescription(DrawSize, DrawSize, GpuFormat.Rgba8Unorm,
            TextureUsage.RenderTarget | TextureUsage.CopySource));
        var targetView = device.CreateView(target, default);
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("test_mesh.vert"),
            FragmentShader = device.CreateShader("test_mesh.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
            Vertices = TestMesh.Vertices,
        });

        // A square over the top left quarter, as two triangles, and an instance for each quarter: top left, top right,
        // bottom left, bottom right.
        var vertices = Buffer<Vector3>(device,
            [new(-1f, -1f, 0.5f), new(-1f, 0f, 0.5f), new(0f, -1f, 0.5f), new(0f, -1f, 0.5f), new(-1f, 0f, 0.5f), new(0f, 0f, 0.5f)],
            BufferUsage.Vertex);
        var instances = Buffer<Instance>(device,
            [new(Vector2.Zero, Red), new(new Vector2(1f, 0f), Green), new(new Vector2(0f, 1f), Green), new(Vector2.One, Red)],
            BufferUsage.Vertex);
        var args = Buffer<uint>(device, [0, 0, 0, 0], BufferUsage.Storage | BufferUsage.Indirect);
        using var write = new ComputePass(device, "test_args.comp");
        var group = device.CreateBindGroup(write.Pipeline, 0, [Bind.Buffer("Args", args)]);

        device.Queue.SubmitNow(list =>
        {
            write.Record(list, [group], MemoryMarshal.AsBytes<uint>([6u, 2u, 0u, 0u]), (1, 1, 1));
            list.BeginRenderPass([new ColorTarget(targetView, LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], null);
            list.SetPipeline(pipeline);
            list.SetVertexBuffer(0, vertices, 0);
            list.SetVertexBuffer(1, instances, 0);
            list.DrawIndirect(args, 0);
            list.EndPass();
        });
        byte[] rows = GpuLayerBackendGpuTests.ReadRows(device, new TextureCopy(target, 0, 0, 0, DrawSize, DrawSize, 0, 1));

        // Six corners and two instances: the top two quarters show and the bottom two stay clear.
        Assert.Equal(Red, Pixel(rows, 16, 16));
        Assert.Equal(Green, Pixel(rows, 48, 16));
        Assert.Equal(Black, Pixel(rows, 16, 48));
        Assert.Equal(Black, Pixel(rows, 48, 48));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    // Fills a texture of usage with blue at a half by compute, then samples it over a render target.
    private void SampledAfterFill(GpuBackend backend, TextureUsage usage)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, usage));
        var view = device.CreateView(texture, default);
        var target = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.RenderTarget | TextureUsage.CopySource));
        var targetView = device.CreateView(target, default);
        using var fill = new ComputePass(device, "test_fill.comp");
        using var sample = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var fillGroup = device.CreateBindGroup(fill.Pipeline, 0, [Bind.StorageImage("outputImage", view)]);
        var sampleGroup = device.CreateBindGroup(sample.Pipeline, 0, [Bind.Image("sourceTexture", view, sampler)]);

        device.Queue.SubmitNow(list =>
        {
            fill.Record(list, [fillGroup], MemoryMarshal.AsBytes<float>([0f, 0.5f]), (1, 1, 1));
            sample.Record(list, [new ColorTarget(targetView, LoadOp.DontCare, default)], [sampleGroup], []);
        });
        byte[] rows = GpuLayerBackendGpuTests.ReadRows(device, new TextureCopy(target, 0, 0, 0, Size, Size, 0, 1));

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                var pixel = rows.AsSpan(y * RowPitch + x * 4, 4);
                Assert.Equal(0, pixel[0]);
                Assert.InRange(pixel[2], 127, 128);
            }
        }

        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    private static BufferId Buffer<T>(GpuDevice device, ReadOnlySpan<T> items, BufferUsage usage) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(items);
        var buffer = device.CreateBuffer(new BufferDescription(bytes.Length, usage | BufferUsage.CopyDestination));
        device.WriteBuffer(buffer, 0, bytes);
        return buffer;
    }

    private static byte[] Pixel(byte[] rows, int x, int y) => rows.AsSpan(y * RowPitch + x * 4, 4).ToArray();
}
