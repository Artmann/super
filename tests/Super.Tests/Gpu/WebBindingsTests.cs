using Rendition;
using Rendition.Gpu;
using Rendition.Gpu.Web;

namespace Super.Tests.GpuLayer;

/// <summary>
/// How the browser's GPU layer turns a bind group's names into the binding numbers of the web shaders, on the real web
/// layouts the build copies to shaders\web. Where naga isn't installed there are none, and the tests check nothing.
/// </summary>
public class WebBindingsTests
{
    private static readonly SamplerId Nearest = new(101);
    private static readonly SamplerId Mip = new(102);
    private static readonly SamplerId Shadow = new(103);

    private static readonly WebBindings Bindings = new(new Dictionary<string, SamplerId>
    {
        ["nearestSampler"] = Nearest,
        ["mipSampler"] = Mip,
        ["shadowSampler"] = Shadow,
    });

    [Fact]
    public void A_combined_image_binds_its_split_image_and_sampler()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var entries = Bindings.Resolve("lighting", stages, 1, LightingGroup());

        Assert.Contains(new WebEntry(2, WebResource.View, ViewOf("depthTexture")), entries);
        Assert.Contains(new WebEntry(3, WebResource.Sampler, SamplerOf("depthTexture")), entries);
    }

    [Fact]
    public void An_image_the_web_shader_reads_with_a_shared_sampler_binds_only_its_image()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var entries = Bindings.Resolve("lighting", stages, 1, LightingGroup());

        Assert.Contains(new WebEntry(0, WebResource.View, ViewOf("baseColorMetallicTexture")), entries);
        Assert.DoesNotContain(entries, entry => entry.Id == SamplerOf("baseColorMetallicTexture"));
    }

    [Fact]
    public void Shared_samplers_are_filled_by_name()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var entries = Bindings.Resolve("lighting", stages, 1, LightingGroup());

        Assert.Contains(new WebEntry(25, WebResource.Sampler, Nearest.Value), entries);
        Assert.Contains(new WebEntry(26, WebResource.Sampler, Mip.Value), entries);
        Assert.Contains(new WebEntry(27, WebResource.Sampler, Shadow.Value), entries);
    }

    [Fact]
    public void A_binding_nothing_fills_is_named()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var binds = LightingGroup().Where(bind => bind.Name != "planarTexture").ToArray();

        var error = Assert.Throws<InvalidOperationException>(() => Bindings.Resolve("lighting", stages, 1, binds));
        Assert.Equal("Nothing fills 'planarTexture_image' in group 1 of 'lighting'.", error.Message);
    }

    [Fact]
    public void Buffers_go_by_instance_name()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var entries = Bindings.Resolve("lighting", stages, 0, FrameGroup());

        Assert.Contains(new WebEntry(0, WebResource.Buffer, BufferOf("frame")), entries);
        Assert.Contains(new WebEntry(3, WebResource.Buffer, BufferOf("LocalLights")), entries);
    }

    [Fact]
    public void A_name_the_shaders_dont_declare_is_left_out()
    {
        var stages = Lighting();
        if (stages is null)
        {
            return;
        }

        var binds = FrameGroup().Append(Bind.Buffer("nothingCallsThis", new BufferId(4242))).ToArray();

        var entries = Bindings.Resolve("lighting", stages, 0, binds);

        Assert.DoesNotContain(entries, entry => entry.Id == 4242);
        Assert.Equal(entries.Length, entries.Select(entry => entry.Binding).Distinct().Count());
    }

    // The names lighting.frag reads in group 1, as the lighting pass binds them, but for the light probes' atlases,
    // which the web shader names for the atlas.
    private static readonly string[] LightingNames =
    [
        "baseColorMetallicTexture", "normalRoughnessAoTexture", "depthTexture", "shadowDepthTexture",
        "shadowCompareTexture", "reflectionTexture", "irradianceTexture", "emissiveClearcoatTexture",
        "ambientOcclusionTexture", "historyTexture", "probeTexture", "probeIrradianceAtlas", "probeDepthAtlas",
        "bakedTexture", "shadowMaskTexture", "tracedTexture", "bounceTexture", "backgroundTexture", "planarTexture",
    ];

    // Each image is view 9000 plus its place in the list, with sampler 8000 plus its place.
    private static int ViewOf(string name) => 9000 + Array.IndexOf(LightingNames, name);

    private static int SamplerOf(string name) => 8000 + Array.IndexOf(LightingNames, name);

    private static int BufferOf(string name) => 7000 + Array.FindIndex(KitEntries.Frame, entry => entry.Name == name);

    private static Bind[] LightingGroup() =>
        [.. LightingNames.Select(name => Bind.Image(name, new ViewId(ViewOf(name)), new SamplerId(SamplerOf(name))))];

    // The frame group as the renderer lays it out, each buffer 7000 plus its binding and each image 6000 plus it.
    private static Bind[] FrameGroup() =>
    [
        .. KitEntries.Frame.Select(entry => entry.Kind == ResourceKind.ImageWithSampler
            ? Bind.Image(entry.Name, new ViewId(6000 + entry.Binding), new SamplerId(6100 + entry.Binding))
            : Bind.Buffer(entry.Name, new BufferId(BufferOf(entry.Name)))),
    ];

    // The lighting pass's stages, fullscreen.vert and lighting.frag, from the web layouts in the build output.
    private static ShaderLayout[]? Lighting()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "shaders", "web");
        if (!Directory.Exists(folder))
        {
            // This machine builds no web shaders: naga isn't installed.
            return null;
        }

        return [Load(folder, "fullscreen.vert"), Load(folder, "lighting.frag")];
    }

    private static ShaderLayout Load(string folder, string shader) =>
        ShaderLayout.FromSpirv(File.ReadAllBytes(Path.Combine(folder, shader + ".layout.spv")));
}
