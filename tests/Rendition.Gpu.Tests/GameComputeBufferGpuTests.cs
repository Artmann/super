using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition.Gpu.Tests;

// A game's compute shaders read and write storage buffers it made, bound by the names the shaders give them, and the
// CPU reads a buffer back a few frames later without waiting.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GameComputeBufferGpuTests : IDisposable
{
    private const string Kernel = "buffer_compute_test.comp";
    private const int Count = 64;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-compute-buffers-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _installed = [];

    public GameComputeBufferGpuTests()
    {
        Install(Kernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            layout(local_size_x = 64) in;

            layout(std430, set = 0, binding = 1) buffer Items { uint value[]; } items;
            layout(std430, set = 0, binding = 2) buffer Totals { uint sum; uint calls; } totals;

            void main() {
                uint i = gl_GlobalInvocationID.x;
                items.value[i] = items.value[i] * uint(computeParameters.value.y) + uint(computeParameters.value.x);
                atomicAdd(totals.sum, items.value[i]);
                if (i == 0u) {
                    atomicAdd(totals.calls, 1u);
                }
            }
            """);
    }

    public void Dispose()
    {
        foreach (string path in _installed)
        {
            File.Delete(path);
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Dispatches_update_a_written_buffer_in_order_and_read_back_to_the_cpu()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var items = storage.Create(Count * sizeof(uint), readable: true);
        var totals = storage.Create(2 * sizeof(uint), readable: true);
        var start = Enumerable.Range(0, Count).Select(i => (uint)i).ToArray();
        storage.Write(items, 0, MemoryMarshal.AsBytes(start.AsSpan()));
        FrameShaderBuffer[] buffers = [new("items", items), new("totals", totals)];
        // Add 1, then double: each item ends at (i + 1) * 2.
        FrameComputeDispatch[] commands =
        [
            new(Kernel, null, new ComputeGroups(1), new Vector4(1f, 1f, 0f, 0f)),
            new(Kernel, null, new ComputeGroups(1), new Vector4(0f, 2f, 0f, 0f)),
        ];
        var view = gpu.View(DebugView.None);
        StorageBufferHandle[] readBacks = [items, totals];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks);
        gpu.Renderer.Render(view, []);

        // Later frames neither dispatch nor copy, so what arrives is the first frame's.
        view.Extras.ShaderInputs = default;
        var read = new uint[Count];
        var sums = new uint[2];
        bool readItems = false;
        bool readTotals = false;
        for (int frame = 0; frame < 8 && !(readItems && readTotals); frame++)
        {
            gpu.Renderer.Render(view, []);
            readItems |= storage.TryRead(items, MemoryMarshal.AsBytes(read.AsSpan()), out _);
            readTotals |= storage.TryRead(totals, MemoryMarshal.AsBytes(sums.AsSpan()), out _);
        }

        Assert.True(readItems && readTotals);

        Assert.Equal(start.Select(i => (i + 1) * 2), read);
        uint firstPass = (uint)start.Sum(i => i + 1);
        Assert.Equal(firstPass + firstPass * 2, sums[0]);
        Assert.Equal(2u, sums[1]);
        // A read is taken once.
        Assert.False(storage.TryRead(items, MemoryMarshal.AsBytes(read.AsSpan()), out _));
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_dispatch_whose_shader_reads_a_buffer_the_frame_does_not_bind_throws()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var items = gpu.Renderer.StorageBuffers().Create(Count * sizeof(uint));
        var view = gpu.View(DebugView.None);
        FrameComputeDispatch[] commands = [new(Kernel, null, new ComputeGroups(1), Vector4.Zero)];
        FrameShaderBuffer[] buffers = [new("items", items)];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers);

        string? message = null;
        try
        {
            gpu.Renderer.Render(view, []);
        }
        catch (ArgumentException error)
        {
            message = error.Message;
        }

        Assert.Contains("'totals'", message);
    }

    [Fact]
    public void A_buffer_is_a_whole_number_of_words()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);

        Assert.Throws<ArgumentOutOfRangeException>(() => gpu.Renderer.StorageBuffers().Create(6));
    }

    // Puts a compiled shader where the renderer reads them, as its own layout too, and takes it away after the test.
    private void Install(string name, string text)
    {
        string compiled = TestShaders.Compile(Path.Combine(_root, name), name, text);
        foreach (string suffix in (string[])[".spv", ".layout.spv"])
        {
            string path = Path.Combine(ShaderWatch.DefaultFolder, name + suffix);
            File.Copy(compiled, path, overwrite: true);
            _installed.Add(path);
        }
    }
}
