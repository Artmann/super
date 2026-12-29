using System.Numerics;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What the transparent pass needs of the frame: its descriptor set, the view, how far the wind reaches, and the effects
/// switched off, which plain glass is built without.
/// </summary>
internal readonly record struct TransparentFrame(BindGroupId FrameSet, TransparentView View, WindReach Wind, RenderEffects Off);

/// <summary>
/// The particles a view draws: the pass that draws them, the frame's slot, the parts of the lighting they are built
/// with (<see cref="LightingCuts.ForParticles"/>), and the simulated pools, or null for a view that draws none.
/// </summary>
internal readonly record struct ParticleDraws(ParticlePass Pass, int FrameIndex, LightingParts Kept, SimulatedParticles? Pools);

/// <summary>Where glass is seen from: to sort it, and to tell where on screen it lands.</summary>
internal readonly record struct TransparentView(Vector3 Eye, Vector3 Forward, Matrix4x4 ViewProjection)
{
    public static TransparentView From(in Matrix4x4 view, in Matrix4x4 projection)
    {
        Matrix4x4.Invert(view, out var world);
        var forward = -new Vector3(view.M13, view.M23, view.M33);
        return new TransparentView(world.Translation, forward, view * projection);
    }
}

/// <summary>
/// Blends glass and particles over the lit image, furthest first, so each covers what's
/// behind it. Glass can't go through the G-buffer, which holds only one surface per
/// pixel, so it's shaded as it's drawn. It sees the scene through a copy of the picture,
/// with blurrier mips for frosted glass, and bends it by its IOR. See
/// <see cref="TransparentPlan"/> for when the copy is made.
/// </summary>
internal sealed class TransparentPass : IDisposable
{
    // What glass reads in its group 2, one to a binding from 0, as transparent.frag names them.
    private static readonly string[] EnvironmentNames =
        ["reflectionTexture", "irradianceTexture", "sceneColor", "sceneDepth", "probeTexture", "backgroundTexture", "reflectionSourceTexture", "planarReflectionTexture"];

    private readonly GpuDevice _gpu;
    private readonly GroupLayoutId _environmentLayout;
    private readonly (EnvironmentMap Environment, ReflectionProbes Probes) _sky;
    private readonly DescriptorKit _kit;
    private readonly SceneList _list;

    // The shaders' pipelines, shader 0 the plain glass, and the materials they draw.
    private readonly ScenePipelines _scene;

    // Plain glass, shader 0, for each mix of the lighting's parts it is built with. The list destroys them.
    private readonly PartPipelines<LightingParts, PipelineVariants> _plainGlass;

    private readonly List<TransparentStep> _steps = [];
    private readonly TransparentRuns _runs;
    private GlassItem[] _glass = new GlassItem[64];

    public TransparentPass(
        GpuDevice device,
        GroupLayoutId frame,
        ResourceTable resources,
        (EnvironmentMap Environment, ReflectionProbes Probes) sky,
        DescriptorKit kit)
    {
        (_gpu, _sky, _kit) = (device, sky, kit);
        _scene = new ScenePipelines([], resources);

        // The studio's reflections and light, the copy of the scene, depth, the reflection probes and the background.
        _environmentLayout = _gpu.CreateGroupLayout(KitEntries.Textures(EnvironmentNames));

        _list = new SceneList(device, frame, resources, _environmentLayout);

        var plain = _gpu.CreateShader("transparent.frag");
        _plainGlass = new(kept => Make(plain, overrides: LightingCuts.Constants(kept)), _ => { });
        _scene.Shaded.Add(_plainGlass.For(LightingParts.All));
        _runs = new TransparentRuns(_list, _scene);
    }

    /// <summary>The shaders it draws with, numbered as <see cref="AddShader"/> took them.</summary>
    public GlassShaders Shaders { get; } = new();

    /// <summary>
    /// Adds a glass shader. <paramref name="vertex"/> moves its vertices; the handle doesn't say so
    /// (<see cref="SurfaceShaderHandle.MovesVertices"/>), since the shadow maps number only the solid shaders, so its
    /// shadow stays where the mesh is. A shader whose code never reads the copy of the scene gets none made for it.
    /// </summary>
    public SurfaceShaderHandle AddShader(byte[] code, string name, SurfaceVertexCode? vertex = null)
    {
        var layout = ShaderLayout.FromSpirv(code);
        bool channels = SceneDraws.ReadsChannels(layout.HighestInput);
        var moving = default(ShaderId);
        if (vertex is not null)
        {
            moving = _gpu.CreateShader(channels ? vertex.Channels : vertex.Plain, ShaderStages.Vertex,
                SurfaceVertexNames.For(name, channels ? SurfaceVertexNames.Channels : SurfaceVertexNames.Plain));
        }

        _scene.Shaded.Add(Make(_gpu.CreateShader(code, ShaderStages.Fragment, name), channels, moving));
        Shaders.Add(name, layout);
        return new SurfaceShaderHandle(Shaders.Count - 1) { Transparent = true, ReadsChannels = channels };
    }

