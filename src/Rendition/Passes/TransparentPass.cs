using System.Numerics;
using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>Where glass is seen from: to sort it, and to tell where on screen it lands.</summary>
/// <summary>What the transparent pass needs of the frame: its descriptor set, the view, and how far the wind reaches.</summary>
internal readonly record struct TransparentFrame(DescriptorSet FrameSet, TransparentView View, WindReach Wind);

/// <summary>The frame's particles: the pass that holds them sorted, the frame's slot, how many there are and the camera.</summary>
internal readonly record struct ParticleDraws(ParticlePass Pass, int FrameIndex, int Count, ParticlePass.CameraConstants Camera);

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
internal sealed unsafe class TransparentPass : IDisposable
{
    // What glass reads in its group 2, one to a binding from 0, as transparent.frag names them.
    private static readonly string[] EnvironmentNames =
        ["reflectionTexture", "irradianceTexture", "sceneColor", "sceneDepth", "probeTexture", "backgroundTexture"];

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly ResourceTable _resources;
    private readonly GroupLayoutId _environmentLayout;
    private readonly ImageGroup _environment;

    // The images of the group, kept so a change to some makes it again with the rest.
    private readonly GroupImage[] _images = new GroupImage[EnvironmentNames.Length];
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];
    private readonly List<TransparentStep> _steps = [];
    private readonly TransparentRuns _runs;
    private GlassItem[] _glass = new GlassItem[64];

    public TransparentPass(
        (VulkanContext Context, VulkanGpu Gpu) device,
        DescriptorSetLayout frameSetLayout,
        ResourceTable resources,
        (EnvironmentMap Environment, ReflectionProbes Probes) sky,
        DescriptorKit kit)
    {
        var context = device.Context;
        _context = context;
        _gpu = device.Gpu;
        _resources = resources;

        // The studio's reflections and light, the copy of the scene, depth, the reflection probes and the background.
        _environmentLayout = _gpu.CreateGroupLayout(KitEntries.Textures(EnvironmentNames));
        _environment = new ImageGroup(_gpu, kit.Mip);
        _images[0] = (EnvironmentNames[0], sky.Environment.Reflections);
        _images[1] = (EnvironmentNames[1], sky.Environment.Irradiance);
        _images[4] = (EnvironmentNames[4], sky.Probes.Cubes.View);
        _images[5] = (EnvironmentNames[5], sky.Environment.Background);

        _list = new SceneList(device, resources, [frameSetLayout, resources.Layout, _gpu.Bridge.SetLayoutOf(_environmentLayout)], SceneDraws.PushRange);

        var description = new PipelineDescription
        {
            VertexShader = "gbuffer.vert",
            FragmentShader = "transparent.frag",
            Layout = _list.Layout,
            ColorFormats = [GBuffer.HdrFormat],
            DepthFormat = GBuffer.DepthFormat,
            VertexBindings = SceneDraws.VertexBindings,
            VertexAttributes = SceneDraws.VertexAttributes,
            Transparent = true,
        };
        var culled = PipelineFactory.Create(context, description);
        description.TwoSided = true;
        _pipelines.Add(_list.Adopt(culled, PipelineFactory.Create(context, description)));
        _runs = new TransparentRuns((device.Gpu, context), _list, new ScenePipelines(_pipelines, resources), _environment);
    }

    /// <summary>
    /// Points glass at the copy of the scene, read through <paramref name="sceneColor"/>'s mips, and at depth, which it
    /// reads nearest while depth is also attached for testing. Call again after a resize, while the GPU is idle.
    /// </summary>
    public void WriteTargets(ViewId sceneColor, (ViewId View, SamplerId Nearest) depth)
    {
        _images[2] = (EnvironmentNames[2], sceneColor);
        _images[3] = new GroupImage(EnvironmentNames[3], depth.View, depth.Nearest, GroupImageUse.Depth);
        _environment.Make(_environmentLayout, _images);
    }

    /// <summary>
    /// Points glass at the reflection probes' cubes. Call again when the array grows, while the GPU is idle, after
    /// <see cref="WriteTargets"/> has been called once.
    /// </summary>
    public void WriteProbes(ViewId cubes)
    {
        _images[4] = (EnvironmentNames[4], cubes);
        _environment.Make(_environmentLayout, _images);
    }

    /// <summary>
    /// Draws glass and particles in one order, furthest first. Hdr must be a colour
    /// attachment and depth read-only, as it stays throughout.
    /// </summary>
    public void Record(
        CommandBuffer cmd, GBuffer targets, in SceneGeometry scene, in TransparentFrame frame, in ParticleDraws particles)
    {
        var frameSet = frame.FrameSet;
        int glassCount = CollectGlass(scene.Draws, scene.Details, frame.View, frame.Wind);
        var sorted = particles.Pass.Sorted[..particles.Count];
        TransparentPlan.Build(_glass.AsSpan(0, glassCount), sorted, frame.View, _steps);
        if (_steps.Count == 0)
        {
            return;
        }

        // Glass binds the scene copy even when none of it bends, as with ghosts, so the copy
        // needs a readable layout on frames that don't make one. Its contents go unread.
        if (glassCount > 0 && !_steps.Exists(step => step.Kind == TransparentStepKind.Copy))
        {
            _context.Api.Transition(cmd, new ImageTransition(targets.SceneColor.Image, ImageAspectFlags.ColorBit,
                ImageLayout.Undefined, ImageLayout.ShaderReadOnlyOptimal) { MipCount = targets.SceneColor.Mips },
                (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.None),
                (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
        }

        _runs.Record(cmd, (targets, frameSet), _steps, scene, particles);
    }

    /// <summary>Finds the glass among the draws, with how far each is and where it lands on screen.</summary>
    private int CollectGlass(ReadOnlySpan<DrawItem> draws, List<PartDetail> details, in TransparentView view, WindReach wind)
    {
        int count = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            if (!SceneDraws.Belongs(draw, _resources.Materials[draw.Material].Flags, ScenePass.Transparent))
            {
                continue;
            }

            if (count == _glass.Length)
            {
                Array.Resize(ref _glass, count * 2);
            }

            var (center, radius) = Bounds(draw, details, wind);
            var reach = new Vector3(radius);
            var rect = ScreenRect.OfBox(center - reach, center + reach, view.ViewProjection);
            float depth = TransparentPlan.Depth(center, view.Eye, view.Forward);
            _glass[count++] = new GlassItem(i, depth, rect, CanRefract: draw.Ghost is null);
        }

        return count;
    }

    /// <summary>
    /// The middle and radius of a draw in the world, from its part's bounds. A draw without
    /// any is taken as its origin, and as covering the whole screen. A draw that sways in <paramref name="wind"/> grows
    /// by as far as it can sway.
    /// </summary>
    internal static (Vector3 Center, float Radius) Bounds(in DrawItem draw, List<PartDetail> details, WindReach wind = default)
    {
        ref readonly var transform = ref draw.Transform;
        if (draw.Detail.Index == 0)
        {
            return (transform.Translation, float.PositiveInfinity);
        }

        var detail = details[draw.Detail.Index];
        float scale = MathF.Sqrt(MathF.Max(
            new Vector3(transform.M11, transform.M12, transform.M13).LengthSquared(),
            MathF.Max(
                new Vector3(transform.M21, transform.M22, transform.M23).LengthSquared(),
                new Vector3(transform.M31, transform.M32, transform.M33).LengthSquared())));
        return (Vector3.Transform(detail.Center, transform),
            (detail.Radius + MathF.Abs(draw.Swim.Amplitude)) * scale + wind.Pad(draw.Material));
    }

    public void Dispose()
    {
        _runs.Dispose();
        _list.Dispose();
        _environment.Dispose();
        _gpu.Destroy(_environmentLayout);
    }
}
