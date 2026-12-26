using Rendition.Gpu;
using System.Numerics;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Blends glass and particles over the lit image, furthest first, and the probe debug view's spheres over everything.
/// </summary>
internal sealed class BlendStage
{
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
    private ParticlePass.CameraConstants _particleCamera;
    private TransparentView _transparentView;
    private int _particleCount;

    public BlendStage(
        GpuDevice device, DescriptorKit kit, (FrameRing Ring, GpuTimer Timer, MeshStore Meshes) frame,
        (ResourceTable Resources, EnvironmentMap Environment, ReflectionProbes Probes) sources, FrameSwitches switches)
    {
        _kit = kit;
        (_ring, _timer, _meshes) = frame;
        _switches = switches;
        _particlePass = new ParticlePass(device, kit.FrameGroup, FrameRing.Count, kit.Mip, sources.Resources.Table);
        Glass = new TransparentPass(device, kit.FrameGroup, sources.Resources, (sources.Environment, sources.Probes), kit);
        _probeDebugPass = new ProbeDebugPass(device, kit.FrameGroup, kit.LightingGroup);
        Pools = new SimulatedParticles(device);
    }

    /// <summary>
    /// Sorts this frame's particles into their buffer and keeps the camera's axes, which
    /// turn each one to face the screen. The view matrix holds them in its columns.
    /// </summary>
    public void Upload(in FrameView view)
    {
        ref readonly var m = ref view.View;
        var right = new Vector3(m.M11, m.M21, m.M31);
        var up = new Vector3(m.M12, m.M22, m.M32);
        var forward = -new Vector3(m.M13, m.M23, m.M33);
        _particleCamera = new ParticlePass.CameraConstants
        {
            Right = new Vector4(right, 0f),
            Up = new Vector4(up, 0f),
            Forward = new Vector4(forward, 0f),
        };
        bool off = _switches.Off.HasFlag(RenderEffects.Particles);
        ReadOnlySpan<Particle> particles = off ? [] : view.Extras.Particles;

        // With particles off the pools get no draws, so they all let go.
        Pools.Upload(off ? [] : view.Extras.Simulated);
        _particleCount = _particlePass.Upload(_ring.Index, particles, view.CameraPosition, forward);
        _transparentView = TransparentView.From(view.View, view.Projection);
    }

    /// <summary>
    /// Steps and sorts the simulated pools, before any pass begins, as compute can't run inside one. On its own for a
    /// frame that blends nothing, such as the unlit debug view's, so the particles carry on while it shows.
    /// </summary>
    public void RecordPools(CommandList list) =>
        Pools.Record(list, _ring.Index, _transparentView, !_switches.Off.HasFlag(RenderEffects.ParticleCollision));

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
        Glass.Record(list, targets, new SceneGeometry(draws, _meshes.MeshSlots, _meshes.DetailSlots, lit.Instances),
            new TransparentFrame(frameSet, _transparentView, _switches.WindReach, _switches.Off),
            new ParticleDraws(_particlePass, _ring.Index, _particleCount, _particleCamera, LightingCuts.ForParticles(_switches.Off), Pools));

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
    /// Points glass and particles at the targets. They read depth while it's also attached for glass to test against,
    /// and particles are lit by the sun's shadow and the environment.
    /// </summary>
    public void WriteTargets(GBuffer targets, ViewId sunShadow, EnvironmentMap environment, ViewId planarReflection)
    {
        Glass.WriteTargets(targets.SceneColor.Id, (targets.Depth.Id, _kit.Nearest), targets.ReflectionSource.Id, planarReflection);
        Pools.SetScene(targets.Depth.Id, targets.Normal.Id);
        _particlePass.WriteTargets(
        [
            new GroupImage("depthTexture", targets.Depth.Id, _kit.Nearest, GroupImageUse.Depth),
            new GroupImage("shadowCompareTexture", sunShadow, _kit.Shadow),
            ("irradianceTexture", environment.Irradiance),
            ("reflectionTexture", environment.Reflections),
            ("backgroundTexture", environment.Background),
        ]);
    }

    /// <summary>Points glass at the reflection probes' cubes after their array grew.</summary>
    public void WriteProbes(ViewId cubes) => Glass.WriteProbes(cubes);

    public void Dispose()
    {
        Glass.Dispose();
        _probeDebugPass.Dispose();
        _particlePass.Dispose();
        Pools.Dispose();
    }
}