    // Tests reversed depth without writing it and blends over the scene in sorting order. A shader that reads a mesh's
    // channels gets them from gbuffer_channels.vert, and one with a vertex part of its own is drawn through that.
    // Plain glass is built with overrides, its parts of the lighting's.
    private PipelineVariants Make(ShaderId fragment, bool channels = false, ShaderId moving = default, ReadOnlySpan<uint> overrides = default) =>
        _list.Make(new RenderPipelineDescription
        {
            VertexShader = moving.Value != 0 ? moving : _gpu.CreateShader(channels ? "gbuffer_channels.vert" : "gbuffer.vert"),
            FragmentShader = fragment,
            Overrides = overrides,
            Targets = [new ColorTargetState(GBuffer.HdrFormat, BlendState.Premultiplied)],
            Vertices = channels ? SceneDraws.ChannelVertices : SceneDraws.Vertices,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: false),
        });

    /// <summary>
    /// Makes a view's group: the sky, the reflection probes, the copy of the view's scene, read through its mips, and its
    /// depth, which glass reads nearest while depth is also attached for testing. Call again after a resize and when the
    /// probes' array grows, while the GPU is idle.
    /// </summary>
    public void WriteTargets(ViewBlend view, GBuffer targets, ViewId planarReflection) =>
        view.Glass.Make(_environmentLayout,
        [
            (EnvironmentNames[0], _sky.Environment.Reflections),
            (EnvironmentNames[1], _sky.Environment.Irradiance),
            (EnvironmentNames[GlassShaders.SceneBinding], targets.SceneColor.Id),
            new GroupImage(EnvironmentNames[3], targets.Depth.Id, _kit.Nearest, GroupImageUse.Depth),
            (EnvironmentNames[4], _sky.Probes.Cubes.View),
            (EnvironmentNames[5], _sky.Environment.Background),
            new GroupImage(EnvironmentNames[6], targets.ReflectionSource.Id, _kit.Nearest),
            new GroupImage(EnvironmentNames[7], planarReflection, _kit.Nearest),
        ]);

    /// <summary>
    /// Draws a view's glass and particles in one order, furthest first, over Hdr with depth attached read-only.
    /// </summary>
    public void Record(
        CommandList list, (GBuffer Targets, ViewBlend Blend) view, in SceneGeometry scene, in TransparentFrame frame, in ParticleDraws particles)
    {
        int glassCount = CollectGlass(scene.Draws, scene.Details, frame.View, frame.Wind);
        var pools = particles.Pools is { } simulated ? simulated.Draws : [];
        TransparentPlan.Build(_glass.AsSpan(0, glassCount), view.Blend.Particles.Sorted, pools, frame.View, _steps);
        if (_steps.Count == 0)
        {
            return;
        }

        _scene.Shaded[0] = _plainGlass.For(LightingCuts.ForGlass(frame.Off));
        _runs.Record(list, (view.Targets, frame.FrameSet, view.Blend), _steps, scene, particles);
    }

    /// <summary>Finds the glass among the draws, with how far each is and where it lands on screen.</summary>
    private int CollectGlass(ReadOnlySpan<DrawItem> draws, List<PartDetail> details, in TransparentView view, WindReach wind)
    {
        int count = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            var material = _scene.Resources.Materials[draw.Material];
            if (!SceneDraws.Belongs(draw, material.Flags, ScenePass.Transparent))
            {
                continue;
            }

            if (count == _glass.Length)
            {
                Array.Resize(ref _glass, count * 2);
            }

            var (center, radius) = TransparentPlan.Bounds(draw, details, wind);
            var reach = new Vector3(radius);
            var rect = ScreenRect.OfBox(center - reach, center + reach, view.ViewProjection);
            float depth = TransparentPlan.Depth(center, view.Eye, view.Forward);
            bool readsScene = draw.Ghost is null && (material.Flags & MaterialFlags.NoSceneColorCopy) == 0 && Shaders.ReadsScene(material.Shader);
            _glass[count++] = new GlassItem(i, depth, rect, CanRefract: readsScene);
        }

        return count;
    }

    public void Dispose()
    {
        _list.Dispose();
        _gpu.Destroy(_environmentLayout);
    }
}
