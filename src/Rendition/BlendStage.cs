using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Blends glass and particles over the lit image, furthest first, and the probe debug view's spheres over everything.
/// </summary>
internal sealed class BlendStage
{
    private readonly GpuDevice _gpu;
    private readonly DescriptorKit _kit;
    private readonly FrameRing _ring;
    private readonly GpuTimer _timer;
    private readonly MeshStore _meshes;
    private readonly FrameSwitches _switches;
    internal TransparentPass Glass { get; }
    private readonly ParticlePass _particlePass;
    private readonly ProbeDebugPass _probeDebugPass;
    /// <summary>The simulated emitters' pools, stepped and sorted on the GPU each frame.</summary>
    internal SimulatedParticles Pools { get; }

    public BlendStage(
        GpuDevice device, DescriptorKit kit, (FrameRing Ring, GpuTimer Timer, MeshStore Meshes) frame,
        (ResourceTable Resources, EnvironmentMap Environment, ReflectionProbes Probes) sources, FrameSwitches switches)
    {
        (_gpu, _kit) = (device, kit);
        (_ring, _timer, _meshes) = frame;
        _switches = switches;
        _particlePass = new ParticlePass(device, kit.FrameGroup, FrameRing.Count, kit.Mip, sources.Resources.Table);
        Glass = new TransparentPass(device, kit.FrameGroup, sources.Resources, (sources.Environment, sources.Probes), kit);
        _probeDebugPass = new ProbeDebugPass(device, kit.FrameGroup, kit.LightingGroup);
        Pools = new SimulatedParticles(device);
        Window = MakeView();
    }

    /// <summary>What the window's view keeps for blending.</summary>
    public ViewBlend Window { get; }

    /// <summary>Makes what another view keeps for blending, which the view disposes of.</summary>
    public ViewBlend MakeView() => new(_gpu, _kit.Mip, _particlePass.MakeView());

    /// <summary>Takes this frame's simulated emitters, and the window's camera with the particles in its order.</summary>
    public void Upload(in FrameView view)
    {
        // With particles off the pools get no draws, so they all let go.
        Pools.Upload(_switches.Off.HasFlag(RenderEffects.Particles) ? [] : view.Extras.Simulated);
        Upload(Window, view, _switches.Off);
    }

    /// <summary>
    /// Takes the camera <paramref name="view"/> is seen by into <paramref name="blend"/>, with the frame's particles in
    /// its order, or none when <paramref name="off"/> leaves them out.
    /// </summary>
    public void Upload(ViewBlend blend, in FrameView view, RenderEffects off) =>
        blend.Upload(_ring.Index, off.HasFlag(RenderEffects.Particles) ? [] : view.Extras.Particles, (view.View, view.Projection, view.CameraPosition));

    /// <summary>
    /// Steps and sorts the simulated pools, before any pass begins, as compute can't run inside one. On its own for a
    /// frame that blends nothing, such as the unlit debug view's, so the particles carry on while it shows.
    /// </summary>
    public void RecordPools(CommandList list) =>
        Pools.Record(list, _ring.Index, Window.Seen, !_switches.Off.HasFlag(RenderEffects.ParticleCollision));

    /// <summary>
    /// Blends glass and particles over the lit image, furthest first, and the probe debug view's spheres over
    /// everything. Depth is read-only throughout: glass tests against it, and both read it to see what's behind them. Before them, the
    /// simulated pools step, running into the depth and normals the opaque passes drew when particle collision is on.
    /// </summary>
    public void Record(
        CommandList list, GBuffer targets, BindGroupId frameSet, ReadOnlySpan<DrawItem> draws,
        (InstanceBuffer Instances, LightProbes Probes, BindGroupId LightingGroup) lit)
    {
        RecordPools(list);
        RecordView(list, (targets, Window), frameSet, draws, (lit.Instances, _switches.Off));

        // With the probes off there are no spheres, and no atlases to read.
        var probes = lit.Probes;
        if (_switches.ProbeView && probes.InUse)
        {
            uint spheres = (uint)probes.Batch.Cascades.Layout(0).Total;
            if (probes.Batch.Grid is { } grid)
            {
                var (x, y, z) = ProbeGrid.Counts(grid);
                spheres += (uint)(x * y * z);
            }

            _probeDebugPass.Record(list, targets, frameSet, lit.LightingGroup, spheres);
        }

        _timer.Mark(list);
    }

    /// <summary>
    /// Blends glass and particles over a picture camera's lit image, as <see cref="Record"/> does over the window's. The
    /// simulated pools step later in the frame, against the window's depth, so a picture draws them as the last frame
    /// left them, sorted for the window's camera.
    /// </summary>
    public void RecordPicture(
        CommandList list, (GBuffer Targets, ViewBlend Blend) view, BindGroupId frameSet, ReadOnlySpan<DrawItem> draws,
        (InstanceBuffer Instances, RenderEffects Off) with) => RecordView(list, view, frameSet, draws, with);

    private void RecordView(
        CommandList list, (GBuffer Targets, ViewBlend Blend) view, BindGroupId frameSet, ReadOnlySpan<DrawItem> draws,
        (InstanceBuffer Instances, RenderEffects Off) with) =>
        Glass.Record(list, view, new SceneGeometry(draws, _meshes.MeshSlots, _meshes.DetailSlots, with.Instances),
            new TransparentFrame(frameSet, view.Blend.Seen, _switches.WindReach, with.Off),
            new ParticleDraws(_particlePass, _ring.Index, LightingCuts.ForParticles(with.Off), with.Off.HasFlag(RenderEffects.Particles) ? null : Pools));

    /// <summary>
    /// Points the window's glass and particles, and the simulated pools, at its targets. See
    /// <see cref="WriteTargets(ViewBlend, GBuffer, ViewId, EnvironmentMap, ViewId)"/>.
    /// </summary>
    public void WriteTargets(GBuffer targets, ViewId sunShadow, EnvironmentMap environment, ViewId planarReflection)
    {
        Pools.SetScene(targets.Depth.Id, targets.Normal.Id);
        WriteTargets(Window, targets, sunShadow, environment, planarReflection);
    }

    /// <summary>
    /// Points a view's glass and particles at its targets. They read depth while it's also attached for glass to test against,
    /// and particles are lit by the sun's shadow and the environment.
    /// </summary>
    public void WriteTargets(ViewBlend blend, GBuffer targets, ViewId sunShadow, EnvironmentMap environment, ViewId planarReflection)
    {
        Glass.WriteTargets(blend, targets, planarReflection);
        _particlePass.WriteTargets(blend.Particles,
        [
            new GroupImage("depthTexture", targets.Depth.Id, _kit.Nearest, GroupImageUse.Depth),
            new GroupImage("shadowCompareTexture", sunShadow, _kit.Shadow),
            ("irradianceTexture", environment.Irradiance),
            ("reflectionTexture", environment.Reflections),
            ("backgroundTexture", environment.Background),
        ]);
    }

    public void Dispose()
    {
        Window.Dispose();
        Glass.Dispose();
        _probeDebugPass.Dispose();
        _particlePass.Dispose();
        Pools.Dispose();
    }
}
