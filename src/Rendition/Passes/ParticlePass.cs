using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Blends soft puffs over the lit image, in turn with glass. Each particle is a square
/// facing the camera, drawn from one instance of a vertex buffer, back to front. Depth
/// isn't tested: the fragment shader reads the depth buffer itself, so a puff thins out
/// as it nears a surface instead of being cut off by it. <see cref="TransparentPass"/>
/// begins the rendering and draws runs of particles between panes of glass.
/// </summary>
internal sealed unsafe class ParticlePass : IDisposable
{
    public const int MaxParticles = Particle.MaxPerFrame;

    // Depth, the shadow map with comparison, the sky's light, the sky itself and the background without the sun, one to a
    // binding from 0, as particle.vert and particle.frag name them.
    private static readonly string[] ImageNames =
        ["depthTexture", "shadowCompareTexture", "irradianceTexture", "reflectionTexture", "backgroundTexture"];

    private readonly GpuDevice _gpu;
    private readonly GroupLayoutId _groupLayout;

    // A pipeline for each mix of the lighting's parts; see Bind.
    private readonly PartPipelines<LightingParts, PipelineId> _pipelines;
    private readonly IMaterialTable? _textures;
    private readonly SamplerId _sampler;
    private readonly int _framesInFlight;

    /// <summary>Must match the Camera block in particle.vert and particle.frag.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CameraConstants
    {
        public Vector4 Right;
        public Vector4 Up;
        public Vector4 Forward;
    }

    public ParticlePass(GpuDevice gpu, GroupLayoutId frame, int framesInFlight, SamplerId sampler, IMaterialTable? textures)
    {
        _gpu = gpu;
        _textures = textures;
        (_framesInFlight, _sampler) = (framesInFlight, sampler);

        _groupLayout = _gpu.CreateGroupLayout(
            [.. ImageNames.Select((name, binding) => new GroupEntry(name, binding, ResourceKind.ImageWithSampler, ShaderStages.Vertex | ShaderStages.Fragment))]);
        GroupLayoutId[] groups = textures is null ? [frame, _groupLayout] : [frame, _groupLayout, textures.Group.Layout];
        _pipelines = new(kept => CreatePipeline(_gpu, groups, LightingCuts.Constants(kept)), _gpu.Destroy);
    }

    /// <summary>Makes what the pass keeps for one view, which the view disposes of.</summary>
    public ParticleView MakeView() => new(_gpu, _framesInFlight, _sampler);

    // Each particle is one instance of the vertex buffer, blended over the lit picture. Depth is attached, for glass,
    // but never tested: the fragment shader fades a puff near surfaces itself. The overrides are its parts of the lighting's.
    private static PipelineId CreatePipeline(GpuDevice gpu, GroupLayoutId[] groups, ReadOnlySpan<uint> overrides)
    {
        VertexAttribute[] attributes =
        [
            // Position and size sit together, so they arrive as one vec4.
            new(0, VertexFormat.Float32x4, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Position))),
            new(1, VertexFormat.Float32x4, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Color))),
            new(2, VertexFormat.Float32x3, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Rotation))),
            new(3, VertexFormat.Float32x4, (int)Marshal.OffsetOf<Particle>(nameof(Particle.SpriteUv))),
            new(4, VertexFormat.Sint32x3, (int)Marshal.OffsetOf<Particle>(nameof(Particle.SpriteIndex))),
            new(5, VertexFormat.Float32x3, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Stretch))),
            new(6, VertexFormat.Float32x4, (int)Marshal.OffsetOf<Particle>(nameof(Particle.Facing))),
        ];
        return gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = gpu.CreateShader("particle.vert"),
            FragmentShader = gpu.CreateShader("particle.frag"),
            Overrides = overrides,
            Targets = [new ColorTargetState(GBuffer.HdrFormat, BlendState.Premultiplied)],
            Vertices = [new VertexLayout(sizeof(Particle), PerInstance: true, attributes)],
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Always, Write: false),
            Cull = CullMode.Back,
            Groups = groups,
        });
    }

    /// <summary>
    /// Points a view at its depth buffer, read while glass tests against it, the shadow map and the sky, in
    /// <see cref="ImageNames"/>' order. Images without a sampler of their own are read through the pass's. Call again
    /// after a resize, while the GPU is idle.
    /// </summary>
    public void WriteTargets(ParticleView view, ReadOnlySpan<GroupImage> images) => view.Group.Make(_groupLayout, images);

    /// <summary>
    /// Readies drawing particles inside a render pass another list began, with the frame's set as group 0. It sets
    /// every group the particles read, since what was drawn before may have used another layout. The pipeline is the one
    /// built with <paramref name="kept"/> of the lighting's parts.
    /// </summary>
    public void Bind(CommandList commands, BindGroupId frame, int frameIndex, ParticleView view, LightingParts kept)
    {
        commands.SetPipeline(_pipelines.For(kept));
        commands.SetBindGroup(0, frame);
        commands.SetBindGroup(1, view.Group.Id);
        if (_textures is not null)
        {
            commands.SetBindGroup(2, _textures.Group.Group);
        }

        commands.SetConstants(MemoryMarshal.AsBytes(new ReadOnlySpan<CameraConstants>(in view.Camera)));
        commands.SetVertexBuffer(0, view.Vertices(frameIndex), 0);
    }

    /// <summary>Draws <paramref name="count"/> particles of the sorted list from <paramref name="first"/>, after <see cref="Bind"/>.</summary>
    public static void Draw(CommandList commands, int first, int count) => commands.Draw(6, count, 0, first);

    /// <summary>
    /// Draws a simulated pool's particles, after <see cref="Bind"/>: the instances from <paramref name="instanceOffset"/>
    /// in <paramref name="instances"/>, as many as the arguments at <paramref name="argsOffset"/> in <paramref name="args"/> say.
    /// </summary>
    public static void DrawIndirect(CommandList commands, BufferId instances, int instanceOffset, BufferId args, int argsOffset)
    {
        commands.SetVertexBuffer(0, instances, instanceOffset);
        commands.DrawIndirect(args, argsOffset);
    }

    public void Dispose()
    {
        _pipelines.Dispose();
        _gpu.Destroy(_groupLayout);
    }
}
