using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Passes;

namespace Rendition.Gpu.Tests;

/// <summary>
/// Drawing through the GPU layer with only what it makes itself: pipelines, bind groups, group layouts and targets.
/// Each test runs once on Vulkan and, on Windows, once on Direct3D 12, through <see cref="BackendDevice"/>.
/// What only Vulkan does is in <see cref="GpuLayerVulkanGpuTests"/>.
/// </summary>
[Collection(DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerGpuTests(VulkanIfAny gpu)
{
    private const int Size = 4;

    private static readonly byte[] Black = [0, 0, 0, 255];

    public static TheoryData<GpuBackend> Backends => GpuLayerBackendGpuTests.Backends;

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_fullscreen_draw_through_the_layer_fills_the_target(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;

        byte[] pixels = DrawSolid(device, new Vector4(0.25f, 0.5f, 0.75f, 1f));

        for (int i = 0; i < Size * Size; i++)
        {
            var pixel = pixels.AsSpan(i * 4, 4);
            Assert.InRange(pixel[0], 63, 65);
            Assert.InRange(pixel[1], 127, 129);
            Assert.InRange(pixel[2], 190, 192);
            Assert.Equal(255, pixel[3]);
        }

        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_bind_to_a_group_the_binding_is_not_in_throws(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var view = device.CreateView(Target(device), default);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader("tonemap.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
        });

        var error = Assert.Throws<ArgumentException>(() => device.CreateBindGroup(pipeline, 0, [Bind.Image("hdrTexture", view, sampler)]));

        Assert.Equal("Shader 'tonemap.frag' has 'hdrTexture' in group 1, not group 0.", error.Message);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_group_made_again_with_new_images_draws_the_new_ones_without_validation_errors(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var first = Target(device, Size * 2);
        var second = Target(device, Size * 2);
        device.WriteTexture(first, default, LayerImages.Pattern(Size * 2));
        device.WriteTexture(second, default, LayerImages.Pattern(Size * 2).Reverse().ToArray());
        var target = Target(device);
        var view = device.CreateView(target, default);
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));

        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(first, default), sampler)]);
        device.Queue.SubmitNow(commands => pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [group], []));
        device.Destroy(group);

        group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(second, default), sampler)]);
        device.Queue.SubmitNow(commands => pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [group], []));

        // A group made once, fresh, for each source is what the remade group must match.
        byte[] drawn = Read(device, target);
        Assert.Equal(Downsample(device, second), drawn);
        Assert.NotEqual(Downsample(device, first), drawn);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_pass_that_loads_its_target_keeps_what_it_held_where_it_does_not_draw(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = Target(device);
        var view = device.CreateView(target, default);
        device.WriteTexture(target, default, LayerImages.Pattern(Size));

        // Nothing is drawn, so only the load decides what the target holds afterwards.
        device.Queue.SubmitNow(commands =>
        {
            commands.BeginRenderPass([new ColorTarget(view, LoadOp.Load, default)], null);
            commands.EndPass();
        });

        Assert.Equal(LayerImages.Pattern(Size), Read(device, target));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_depth_only_pass_clears_the_part_of_its_target_inside_the_viewport_to_the_far_plane(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = Target(device);
        var depthView = device.CreateView(Depth(device), default);
        var halve = HalfFarDepth(device, depthView);
        var cover = CoverAtFarPlane(device, device.CreateView(target, default), new DepthTarget(depthView, LoadOp.Load, 0f, ReadOnly: false));

        device.Queue.SubmitNow(commands =>
        {
            halve(commands);
            cover(commands);
        });

        AssertLeftHalfGreen(device, target);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_read_only_depth_target_is_tested_and_left_resting_for_the_next_pass(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = Target(device);
        var depthView = device.CreateView(Depth(device), default);
        var halve = HalfFarDepth(device, depthView);
        var cover = CoverAtFarPlane(device, device.CreateView(target, default), new DepthTarget(depthView, LoadOp.Load, 0f, ReadOnly: true));

        // Played twice, so the second begins from where the first left the depth.
        device.Queue.SubmitNow(commands =>
        {
            halve(commands);
            cover(commands);
            cover(commands);
        });

        AssertLeftHalfGreen(device, target);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_read_only_depth_target_that_does_not_load_throws(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var depthView = device.CreateView(Depth(device), default);

        var thrown = Assert.Throws<InvalidOperationException>(() => device.Queue.SubmitNow(commands =>
        {
            commands.BeginRenderPass([], new DepthTarget(depthView, LoadOp.Clear, 0f, ReadOnly: true));
            commands.EndPass();
        }));

        Assert.Equal("A read-only depth target can't be cleared or thrown away, since nothing is written to it; load it.", thrown.Message);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_pass_with_two_targets_writes_both(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var first = Target(device);
        var second = Target(device);
        using var pass = new FullscreenPass(device, "solid_colors.frag", [GpuFormat.Rgba8Unorm, GpuFormat.Rgba8Unorm]);
        var colors = MemoryMarshal.AsBytes<Vector4>([new(1f, 0f, 0f, 1f), new(0f, 0f, 1f, 1f)]).ToArray();

        device.Queue.SubmitNow(commands => pass.Record(commands,
            [new ColorTarget(device.CreateView(first, default), LoadOp.DontCare, default), new ColorTarget(device.CreateView(second, default), LoadOp.DontCare, default)],
            [], colors));

        Assert.Equal([255, 0, 0, 255], Read(device, first).Take(4));
        Assert.Equal([0, 0, 255, 255], Read(device, second).Take(4));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_blended_pass_adds_onto_what_the_target_held(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = Target(device);
        device.WriteTexture(target, default, LayerImages.Pattern(Size));
        var view = device.CreateView(target, default);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm], blend: true);
        var color = MemoryMarshal.AsBytes<Vector4>([new(0.25f, 0f, 0f, 0f)]).ToArray();

        device.Queue.SubmitNow(commands => pass.Record(commands, [new ColorTarget(view, LoadOp.Load, default)], [], color));

        byte[] pattern = LayerImages.Pattern(Size);
        byte[] pixels = Read(device, target);
        for (int i = 0; i < Size * Size; i++)
        {
            // Premultiplied over: the colour plus what was there times one minus its alpha of 0.
            Assert.InRange(pixels[i * 4], Math.Min(255, pattern[i * 4] + 63), Math.Min(255, pattern[i * 4] + 65));
            Assert.Equal(pattern[i * 4 + 1], pixels[i * 4 + 1]);
        }

        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_sampler_asked_for_twice_is_made_once_and_a_different_one_is_made_apart(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var linear = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));

        Assert.Equal(linear, device.CreateSampler(new SamplerDescription(SamplerFilter.Linear)));
        Assert.NotEqual(linear, device.CreateSampler(new SamplerDescription(SamplerFilter.Nearest)));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_repeating_sampler_wraps_past_the_edge_and_a_clamping_one_does_not(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var source = Target(device);
        // Black but for a red right-hand column.
        var pixels = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
        {
            pixels[(y * Size + Size - 1) * 4] = 255;
        }

        device.WriteTexture(source, default, pixels);

        // Each pixel in the left column takes two of its four taps at the middle of the texel one past the left edge.
        // Wrapped, that is the red column, so red is 255 * 2 / 4, about 127; clamped, it is the black left column.
        byte[] repeated = Downsample(device, source, SamplerAddress.Repeat);
        byte[] clamped = Downsample(device, source, SamplerAddress.Clamp);
        for (int y = 0; y < Size; y++)
        {
            Assert.InRange(repeated[y * Size * 4], 126, 128);
            Assert.Equal(0, clamped[y * Size * 4]);
        }
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_group_made_from_a_shared_layout_binds_in_two_pipelines(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var source = Target(device);
        var first = Target(device);
        var second = Target(device);
        device.WriteTexture(source, default, Flat([40, 120, 200, 255]));
        var layout = device.CreateGroupLayout([new GroupEntry("sourceTexture", 0, ResourceKind.ImageWithSampler, ShaderStages.Fragment)]);
        using var bloom = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm], layouts: [layout]);
        using var mip = new FullscreenPass(device, "mip_down.frag", [GpuFormat.Rgba8Unorm], layouts: [layout]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var group = device.CreateBindGroup(layout, [Bind.Image("sourceTexture", device.CreateView(source, default), sampler)]);

        device.Queue.SubmitNow(commands =>
        {
            bloom.Record(commands, [new ColorTarget(device.CreateView(first, default), LoadOp.DontCare, default)], [group], []);
            mip.Record(commands, [new ColorTarget(device.CreateView(second, default), LoadOp.DontCare, default)], [group], []);
        });

        Assert.Equal(Flat([40, 120, 200, 255]), Read(device, first));
        Assert.Equal(Flat([40, 120, 200, 255]), Read(device, second));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_pipeline_whose_shader_needs_a_binding_the_lent_layout_lacks_throws(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var layout = device.CreateGroupLayout([new GroupEntry("otherTexture", 1, ResourceKind.ImageWithSampler, ShaderStages.Fragment)]);

        var thrown = Assert.Throws<ArgumentException>(() => new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm], layouts: [layout]));

        Assert.Equal("Shader 'bloom_down.frag' needs 'sourceTexture' at binding 0 of group 0, which the group layout lacks.", thrown.Message);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_pipeline_whose_shader_needs_another_kind_than_the_lent_layout_holds_throws(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var layout = device.CreateGroupLayout([new GroupEntry("sourceTexture", 0, ResourceKind.StorageImage, ShaderStages.Fragment)]);

        var thrown = Assert.Throws<ArgumentException>(() => new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm], layouts: [layout]));

        Assert.Equal(
            "Shader 'bloom_down.frag' needs 'sourceTexture' at binding 0 of group 0, which the group layout holds as StorageImage, not ImageWithSampler.",
            thrown.Message);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_comparing_sampler_reads_a_shadow_map_as_lit_where_the_reference_is_nearer(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var target = Target(device);
        var depthView = device.CreateView(Depth(device), default);
        var halve = HalfFarDepth(device, depthView);
        using var pass = new FullscreenPass(device, "test_shadow.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Nearest, Compare: true));
        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("depthMap", depthView, sampler)]);
        var view = device.CreateView(target, default);

        device.Queue.SubmitNow(commands =>
        {
            halve(commands);
            pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [group], MemoryMarshal.AsBytes<float>([0.5f]));
        });

        // Reversed-Z: a reference of 0.5 is nearer than the far half's 0 and farther than the near half's 1.
        byte[] pixels = Read(device, target);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                byte lit = x < Size / 2 ? (byte)255 : (byte)0;
                Assert.Equal([lit, lit, lit, 255], pixels.AsSpan((y * Size + x) * 4, 4).ToArray());
            }
        }

        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Bind_groups_set_before_the_pipeline_still_apply(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var source = Target(device);
        var target = Target(device);
        device.WriteTexture(source, default, Flat([40, 120, 200, 255]));
        using var pass = new FullscreenPass(device, "mip_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(source, default), sampler)]);
        var view = device.CreateView(target, default);

        // The group comes first, so only a backend that binds it at the draw, under the pipeline set after it, copies the source.
        device.Queue.SubmitNow(commands =>
        {
            commands.BeginRenderPass([new ColorTarget(view, LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], null);
            commands.SetBindGroup(0, group);
            commands.SetPipeline(pass.Pipeline);
            commands.Draw(3, 1, 0, 0);
            commands.EndPass();
        });

        Assert.Equal(Flat([40, 120, 200, 255]), Read(device, target));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_target_read_in_the_next_pass_sees_the_first_pass(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var first = Target(device);
        var second = Target(device);
        using var fill = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        using var copy = new FullscreenPass(device, "mip_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        var group = device.CreateBindGroup(copy.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(first, default), sampler)]);
        var color = MemoryMarshal.AsBytes<Vector4>([new(0f, 1f, 0f, 1f)]).ToArray();

        // The first pass draws green into the target the second samples, in the same list, so the target has to move
        // from being drawn to being read between them.
        device.Queue.SubmitNow(commands =>
        {
            fill.Record(commands, [new ColorTarget(device.CreateView(first, default), LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], [], color);
            copy.Record(commands, [new ColorTarget(device.CreateView(second, default), LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], [group], []);
        });

        Assert.Equal(Flat([0, 255, 0, 255]), Read(device, second));
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    private static byte[] Flat(byte[] pixel)
    {
        var bytes = new byte[Size * Size * 4];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = pixel[i % 4];
        }

        return bytes;
    }

    private static byte[] DrawSolid(GpuDevice device, Vector4 color)
    {
        var target = Target(device);
        var view = device.CreateView(target, default);
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader("solid_color.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
        });
        var constants = MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)).ToArray();

        device.Queue.SubmitNow(commands =>
        {
            commands.BeginRenderPass([new ColorTarget(view, LoadOp.DontCare, default)], null);
            commands.SetPipeline(pipeline);
            commands.SetConstants(constants);
            commands.Draw(3, 1, 0, 0);
            commands.EndPass();
        });
        return Read(device, target);
    }

    /// <summary>Clears the depth to the nearest, then its left half back to the far plane, as a shadow tile is cleared.</summary>
    internal static Action<CommandList> HalfFarDepth(GpuDevice device, ViewId depth)
    {
        var clear = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("depth_clear.vert"),
            Targets = [],
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Always, Write: true),
        });
        return commands =>
        {
            commands.BeginRenderPass([], new DepthTarget(depth, LoadOp.Clear, 1f, ReadOnly: false));
            commands.SetViewport(0, 0, Size / 2, Size);
            commands.SetScissor(0, 0, Size / 2, Size);
            commands.SetPipeline(clear);
            commands.Draw(3, 1, 0, 0);
            commands.EndPass();
        };
    }

    /// <summary>Clears the target to black and covers it in green at the far plane, which passes only where the depth is there too.</summary>
    internal static Action<CommandList> CoverAtFarPlane(GpuDevice device, ViewId target, DepthTarget depth)
    {
        var cover = device.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader("solid_color.frag"),
            Targets = [new ColorTargetState(GpuFormat.Rgba8Unorm)],
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.GreaterEqual, Write: false),
        });
        var color = MemoryMarshal.AsBytes<Vector4>([new(0f, 1f, 0f, 1f)]).ToArray();
        return commands =>
        {
            commands.BeginRenderPass([new ColorTarget(target, LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], depth);
            commands.SetPipeline(cover);
            commands.SetConstants(color);
            commands.Draw(3, 1, 0, 0);
            commands.EndPass();
        };
    }

    private static void AssertLeftHalfGreen(GpuDevice device, TextureId target)
    {
        byte[] pixels = Read(device, target);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                byte[] expected = x < Size / 2 ? [0, 255, 0, 255] : Black;
                Assert.Equal(expected, pixels.AsSpan((y * Size + x) * 4, 4).ToArray());
            }
        }
    }

    private static byte[] Downsample(GpuDevice device, TextureId source, SamplerAddress address = SamplerAddress.Clamp)
    {
        var target = Target(device);
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear, address));
        var group = device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(source, default), sampler)]);
        var view = device.CreateView(target, default);
        device.Queue.SubmitNow(commands => pass.Record(commands, [new ColorTarget(view, LoadOp.DontCare, default)], [group], []));
        return Read(device, target);
    }

    private static TextureId Target(GpuDevice device, int size = Size) => device.CreateTexture(new TextureDescription(
        size, size, GpuFormat.Rgba8Unorm, TextureUsage.RenderTarget | TextureUsage.CopySource | TextureUsage.CopyDestination));

    private static TextureId Depth(GpuDevice device) =>
        device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Depth32Float, TextureUsage.RenderTarget));

    // The target's pixels, rows packed tight.
    private static byte[] Read(GpuDevice device, TextureId target)
    {
        byte[] rows = GpuLayerBackendGpuTests.ReadRows(device, new TextureCopy(target, 0, 0, 0, Size, Size, 0, 1));
        var pixels = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
        {
            rows.AsSpan(y * 256, Size * 4).CopyTo(pixels.AsSpan(y * Size * 4));
        }

        return pixels;
    }
}
