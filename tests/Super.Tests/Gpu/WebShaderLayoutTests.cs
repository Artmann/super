using System.Text.RegularExpressions;
using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

/// <summary>
/// The layouts of the shaders built for the browser, which Shaders.targets keeps in obj\shaders\web where naga is
/// installed, and the WebGPU limits they have to fit.
/// </summary>
public partial class WebShaderLayoutTests
{
    [Fact]
    public void Every_web_shader_fits_WebGPU_limits()
    {
        var files = WebLayouts();
        if (files is null)
        {
            // This machine builds no web shaders: naga isn't installed.
            return;
        }

        Assert.True(files.Length > 50, $"Only {files.Length} web layouts were found.");
        var problems = new List<string>();
        foreach (string file in files)
        {
            string shader = Path.GetFileName(file)[..^".layout.spv".Length];
            var layout = ShaderLayout.FromSpirv(File.ReadAllBytes(file));
            bool raised = RaisedSampledImages.Contains(shader);
            var breaches = WebLimits.Breaches(layout, raised ? WebLimits.RaisedSampledImages : WebLimits.SampledImages);
            if (raised && WebLimits.Breaches(layout).Count == 0)
            {
                problems.Add($"{shader} fits the default sampled images now, so it comes off the raised list.");
            }

            problems.AddRange(breaches.Select(breach => $"{shader}: {breach}"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// The page asks for no texture-formats-tier1 or tier2, which many browsers lack, so every storage texture a web
    /// shader binds has to be one core WebGPU has: a format core WebGPU writes, and read-write only for the 32-bit
    /// single-channel ones. Reading and writing rgba16float in one shader, as the probe blend once did, needs tier 2.
    /// </summary>
    [Fact]
    public void Every_web_storage_texture_is_one_core_WebGPU_binds()
    {
        var files = WebFiles("*.wgsl");
        if (files is null)
        {
            return;
        }

        Assert.True(files.Length > 50, $"Only {files.Length} web shaders were found.");
        var problems = new List<string>();
        foreach (string file in files)
        {
            foreach (Match storage in StorageTexture().Matches(File.ReadAllText(file)))
            {
                string format = storage.Groups["format"].Value;
                string access = storage.Groups["access"].Value;
                if (!CoreStorageFormats.Contains(format))
                {
                    problems.Add($"{Path.GetFileName(file)}: {storage.Value} is a storage format only a feature allows.");
                }
                else if (access == "read_write" && !format.StartsWith("r32", StringComparison.Ordinal))
                {
                    problems.Add($"{Path.GetFileName(file)}: {storage.Value} is read and written, which needs texture-formats-tier2.");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // The formats core WebGPU binds as storage, written or read, from the spec's "Plain color formats" table.
    private static readonly HashSet<string> CoreStorageFormats =
    [
        "rgba8unorm", "rgba8uint", "rgba8sint", "rgba16uint", "rgba16sint", "rgba16float",
        "r32uint", "r32sint", "r32float", "rgba32uint", "rgba32sint", "rgba32float",
    ];

    [GeneratedRegex(@"texture_storage_\w+<(?<format>\w+),\s*(?<access>\w+)>")]
    private static partial Regex StorageTexture();

    // The shaders that bind more sampled images than WebGPU's default, up to WebLimits.RaisedSampledImages, which the
    // web device asks for. The lighting pass reads every image of the frame at once. The shaders that draw with a
    // material read fewer of its 17 textures than that, and the layout holds only those they read.
    private static readonly HashSet<string> RaisedSampledImages = ["lighting.frag"];

    /// <summary>
    /// The split can number a binding the code never reads the same as one it does. The layout comes from after the
    /// optimizing, which drops the unread one, so WebGPU never sees two bindings at one number.
    /// </summary>
    [Fact]
    public void No_two_bindings_of_a_web_shader_share_a_number()
    {
        var files = WebLayouts();
        if (files is null)
        {
            return;
        }

        var shared = files
            .SelectMany(file => ShaderLayout.FromSpirv(File.ReadAllBytes(file)).Bindings
                .GroupBy(named => (named.Binding.Group, named.Binding.Binding))
                .Where(group => group.Count() > 1)
                .Select(group => $"{Path.GetFileName(file)}: {string.Join(", ", group.Select(named => named.Name))} at binding {group.Key.Binding} of group {group.Key.Group}"))
            .ToList();

        Assert.True(shared.Count == 0, string.Join(Environment.NewLine, shared));
    }

    /// <summary>
    /// Two stages of one pipeline share a group's numbers, so the split has to number them the same way in every
    /// shader: binding n becomes 2n, and a sampler split from it 2n + 1. Numbered per shader, particle.vert's
    /// shadowCompareTexture_image and particle.frag's depthTexture_sampler both came out as binding 1 of group 1.
    /// </summary>
    [Fact]
    public void Every_web_sampler_has_an_odd_binding_and_everything_else_an_even_one()
    {
        var files = WebLayouts();
        if (files is null)
        {
            return;
        }

        var odd = files
            .SelectMany(file => ShaderLayout.FromSpirv(File.ReadAllBytes(file)).Bindings
                .Where(named => named.Binding.Kind is not ResourceKind.Structure)
                .Where(named => named.Binding.Binding % 2 != (named.Binding.Kind == ResourceKind.Sampler ? 1 : 0))
                .Select(named => $"{Path.GetFileName(file)}: {named.Name} ({named.Binding.Kind}) at binding {named.Binding.Binding} of group {named.Binding.Group}"))
            .ToList();

        Assert.True(odd.Count == 0, string.Join(Environment.NewLine, odd));
    }

    [Fact]
    public void The_web_layout_splits_an_image_from_its_sampler_and_keeps_both_names()
    {
        var files = WebLayouts();
        if (files is null)
        {
            return;
        }

        var layout = ShaderLayout.FromSpirv(File.ReadAllBytes(files.Single(file => Path.GetFileName(file) == "tonemap.frag.layout.spv")));

        Assert.True(layout.TryFind("hdrTexture_image", out var image));
        Assert.True(layout.TryFind("hdrTexture_sampler", out var sampler));
        Assert.Equal(ResourceKind.SampledImage, image.Kind);
        Assert.Equal(ResourceKind.Sampler, sampler.Kind);
        Assert.Equal(image.Group, sampler.Group);
        Assert.Equal(image.Binding + 1, sampler.Binding);
        Assert.False(layout.TryFind("hdrTexture", out _));
    }

    [Fact]
    public void A_shader_inside_every_limit_has_no_breaches()
    {
        var bindings = Many("texture", ResourceKind.SampledImage, WebLimits.SampledImages)
            .Concat(Many("sampler", ResourceKind.Sampler, WebLimits.Samplers))
            .Concat(Many("buffer", ResourceKind.StorageBuffer, WebLimits.StorageBuffers))
            .Concat(Many("image", ResourceKind.StorageImage, WebLimits.StorageImages))
            .Concat(Many("uniform", ResourceKind.UniformBuffer, WebLimits.UniformBuffers))
            .ToArray();

        Assert.Empty(WebLimits.Breaches(bindings, WebLimits.ColourTargets));
    }

    [Theory]
    [InlineData(nameof(ResourceKind.SampledImage), 17, "It binds 17 sampled images, and WebGPU has 16.")]
    [InlineData(nameof(ResourceKind.Sampler), 17, "It binds 17 samplers, and WebGPU has 16.")]
    [InlineData(nameof(ResourceKind.StorageBuffer), 9, "It binds 9 storage buffers, and WebGPU has 8.")]
    [InlineData(nameof(ResourceKind.StorageImage), 5, "It binds 5 storage images, and WebGPU has 4.")]
    [InlineData(nameof(ResourceKind.UniformBuffer), 13, "It binds 13 uniform buffers, and WebGPU has 12.")]
    public void One_binding_too_many_is_a_breach(string kind, int count, string expected)
    {
        Assert.Equal([expected], WebLimits.Breaches(Many("binding", Enum.Parse<ResourceKind>(kind), count), 1));
    }

    [Fact]
    public void A_raised_sampled_image_limit_takes_32_and_breaks_at_33()
    {
        Assert.Empty(WebLimits.Breaches(Many("texture", ResourceKind.SampledImage, 32), 1, sampledImages: 32));
        Assert.Equal(["It binds 33 sampled images, and WebGPU has 32."],
            WebLimits.Breaches(Many("texture", ResourceKind.SampledImage, 33), 1, sampledImages: 32));
    }

    [Fact]
    public void A_fifth_group_is_a_breach()
    {
        var bindings = new[] { new NamedBinding("far", new ShaderBinding(4, 0, ResourceKind.UniformBuffer, 1)) };

        Assert.Equal(["It uses 5 groups, and WebGPU has 4."], WebLimits.Breaches(bindings, 1));
    }

    [Fact]
    public void A_ninth_colour_target_is_a_breach()
    {
        Assert.Equal(["It writes 9 colour targets, and WebGPU has 8."], WebLimits.Breaches([], 9));
    }

    [Theory]
    [InlineData(nameof(ResourceKind.ImageWithSampler), 1, "textures is an image with its sampler, which WebGPU binds apart.")]
    [InlineData(nameof(ResourceKind.SampledImage), 0, "textures is an array of bindings, which WebGPU doesn't have.")]
    [InlineData(nameof(ResourceKind.Structure), 1, "textures is an acceleration structure, which WebGPU doesn't have.")]
    public void A_binding_WebGPU_has_no_kind_of_is_a_breach(string kind, int count, string expected)
    {
        var bindings = new[] { new NamedBinding("textures", new ShaderBinding(0, 0, Enum.Parse<ResourceKind>(kind), count)) };

        Assert.Equal([expected], WebLimits.Breaches(bindings, 1));
    }

    [Fact]
    public void A_fragment_shader_counts_the_colour_targets_it_writes()
    {
        Assert.Equal(7, Load("gbuffer.frag").ColourTargets);
        Assert.Equal(1, Load("tonemap.frag").ColourTargets);
        Assert.Equal(0, Load("fullscreen.vert").ColourTargets);
    }

    private static NamedBinding[] Many(string name, ResourceKind kind, int count) =>
        [.. Enumerable.Range(0, count).Select(at => new NamedBinding($"{name}{at}", new ShaderBinding(at % WebLimits.Groups, at, kind, 1)))];

    internal static ShaderLayout Load(string shader) =>
        ShaderLayout.FromSpirv(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "shaders", shader + ".layout.spv")));

    // The web layouts the Rendition build left in its obj folder, or null when it builds none.
    internal static string[]? WebLayouts() => WebFiles("*.layout.spv");

    // The web shaders' files of one kind the Rendition build left in its obj folder, or null when it builds none.
    private static string[]? WebFiles(string pattern)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string web = Path.Combine(folder.FullName, "src", "Rendition", "obj", "shaders", "web");
            if (File.Exists(Path.Combine(folder.FullName, "src", "Rendition", "Rendition.csproj")))
            {
                return Directory.Exists(web) ? Directory.GetFiles(web, pattern) : null;
            }
        }

        throw new DirectoryNotFoundException("No folder above the tests holds src/Rendition/Rendition.csproj.");
    }
}
