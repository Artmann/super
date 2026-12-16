using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What only Vulkan's side of the GPU layer does: images adopted from outside it, held targets moved by their caller,
/// strict names, and, until Direct3D 12 has them, compute and buffers made outside the layer.
/// The tests every backend passes are in <see cref="GpuLayerGpuTests"/>.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerVulkanGpuTests(GpuFixture gpu)
{
    private const int Size = 4;

    [Fact]
    public void A_bind_by_a_name_the_shader_lacks_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target();
        var view = device.Bridge.Adopt(target.View, target.Image, new GpuExtent(Size, Size));
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader("tonemap.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
        });

        var error = Assert.Throws<ArgumentException>(() => device.CreateBindGroup(pipeline, 1, [Bind.Image("nope", view, sampler)]));

        Assert.Equal("Shader 'tonemap.frag' has no binding named 'nope'.", error.Message);
    }

    [Fact]
    public void An_adopted_target_follows_a_new_image_of_the_same_size()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var first = Target();
        using var second = Target();
        using var adopted = new AdoptedTarget(device);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var extent = new GpuExtent(Size, Size);

        // As the window's images are: the same adoption, handed each new image in turn.
        FillHeld(device, pass, adopted.ForHeld(first.View, first.Image, extent), first.Image, new Vector4(1f, 0f, 0f, 1f));
        Assert.Equal(adopted.ForHeld(first.View, first.Image, extent), adopted.ForHeld(first.View, first.Image, extent));
        FillHeld(device, pass, adopted.ForHeld(second.View, second.Image, extent), second.Image, new Vector4(0f, 1f, 0f, 1f));

        Assert.Equal([255, 0, 0, 255], Read(first).Take(4));
        Assert.Equal([0, 255, 0, 255], Read(second).Take(4));
    }

    [Fact]
    public void A_held_target_is_drawn_in_the_layout_its_caller_left_it_in()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target();
        using var adopted = new AdoptedTarget(device);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        FillHeld(device, pass, adopted.ForHeld(target.View, target.Image, new GpuExtent(Size, Size)), target.Image, new Vector4(0f, 0f, 1f, 1f));

        Assert.Equal([0, 0, 255, 255], Read(target).Take(4));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_held_depth_target_is_tested_in_the_layout_its_caller_left_it_in()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target();
        using var depth = LayerImages.Depth(gpu.Context, Size);
        using var adoptedDepth = new AdoptedTarget(device);
        var extent = new GpuExtent(Size, Size);
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader("solid_color.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        });
        var color = new Vector4(0f, 1f, 0f, 1f);
        // The depth is cleared to the nearest, so the cover, at depth 0, fails the test and the target stays black.
        var commands = new CommandList();
        commands.BeginRenderPass([new ColorTarget(device.Bridge.Adopt(target.View, target.Image, extent), LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))],
            new DepthTarget(adoptedDepth.ForHeld(depth.View, depth.Image, extent), LoadOp.Clear, 1f, ReadOnly: false));
        commands.SetPipeline(pipeline);
        commands.SetConstants(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)));
        commands.Draw(3, 1, 0, 0);
        commands.EndPass();
        var api = gpu.Context.Api;
        var image = depth.Image;

        // As the probe spheres do with the scene's depth: moved in before, and out after, by the caller.
        gpu.Context.SubmitAndWait(cmd =>
        {
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.DepthBit, ImageLayout.Undefined, ImageLayout.DepthAttachmentOptimal),
                (PipelineStageFlags2.None, AccessFlags2.None),
                (PipelineStageFlags2.EarlyFragmentTestsBit, AccessFlags2.DepthStencilAttachmentWriteBit));
            device.Bridge.Play(commands, cmd);
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.DepthBit, ImageLayout.DepthAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal),
                (PipelineStageFlags2.LateFragmentTestsBit, AccessFlags2.DepthStencilAttachmentWriteBit),
                (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
        });

        Assert.Equal([0, 0, 0, 255], Read(target).Take(4));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_held_read_only_depth_target_is_tested_in_the_read_only_layout_its_caller_left_it_in()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target();
        using var depth = LayerImages.Depth(gpu.Context, Size);
        using var adoptedDepth = new AdoptedTarget(device);
        var extent = new GpuExtent(Size, Size);
        var depthView = adoptedDepth.ForHeld(depth.View, depth.Image, extent);
        var halve = new CommandList();
        GpuLayerGpuTests.HalfFarDepth(device, depthView)(halve);
        var cover = new CommandList();
        GpuLayerGpuTests.CoverAtFarPlane(device, device.Bridge.Adopt(target.View, target.Image, extent),
            new DepthTarget(depthView, LoadOp.Load, 0f, ReadOnly: true))(cover);
        var api = gpu.Context.Api;
        var image = depth.Image;

        // As the transparent pass does with the scene's depth: drawn, then moved to read-only for glass, by the caller.
        gpu.Context.SubmitAndWait(cmd =>
        {
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.DepthBit, ImageLayout.Undefined, ImageLayout.DepthAttachmentOptimal),
                (PipelineStageFlags2.None, AccessFlags2.None),
                (PipelineStageFlags2.EarlyFragmentTestsBit, AccessFlags2.DepthStencilAttachmentWriteBit));
            device.Bridge.Play(halve, cmd);
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.DepthBit, ImageLayout.DepthAttachmentOptimal, ImageLayout.DepthReadOnlyOptimal),
                (PipelineStageFlags2.LateFragmentTestsBit, AccessFlags2.DepthStencilAttachmentWriteBit),
                (PipelineStageFlags2.EarlyFragmentTestsBit, AccessFlags2.DepthStencilAttachmentReadBit));
            device.Bridge.Play(cover, cmd);
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.DepthBit, ImageLayout.DepthReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal),
                (PipelineStageFlags2.LateFragmentTestsBit, AccessFlags2.DepthStencilAttachmentReadBit),
                (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
        });

        byte[] pixels = Read(target);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                byte[] expected = x < Size / 2 ? [0, 255, 0, 255] : [0, 0, 0, 255];
                Assert.Equal(expected, pixels.AsSpan((y * Size + x) * 4, 4).ToArray());
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Drawing_to_a_view_adopted_without_its_image_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target();
        var view = device.Bridge.Adopt(target.View);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var commands = new CommandList();
        pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [], new byte[16]);

        var error = Assert.Throws<InvalidOperationException>(() => gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd)));

        Assert.Equal($"View {view.Value} was adopted without its image, to be read, so it can't be drawn to.", error.Message);
    }

    [Fact]
    public unsafe void Adopting_a_set_twice_gives_the_same_id()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var kit = new DescriptorKit(device);
        var pool = gpu.Context.CreateDescriptorPool(1, new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 1));
        try
        {
            var set = gpu.Context.AllocateSet(pool, device.Bridge.SetLayoutOf(kit.GradeGroup));

            Assert.Equal(device.Bridge.Adopt(set), device.Bridge.Adopt(set));
        }
        finally
        {
            gpu.Context.Api.DestroyDescriptorPool(gpu.Context.Device, pool, null);
        }
    }

    [Fact]
    public void Recording_and_playing_a_pass_again_allocates_nothing()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var kit = new DescriptorKit(device);
        using var source = Target();
        using var target = Target();
        Upload(source, Size, LayerImages.Pattern(Size));
        var layout = device.CreateGroupLayout(KitEntries.Textures(["sourceTexture"]));
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm], layouts: [layout]);
        using var group = new ImageGroup(device, kit.Linear);
        group.Make(layout, [("sourceTexture", device.Bridge.Adopt(source.View))]);
        var view = device.Bridge.Adopt(target.View, target.Image, new GpuExtent(Size, Size));
        long allocated = LayerImages.AllocatedPlaying(gpu.Context, device, commands =>
            pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [group.Id], []));

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void A_compute_pass_writes_a_storage_image()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var image = StorageTarget();
        var view = device.Bridge.Adopt(new AdoptedView(image.View, image.Image, new GpuExtent(Size, Size), Storage: true));
        using var pass = new ComputePass(device, "test_fill.comp");
        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.StorageImage("outputImage", view)]);
        var commands = new CommandList();
        pass.Record(commands, [group], MemoryMarshal.AsBytes<float>([1f / 255f, 0f]), (1, 1, 1));

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        byte[] pixels = Read(image, ImageLayout.General);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                Assert.Equal([(byte)x, (byte)y, 0, 255], pixels.AsSpan((y * Size + x) * 4, 4).ToArray());
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    /// <summary>
    /// The second step reads from the far end what the first writes after working a while, so without a barrier its
    /// first workgroups read before the first step's last ones have written.
    /// </summary>
    [Fact]
    public unsafe void A_dispatch_sees_what_the_dispatch_before_it_wrote()
    {
        const int count = 64 * 1024;
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var first = GpuBuffer.CreateHostVisible(gpu.Context, count * 4, BufferUsageFlags.StorageBufferBit);
        using var second = GpuBuffer.CreateHostVisible(gpu.Context, count * 4, BufferUsageFlags.StorageBufferBit);
        new Span<uint>(first.Mapped, count).Clear();
        using var pass = new ComputePass(device, "test_steps.comp");
        var group = device.CreateBindGroup(pass.Pipeline, 0,
            [Bind.Buffer("First", device.Bridge.Adopt(first.Handle, count * 4)), Bind.Buffer("Second", device.Bridge.Adopt(second.Handle, count * 4))]);
        var commands = new CommandList();
        pass.Record(commands, [group], MemoryMarshal.AsBytes<uint>([0u, 4096u]), (count / 64, 1, 1));
        pass.Record(commands, [group], MemoryMarshal.AsBytes<uint>([1u, 0u]), (count / 64, 1, 1));

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        var doubled = new ReadOnlySpan<uint>(second.Mapped, count);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal((uint)((count - 1 - i) * 2), doubled[i]);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public unsafe void A_cleared_buffer_reads_zero_where_it_was_cleared()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var buffer = GpuBuffer.CreateHostVisible(gpu.Context, 1024, BufferUsageFlags.TransferDstBit | BufferUsageFlags.StorageBufferBit);
        var bytes = new Span<byte>(buffer.Mapped, 1024);
        bytes.Fill(0xFF);
        var commands = new CommandList();
        commands.ClearBuffer(device.Bridge.Adopt(buffer.Handle, 1024), 256, 256);

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        Assert.All(bytes[..256].ToArray(), value => Assert.Equal(0xFF, value));
        Assert.All(bytes[256..512].ToArray(), value => Assert.Equal(0, value));
        Assert.All(bytes[512..].ToArray(), value => Assert.Equal(0xFF, value));
    }

    [Fact]
    public unsafe void A_copied_buffer_holds_the_source_bytes_only_where_they_were_copied()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var source = GpuBuffer.CreateHostVisible(gpu.Context, 64, BufferUsageFlags.TransferSrcBit);
        using var destination = GpuBuffer.CreateHostVisible(gpu.Context, 64, BufferUsageFlags.TransferDstBit);
        var from = new Span<byte>(source.Mapped, 64);
        for (int i = 0; i < 64; i++)
        {
            from[i] = (byte)(i + 1);
        }

        var to = new Span<byte>(destination.Mapped, 64);
        to.Clear();
        var commands = new CommandList();
        commands.Copy(device.Bridge.Adopt(source.Handle, 64), 8, device.Bridge.Adopt(destination.Handle, 64), 16, 16);

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        // Bytes 8 to 24 of the source hold 9 to 24, and land at 16 to 32.
        Assert.All(to[..16].ToArray(), value => Assert.Equal(0, value));
        Assert.Equal(Enumerable.Range(9, 16).Select(i => (byte)i).ToArray(), to[16..32].ToArray());
        Assert.All(to[32..].ToArray(), value => Assert.Equal(0, value));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public unsafe void Timestamps_around_a_pass_read_back_in_order_in_nanoseconds()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var buffer = GpuBuffer.CreateHostVisible(gpu.Context, 1 << 20, BufferUsageFlags.TransferDstBit);
        var set = device.CreateQuerySet(2);
        var commands = new CommandList();
        commands.WriteTimestamp(set, 0);
        commands.ClearBuffer(device.Bridge.Adopt(buffer.Handle, 1 << 20), 0, 1 << 20);
        commands.WriteTimestamp(set, 1);

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        Span<ulong> nanoseconds = stackalloc ulong[2];
        Assert.True(device.Read(set, nanoseconds));
        Assert.True(nanoseconds[1] >= nanoseconds[0], $"{nanoseconds[1]} came before {nanoseconds[0]}.");
        Assert.InRange(nanoseconds[1] - nanoseconds[0], 0ul, 1_000_000_000ul);
        device.Destroy(set);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_query_set_never_written_reads_false()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var set = device.CreateQuerySet(2);
        var commands = new CommandList();
        commands.WriteTimestamp(set, 0);
        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        // Query 1 was never written, so the set has nothing whole to read.
        Assert.False(device.Read(set, stackalloc ulong[2]));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_query_set_written_each_frame_reads_without_validation_errors()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var set = device.CreateQuerySet(2);
        var commands = new CommandList();
        commands.WriteTimestamp(set, 0);
        commands.WriteTimestamp(set, 1);
        Span<ulong> nanoseconds = stackalloc ulong[2];

        for (int frame = 0; frame < 3; frame++)
        {
            gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
            Assert.True(device.Read(set, nanoseconds));
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Copying_a_buffer_inside_a_pass_throws()
    {
        var commands = new CommandList();
        commands.BeginComputePass();

        var thrown = Assert.Throws<InvalidOperationException>(() => commands.Copy(new BufferId(1), 0, new BufferId(2), 0, 4));
        Assert.Equal("Copy was called inside a pass; copy between passes.", thrown.Message);
    }

    [Fact]
    public void Clearing_a_buffer_inside_a_pass_throws()
    {
        var commands = new CommandList();
        commands.BeginComputePass();

        var thrown = Assert.Throws<InvalidOperationException>(() => commands.ClearBuffer(new BufferId(1), 0, 4));
        Assert.Equal("ClearBuffer was called inside a pass; clear a buffer between passes.", thrown.Message);
    }

    [Fact]
    public void A_storage_image_can_be_sampled_by_the_next_pass()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var image = StorageTarget();
        using var target = Target();
        var extent = new GpuExtent(Size, Size);
        var storage = device.Bridge.Adopt(new AdoptedView(image.View, image.Image, extent, Storage: true));
        using var fill = new ComputePass(device, "test_fill.comp");
        using var sample = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var fillGroup = device.CreateBindGroup(fill.Pipeline, 0, [Bind.StorageImage("outputImage", storage)]);
        var sampleGroup = device.CreateBindGroup(sample.Pipeline, 0, [Bind.Image("sourceTexture", storage, sampler)]);
        var commands = new CommandList();
        fill.Record(commands, [fillGroup], MemoryMarshal.AsBytes<float>([0f, 0.5f]), (1, 1, 1));
        sample.Record(commands, [new ColorTarget(device.Bridge.Adopt(target.View, target.Image, extent), LoadOp.DontCare, default)], [sampleGroup], []);

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));

        byte[] pixels = Read(target);
        for (int i = 0; i < Size * Size; i++)
        {
            Assert.Equal(0, pixels[i * 4]);
            Assert.InRange(pixels[i * 4 + 2], 127, 128);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_render_pass_refuses_a_storage_view()
    {
        using var device = new VulkanGpu(gpu.Context);
        using var image = StorageTarget();
        var view = device.Bridge.Adopt(new AdoptedView(image.View, image.Image, new GpuExtent(Size, Size), Storage: true));
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var commands = new CommandList();
        var color = Vector4.One;
        pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [], MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)));

        var thrown = Assert.Throws<InvalidOperationException>(() => gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd)));
        Assert.Contains("adopted as Storage", thrown.Message);
    }

    // Draws into a held target, moving its image in before and out after, as the finish pass does with the window's.
    private void FillHeld(VulkanGpu device, FullscreenPass pass, ViewId view, Image image, Vector4 color)
    {
        var commands = new CommandList();
        pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [], MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)));
        var api = gpu.Context.Api;
        gpu.Context.SubmitAndWait(cmd =>
        {
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal),
                (PipelineStageFlags2.None, AccessFlags2.None), (PipelineStageFlags2.ColorAttachmentOutputBit, AccessFlags2.ColorAttachmentWriteBit));
            device.Bridge.Play(commands, cmd);
            api.EndColorTarget(cmd, image);
        });
    }

    private RawTarget Target() => LayerImages.Color(gpu.Context, Size);

    // An image compute writes, left resting in General, as a Storage view expects.
    private RawTarget StorageTarget()
    {
        var target = new RawTarget(
            gpu.Context, GpuFormat.Rgba8Unorm, new GpuExtent(Size, Size),
            ImageUsageFlags.StorageBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.SampledBit, ImageAspectFlags.ColorBit);
        var api = gpu.Context.Api;
        gpu.Context.SubmitAndWait(cmd => api.Transition(cmd,
            new ImageTransition(target.Image, ImageAspectFlags.ColorBit, ImageLayout.Undefined, ImageLayout.General),
            (PipelineStageFlags2.None, AccessFlags2.None), (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit)));
        return target;
    }

    private void Upload(RawTarget target, int size, byte[] pixels) => LayerImages.Upload(gpu.Context, target, size, pixels);

    private byte[] Read(RawTarget target, ImageLayout resting = ImageLayout.ShaderReadOnlyOptimal) =>
        LayerImages.Read(gpu.Context, target, Size, resting);
}
