using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

/// <summary>
/// WebGPU's default limits, which a browser gives every page, and the ways a shader's layout goes past them.
/// </summary>
internal static class WebLimits
{
    public const int Groups = 4;
    public const int SampledImages = 16;
    public const int Samplers = 16;
    public const int StorageBuffers = 8;
    public const int StorageImages = 4;
    public const int UniformBuffers = 12;
    public const int ColourTargets = 8;

    /// <summary>
    /// The sampled images a stage may bind when the web device asks for more than the default, as it does for the
    /// lighting pass. Desktop browsers and most phones give 48 or more; one that gives only the default can't light a frame.
    /// </summary>
    public const int RaisedSampledImages = 32;

    /// <summary>Each limit <paramref name="layout"/> goes past, said in a line.</summary>
    public static List<string> Breaches(ShaderLayout layout, int sampledImages = SampledImages) =>
        Breaches(layout.Bindings, layout.ColourTargets, sampledImages);

    /// <summary>
    /// Each limit a shader with <paramref name="named"/> bindings and <paramref name="colourTargets"/> goes past, where a
    /// stage may bind <paramref name="sampledImages"/> sampled images.
    /// </summary>
    public static List<string> Breaches(IReadOnlyList<NamedBinding> named, int colourTargets, int sampledImages = SampledImages)
    {
        var breaches = new List<string>();
        var bindings = named.Select(each => each.Binding).ToArray();

        int groups = bindings.Length == 0 ? 0 : bindings.Max(binding => binding.Group) + 1;
        if (groups > Groups)
        {
            breaches.Add($"It uses {groups} groups, and WebGPU has {Groups}.");
        }

        foreach (var (name, binding) in named.OrderBy(each => each.Name, StringComparer.Ordinal))
        {
            if (binding.Count != 1)
            {
                breaches.Add($"{name} is an array of bindings, which WebGPU doesn't have.");
            }

            if (binding.Kind == ResourceKind.ImageWithSampler)
            {
                breaches.Add($"{name} is an image with its sampler, which WebGPU binds apart.");
            }

            if (binding.Kind == ResourceKind.Structure)
            {
                breaches.Add($"{name} is an acceleration structure, which WebGPU doesn't have.");
            }
        }

        Count(ResourceKind.SampledImage, sampledImages, "sampled images");
        Count(ResourceKind.Sampler, Samplers, "samplers");
        Count(ResourceKind.StorageBuffer, StorageBuffers, "storage buffers");
        Count(ResourceKind.StorageImage, StorageImages, "storage images");
        Count(ResourceKind.UniformBuffer, UniformBuffers, "uniform buffers");

        if (colourTargets > ColourTargets)
        {
            breaches.Add($"It writes {colourTargets} colour targets, and WebGPU has {ColourTargets}.");
        }

        return breaches;

        void Count(ResourceKind kind, int limit, string what)
        {
            int count = bindings.Where(binding => binding.Kind == kind).Sum(binding => Math.Max(binding.Count, 1));
            if (count > limit)
            {
                breaches.Add($"It binds {count} {what}, and WebGPU has {limit}.");
            }
        }
    }
}
