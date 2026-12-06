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
        long asked = gpu.Renderer.FrameParts.FrameStages.GameCompute!.Frame;

        // Later frames neither dispatch nor copy, so what arrives is the first frame's.
        view.Extras.ShaderInputs = default;
        var read = new uint[Count];
        var sums = new uint[2];
        bool readItems = false;
        bool readTotals = false;
        long itemsFrame = 0;
        long totalsFrame = 0;
        int waited = 0;
        for (; waited < 8 && !(readItems && readTotals); waited++)
        {
            gpu.Renderer.Render(view, []);
            readItems |= storage.TryRead(items, MemoryMarshal.AsBytes(read.AsSpan()), out itemsFrame);
            readTotals |= storage.TryRead(totals, MemoryMarshal.AsBytes(sums.AsSpan()), out totalsFrame);
        }

        Assert.True(readItems && readTotals);
        // Both are stamped with the frame that asked, not the one they arrived in.
        Assert.Equal(asked, itemsFrame);
        Assert.Equal(asked, totalsFrame);

        Assert.Equal(start.Select(i => (i + 1) * 2), read);
        uint firstPass = (uint)start.Sum(i => i + 1);
        Assert.Equal(firstPass + firstPass * 2, sums[0]);
        Assert.Equal(2u, sums[1]);
        // A read is taken once.
        Assert.False(storage.TryRead(items, MemoryMarshal.AsBytes(read.AsSpan()), out _));
        // A span too long is refused whether or not a read has arrived.
        var tooLong = new byte[Count * sizeof(uint) + 4];
        var error = Assert.Throws<ArgumentException>(() => storage.TryRead(items, tooLong, out _));
        Assert.StartsWith("The span is longer than the buffer.", error.Message);

        // Asked for again three frames later, the read is stamped with that frame.
        gpu.Renderer.Render(view, []);
        gpu.Renderer.Render(view, []);
        StorageBufferHandle[] again = [items];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], [], [], again);
        gpu.Renderer.Render(view, []);
        view.Extras.ShaderInputs = default;
        long againFrame = 0;
        bool readAgain = false;
        for (int frame = 0; frame < 8 && !readAgain; frame++)
        {
            gpu.Renderer.Render(view, []);
            readAgain = storage.TryRead(items, MemoryMarshal.AsBytes(read.AsSpan()), out againFrame);
        }

        Assert.True(readAgain);
        Assert.Equal(itemsFrame + waited + 3, againFrame);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_buffer_made_where_a_destroyed_one_was_is_the_one_a_dispatch_binds()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var totals = storage.Create(2 * sizeof(uint), readable: true);
        var first = storage.Create(Count * sizeof(uint));
        var view = gpu.View(DebugView.None);
        FrameComputeDispatch[] commands = [new(Kernel, null, new ComputeGroups(1), new Vector4(0f, 1f, 0f, 0f))];
        // Every frame slot makes its group with the first buffer.
        FrameShaderBuffer[] buffers = [new("items", first), new("totals", totals)];
        for (int frame = 0; frame < FrameRing.Count; frame++)
        {
            view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers);
            gpu.Renderer.Render(view, []);
        }

        var firstId = storage.BufferOf(first);
        storage.Destroy(first);
        view.Extras.ShaderInputs = default;
        for (int frame = 0; frame < FrameRing.Count + 2; frame++)
        {
            gpu.Renderer.Render(view, []);
        }

        // The new buffer gets the destroyed one's id, holds ones where that held zeros, and each item adds itself to the sum.
        var second = storage.Create(Count * sizeof(uint));
        Assert.Equal(firstId, storage.BufferOf(second));
        var ones = Enumerable.Repeat(1u, Count).ToArray();
        storage.Write(second, 0, MemoryMarshal.AsBytes(ones.AsSpan()));
        storage.Write(totals, 0, new byte[8]);
        buffers = [new("items", second), new("totals", totals)];
        StorageBufferHandle[] readBacks = [totals];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks);
        gpu.Renderer.Render(view, []);
        view.Extras.ShaderInputs = default;
        var sums = new uint[2];
        bool read = false;
        for (int frame = 0; frame < 8 && !read; frame++)
        {
            gpu.Renderer.Render(view, []);
            read = storage.TryRead(totals, MemoryMarshal.AsBytes(sums.AsSpan()), out _);
        }

        Assert.True(read);
        Assert.Equal((uint)Count, sums[0]);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_compute_shader_reloaded_with_another_buffer_binds_that_one()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var storage = gpu.Renderer.StorageBuffers();
        var items = storage.Create(Count * sizeof(uint));
        var totals = storage.Create(2 * sizeof(uint));
        var view = gpu.View(DebugView.None);
        FrameComputeDispatch[] commands = [new(Kernel, null, new ComputeGroups(1), Vector4.Zero)];
        FrameShaderBuffer[] buffers = [new("items", items), new("totals", totals)];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers);
        gpu.Renderer.Render(view, []);

        Install(Kernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            layout(local_size_x = 64) in;

            layout(std430, set = 0, binding = 1) buffer Counts { uint value[]; } counts;

            void main() {
                counts.value[gl_GlobalInvocationID.x] = 7u;
            }
            """);
        Assert.Equal(1, gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { Kernel }));
        var counts = storage.Create(Count * sizeof(uint), readable: true);
        buffers = [new("counts", counts)];
        StorageBufferHandle[] readBacks = [counts];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks);
        gpu.Renderer.Render(view, []);
        view.Extras.ShaderInputs = default;
        var read = new uint[Count];
        bool arrived = false;
        for (int frame = 0; frame < 8 && !arrived; frame++)
        {
            gpu.Renderer.Render(view, []);
            arrived = storage.TryRead(counts, MemoryMarshal.AsBytes(read.AsSpan()), out _);
        }

        Assert.True(arrived);
        Assert.All(read, value => Assert.Equal(7u, value));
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

    // Puts a compiled shader and its layout where the renderer reads them, as live shader reload does, and takes them
    // away after the test.
    private void Install(string name, string text)
    {
        string compiled = TestShaders.Compile(Path.Combine(_root, name, Guid.NewGuid().ToString("N")), name, text);
        foreach (string suffix in (string[])[".spv", ".layout.spv"])
        {
            string path = Path.Combine(ShaderWatch.DefaultFolder, name + suffix);
            File.Copy(Path.ChangeExtension(compiled, suffix), path, overwrite: true);
            if (!_installed.Contains(path))
            {
                _installed.Add(path);
            }
        }
    }
}
