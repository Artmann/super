using System.Numerics;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>The environment's cubes, drawn and filtered by compute, come out the same on every backend.</summary>
[Collection(DebugLayerCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class EnvironmentBackendGpuTests(VulkanIfAny gpu)
{
    public static TheoryData<GpuBackend> Backends => GpuLayerBackendGpuTests.Backends;

    [Theory]
    [MemberData(nameof(Backends))]
    public void The_flat_soft_light_of_a_studio_is_its_colour(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var colour = new Vector3(0.25f, 0.5f, 0.125f);

        var (irradiance, reflection) = Flat(device, new EnvironmentDescription { Ceiling = colour, Horizon = colour, Floor = colour }, default);

        Assert.True(Vector3.Distance(colour, irradiance) < 2e-3f, $"Expected the soft light {colour}, got {irradiance}");
        Assert.True(Vector3.Distance(colour, reflection) < 2e-3f, $"Expected the roughest reflection {colour}, got {reflection}");
    }

    // It compares with Vulkan, so CI's WARP runs, which have no Vulkan GPU, leave it out.
    [WindowsFact]
    [Trait("Needs", "Vulkan")]
    public void A_clear_sky_at_sunrise_gives_Direct3D12_the_flat_light_Vulkan_gives()
    {
        // Forest's morning sun, low over the horizon.
        var sun = new SkySun(3f, Vector3.Normalize(new Vector3(0.39f, 0.3f, -0.92f)), new Vector3(1000f), MathF.Cos(0.0047f));
        var floor = new Vector3(0.2f);

        (Vector3 Irradiance, Vector3 Reflection) vulkan, direct3D;
        using (var opened = BackendDevice.Open(GpuBackend.Vulkan, gpu))
        {
            vulkan = Flat(opened.Device, new EnvironmentDescription { Floor = floor }, sun);
        }

        using (var opened = BackendDevice.Open(GpuBackend.Direct3D12, gpu))
        {
            direct3D = Flat(opened.Device, new EnvironmentDescription { Floor = floor }, sun);
        }

        Assert.True(Vector3.Distance(vulkan.Irradiance, direct3D.Irradiance) < 0.01f,
            $"Vulkan's soft light is {vulkan.Irradiance}, Direct3D 12's {direct3D.Irradiance}");
        Assert.True(Vector3.Distance(vulkan.Reflection, direct3D.Reflection) < 0.01f,
            $"Vulkan's roughest reflection is {vulkan.Reflection}, Direct3D 12's {direct3D.Reflection}");
    }

    // Draws the environment and reads back its flat colours, with no validation message on the way.
    private static (Vector3 Irradiance, Vector3 Reflection) Flat(GpuDevice device, in EnvironmentDescription description, SkySun sun)
    {
        int errors = device.Health.ValidationErrors;
        using var noise = new CloudNoise(device);
        using var environment = new EnvironmentMap(device, (noise.RepeatId, noise.Weather));
        environment.SetDescription(description);
        device.Queue.SubmitNow(list => environment.Record(list, sun));

        device.Queue.WaitIdle();
        Assert.Equal(errors, device.Health.ValidationErrors);
        return environment.Flat;
    }
}
