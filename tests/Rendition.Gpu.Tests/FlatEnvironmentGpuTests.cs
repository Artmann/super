using System.Numerics;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class FlatEnvironmentGpuTests(GpuFixture gpu)
{
    // No turbidity: the environment's bands, with no clear sky.
    private static readonly SkySun Bands = default;

    private static readonly (Vector3 First, Vector3 Second) Colours = (new(0.75f, 0.25f, 0.5f), new(0.125f, 0.375f, 1f));

    [Fact]
    public void Flat_colours_are_the_studio_colour_with_panels_only_in_the_reflection()
    {
        int errors = gpu.ValidationErrors;
        var colour = new Vector3(0.25f, 0.5f, 0.125f);
        using var studio = new Studio(gpu.Context);

        // The same colour every way, so every face's middle, at any blur, is that colour. A panel overhead shows only in
        // the reflections: the irradiance leaves panels to the direct lights.
        studio.Bake(Uniform(colour) with
        {
            Panels =
            [
                new() { Direction = Vector3.UnitY, HalfWidth = 0.5f, HalfHeight = 0.5f, Radiance = new Vector3(20f) },
            ],
        });

        var (irradiance, reflection) = studio.Environment.Flat;

        AssertClose(colour, irradiance);
        Assert.True(reflection.Y > colour.Y + 0.05f, $"The panel should brighten the flat reflection, got {reflection}");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Flat_colours_follow_each_bake()
    {
        using var studio = new Studio(gpu.Context);

        studio.Bake(Uniform(Colours.First));
        var (firstIrradiance, firstReflection) = studio.Environment.Flat;
        studio.Bake(Uniform(Colours.Second));
        var (secondIrradiance, secondReflection) = studio.Environment.Flat;

        AssertClose(Colours.First, firstIrradiance);
        AssertClose(Colours.First, firstReflection);
        AssertClose(Colours.Second, secondIrradiance);
        AssertClose(Colours.Second, secondReflection);
    }

    [Fact]
    public void A_copy_owed_while_the_last_was_read_back_is_made_once_the_sky_settles()
    {
        int errors = gpu.ValidationErrors;
        using var studio = new Studio(gpu.Context);
        var (layer, environment) = (studio.Layer, studio.Environment);
        studio.Bake(Uniform(Colours.First));

        // The change and the slices after it all run while the first frame's read is out, so each of their copies is
        // owed. The first frame's copy, read back, still has the earlier roughest reflections.
        environment.SetDescription(Uniform(Colours.Second));
        Frame(layer, list => environment.RecordFrame(list, Bands, changed: true));
        while (environment.Unfinished)
        {
            Frame(layer, list => environment.RecordFrame(list, Bands, changed: false));
        }

        layer.Bridge.FinishReads();
        AssertClose(Colours.First, environment.Flat.Reflection);

        // Nothing changes and nothing is left to draw, but the owed copy is still made.
        layer.RecordLikeAFrame(gpu.Context, list => environment.RecordFrame(list, Bands, changed: false));
        AssertClose(Colours.Second, environment.Flat.Reflection);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // Records like a frame without ending its reads, as when the GPU is still drawing it.
    private void Frame(VulkanGpu layer, Action<Rendition.Gpu.CommandList> record) =>
        gpu.Context.SubmitAndWait(cmd =>
        {
            layer.Bridge.Frames.RecordInto(cmd, record);
            layer.Bridge.FlushWrites();
        });

    // The same colour every way, with no panels.
    private static EnvironmentDescription Uniform(Vector3 colour) => new() { Ceiling = colour, Horizon = colour, Floor = colour };

    private static void AssertClose(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < 2e-3f, $"Expected {expected}, got {actual}");
    }

    // An environment with the layer and cloud noise it needs.
    private sealed class Studio : IDisposable
    {
        private readonly VulkanContext _context;
        private readonly CloudNoise _noise;

        public Studio(VulkanContext context)
        {
            _context = context;
            Layer = new VulkanGpu(context);
            _noise = new CloudNoise(context, Layer);
            Environment = new EnvironmentMap(context, Layer, (_noise.RepeatId, _noise.Weather));
        }

        public VulkanGpu Layer { get; }

        public EnvironmentMap Environment { get; }

        public void Bake(in EnvironmentDescription description) => Environment.Bake((Layer, _context), description, Bands);

        public void Dispose()
        {
            Environment.Dispose();
            _noise.Dispose();
            Layer.Dispose();
        }
    }
}
