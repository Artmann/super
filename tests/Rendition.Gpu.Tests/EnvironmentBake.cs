using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

internal static class EnvironmentBake
{
    /// <summary>Renders the studio, or a clear sky over its floor, into the cube maps, and waits for it.</summary>
    public static void Bake(this EnvironmentMap environment, (VulkanGpu Layer, VulkanContext Context) gpu, EnvironmentDescription description, SkySun sky)
    {
        environment.SetDescription(description);
        gpu.Layer.RecordLikeAFrame(gpu.Context, list => environment.Record(list, sky));
    }
}
