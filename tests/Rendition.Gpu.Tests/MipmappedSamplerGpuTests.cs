using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class MipmappedSamplerGpuTests(GpuFixture gpu)
{
    private const uint SourceSize = 16;
    private const uint SourceMips = 5;

    // Must match the Filter block in Shaders/environment_filter.comp.
    [StructLayout(LayoutKind.Sequential)]
    private struct FilterConstants
    {
        public int Irradiance;
        public float Roughness;
        public float TexelAngle;
        public float LodBias;
        public uint Samples;
    }

    [Fact]
    public void A_mipmapped_sampler_reads_the_lower_mips_a_plain_one_never_does()
    {
        int errors = gpu.ValidationErrors;

        // The source's sharpest mip is black and every other white, and the bias sends every sample two mips down.
        float mipmapped = FilteredBrightness(mipmapped: true);
        float plain = FilteredBrightness(mipmapped: false);

        Assert.InRange(mipmapped, 0.5f, 10f);
        Assert.InRange(plain, 0f, 0.001f);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private float FilteredBrightness(bool mipmapped)
    {
        var context = gpu.Context;
        using var layer = new VulkanGpu(context);
        using var source = new EnvironmentCube(layer, SourceSize, SourceMips);
        using var target = new EnvironmentCube(layer, 8, 1);
        using var filter = new CubeShader<FilterConstants>(layer, "environment_filter.comp");
        using var group = new ImageGroup(layer, layer.CreateSampler(new SamplerDescription(SamplerFilter.Linear, Mipmapped: mipmapped)));
        group.Make(filter.Pipeline, 0, [("source", source.Sampled), new GroupImage("target", target.Storage(0), Use: GroupImageUse.Written)]);
        var readback = layer.CreateBuffer(new BufferDescription(CubeCentres.Bytes, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        var bytes = new byte[CubeCentres.Bytes];
        var list = new CommandList();
        Fill(list, source);
        filter.Record(list, group.Id, target.Level(0), new FilterConstants
        {
            Irradiance = 1,
            TexelAngle = 4f * MathF.PI / (6f * SourceSize * SourceSize),
            LodBias = 2f,
            Samples = 64,
        });
        CubeCentres.Copy(list, target.Level(0), readback, 0);

        context.SubmitAndWait(cmd =>
        {
            layer.Bridge.Play(list, cmd);
            Assert.False(layer.Read(readback, bytes));
        });

        layer.Bridge.FinishReads();
        Assert.True(layer.Read(readback, bytes));
        var mean = CubeCentres.Mean(bytes);
        return (mean.X + mean.Y + mean.Z) / 3f;
    }

    // Clears the sharpest mip to black and the rest to white, each mip's six faces as the targets of a render pass, as the
    // renderer draws a cube's mips; the layer leaves them ready to sample.
    private static void Fill(CommandList list, EnvironmentCube cube)
    {
        for (int mip = 0; mip < SourceMips; mip++)
        {
            float shade = mip == 0 ? 0f : 1f;
            list.BeginRenderPass([new ColorTarget(cube.Storage(mip), LoadOp.Clear, new Vector4(shade, shade, shade, 1f))], null);
            list.EndPass();
        }
    }
}
