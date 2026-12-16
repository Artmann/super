using System.Runtime.InteropServices;
using Rendition.Passes;

namespace Rendition.Gpu.Tests;

// The Direct3D 12 player plays a frame the renderer records each frame, so once warm it must allocate nothing, as the
// Vulkan one doesn't: no closures per draw, no boxing when it looks up the textures it moved.
[Collection(DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class D3D12PlayerAllocationGpuTests(GpuFixture gpu)
{
    private const int Size = 4;
    private const int Draws = 32;
    private const int Warm = 8;
    private const int Frames = 16;

    private static readonly float[] Blue = [0f, 0.5f];

    [WindowsFact]
    public void A_warm_frame_of_draws_sampling_a_texture_compute_writes_allocates_nothing()
    {
        using var opened = BackendDevice.Open(GpuBackend.Direct3D12, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;

        // A texture only compute writes rests where compute writes it, so every draw that samples it has it lent, and
        // the second dispatch has to have it back.
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.Storage));
        var view = device.CreateView(texture, default);
        var target = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.RenderTarget));
        var targetView = device.CreateView(target, default);
        using var fill = new ComputePass(device, "test_fill.comp");
        using var sample = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        BindGroupId[] fillGroups = [device.CreateBindGroup(fill.Pipeline, 0, [Bind.StorageImage("outputImage", view)])];
        BindGroupId[] sampleGroups = [device.CreateBindGroup(sample.Pipeline, 0, [Bind.Image("sourceTexture", view, sampler)])];
        ColorTarget[] targets = [new ColorTarget(targetView, LoadOp.DontCare, default)];
        var retire = new List<IDisposable>();

        void Frame(int frame)
        {
            int slot = frame % 2;
            device.Queue.WaitFrame(slot);
            var list = device.Queue.BeginFrame(slot, retire);
            for (int pass = 0; pass < 2; pass++)
            {
                fill.Record(list, fillGroups, MemoryMarshal.AsBytes<float>(Blue), (1, 1, 1));
                for (int draw = 0; draw < Draws; draw++)
                {
                    sample.Record(list, targets, sampleGroups, []);
                }
            }

            device.Queue.SubmitFrame(slot, retire, opened.Surface!);
        }

        for (int frame = 0; frame < Warm; frame++)
        {
            Frame(frame);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = Warm; frame < Warm + Frames; frame++)
        {
            Frame(frame);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        device.Queue.WaitIdle();

        Assert.True(allocated == 0, $"{Frames} warm frames of {2 * (Draws + 1)} commands each allocated {allocated} bytes.");
        Assert.Equal(errors, device.Health.ValidationErrors);
    }
}
