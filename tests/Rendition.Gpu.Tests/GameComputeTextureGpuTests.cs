using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition.Gpu.Tests;

// A game's compute shaders bind textures by the names they give them: one writes an RGBA16F texture as an image, and the
// next reads it through a sampler, values past 1 and all.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GameComputeTextureGpuTests : IDisposable
{
    private const string WriteKernel = "texture_compute_write_test.comp";
    private const string ReadKernel = "texture_compute_read_test.comp";
    private const int Size = 8;

    private readonly InstalledShaders _shaders = new();

    public GameComputeTextureGpuTests()
    {
        _shaders.Install(WriteKernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            layout(local_size_x = 8, local_size_y = 8) in;

            layout(rgba16f, set = 0, binding = 1) uniform image2D light;

            void main() {
                ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
                vec4 before = imageLoad(light, texel);
                imageStore(light, texel, before + vec4(computeParameters.value.x, float(texel.x), float(texel.y), 1.0));
            }
            """);
        _shaders.Install(ReadKernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            layout(local_size_x = 8, local_size_y = 8) in;

            layout(set = 0, binding = 1) uniform sampler2D light;
            layout(std430, set = 0, binding = 2) buffer Seen { vec4 value[]; } seen;

            void main() {
                ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
                seen.value[texel.y * 8 + texel.x] = texelFetch(light, texel, 0);
            }
            """);
    }

    public void Dispose() => _shaders.Dispose();

    [Fact]
    public void A_dispatch_writes_a_float_texture_by_name_and_the_next_reads_it()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var seen = storage.Create(Size * Size * 4 * sizeof(float), readable: true);
        var light = gpu.Renderer.Assets.CreateComputeTexture(new TextureData
        {
            Width = Size,
            Height = Size,
            Kind = TextureKind.Linear,
            Format = TextureFormat.Rgba16f,
            Mips = [new byte[Size * Size * 8]],
        });

        // Twice, so the second write adds to what the first left: 2.5 and then 1.25, well past 1.
        FrameComputeDispatch[] commands =
        [
            new(WriteKernel, null, new ComputeGroups(1), new Vector4(2.5f, 0f, 0f, 0f)),
            new(WriteKernel, null, new ComputeGroups(1), new Vector4(1.25f, 0f, 0f, 0f)),
            new(ReadKernel, null, new ComputeGroups(1), default),
        ];
        FrameShaderBuffer[] buffers = [new("seen", seen)];
        FrameShaderImage[] images = [new("light", light)];
        StorageBufferHandle[] readBacks = [seen];
        var view = gpu.View(DebugView.None);
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks, default, images);
        gpu.Renderer.Render(view, []);

        view.Extras.ShaderInputs = default;
        var read = new Vector4[Size * Size];
        bool arrived = false;
        for (int frame = 0; frame < 8 && !arrived; frame++)
        {
            gpu.Renderer.Render(view, []);
            arrived = storage.TryRead(seen, MemoryMarshal.AsBytes(read.AsSpan()), out _);
        }

        Assert.True(arrived);
        Assert.Equal(new Vector4(3.75f, 0f, 0f, 2f), read[0]);
        Assert.Equal(new Vector4(3.75f, 10f, 6f, 2f), read[3 * Size + 5]);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Frames_that_queue_different_dispatches_keep_writing_the_same_texture()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var seen = storage.Create(Size * Size * 4 * sizeof(float), readable: true);
        var light = gpu.Renderer.Assets.CreateComputeTexture(new TextureData
        {
            Width = Size,
            Height = Size,
            Kind = TextureKind.Linear,
            Format = TextureFormat.Rgba16f,
            Mips = [new byte[Size * Size * 8]],
        });
        FrameComputeDispatch write = new(WriteKernel, null, new ComputeGroups(1), new Vector4(1f, 0f, 0f, 0f));
        FrameComputeDispatch read = new(ReadKernel, null, new ComputeGroups(1), default);
        FrameShaderBuffer[] buffers = [new("seen", seen)];
        FrameShaderImage[] images = [new("light", light)];
        var view = gpu.View(DebugView.None);

        // One, two, one and then three dispatches, more frames than are in flight, so each frame slot sees its list change.
        FrameComputeDispatch[][] frames = [[write], [write, write], [write], [write, write], [write], [write, write, read]];
        foreach (var commands in frames)
        {
            StorageBufferHandle[] readBacks = commands.Length == 3 ? [seen] : [];
            view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks, default, images);
            gpu.Renderer.Render(view, []);
        }

        view.Extras.ShaderInputs = default;
        var got = new Vector4[Size * Size];
        bool arrived = false;
        for (int frame = 0; frame < 8 && !arrived; frame++)
        {
            gpu.Renderer.Render(view, []);
            arrived = storage.TryRead(seen, MemoryMarshal.AsBytes(got.AsSpan()), out _);
        }

        Assert.True(arrived);
        Assert.Equal(9f, got[0].X);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_dispatch_whose_texture_the_frame_does_not_bind_is_refused()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        FrameComputeDispatch[] commands = [new(WriteKernel, null, new ComputeGroups(1), default)];
        var view = gpu.View(DebugView.None);
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands);
        Assert.Contains("reads texture 'light', which the frame doesn't bind", Refusal(gpu, view));
    }

    [Fact]
    public void A_dispatch_that_writes_a_texture_not_made_for_compute_is_refused()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var plain = gpu.Renderer.Assets.CreateTexture(new TextureData
        {
            Width = Size,
            Height = Size,
            Kind = TextureKind.Linear,
            Mips = [new byte[Size * Size * 4]],
        });
        FrameComputeDispatch[] commands = [new(WriteKernel, null, new ComputeGroups(1), default)];
        FrameShaderImage[] images = [new("light", plain)];
        var view = gpu.View(DebugView.None);
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, default, default, default, images);
        Assert.Contains("was not created for compute writes", Refusal(gpu, view));
    }

    // What the renderer says when it refuses the frame. A view can't be caught by a lambda, so this is no Assert.Throws.
    private static string Refusal(GpuFixture gpu, in FrameView view)
    {
        try
        {
            gpu.Renderer.Render(view, []);
        }
        catch (ArgumentException error)
        {
            return error.Message;
        }

        return "";
    }
}
