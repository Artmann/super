using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Records <see cref="TransparentPass"/>'s plan through the GPU layer, as runs between the copies of the scene. Each
/// run is one list played into a pass over Hdr and read-only depth; between plays, each copy is drawn
/// through the layer by <see cref="MipDraws"/>, and the layer moves Hdr between them. Glass
/// and particles have different layouts, so each sets every group it reads whenever the kind of draw changes.
/// </summary>
internal sealed class TransparentRuns(GpuDevice gpu, SceneList list, ScenePipelines pipelines, ImageGroup environment)
    : IDisposable
{
    private readonly TransparentTargets _targets = new(gpu);

    // What the last glass bound, forgotten whenever particles draw between.
    private SceneDraws.Bound _drawn = new();

    private enum Binding
    {
        None,
        Particles,

        // Particles, with a pool's particles as the vertex buffer.
        Pool,
        Glass,
    }

    /// <summary>Records <paramref name="steps"/> in order, each run a pass over Hdr with depth attached read-only.</summary>
    public void Record(CommandList commands, (GBuffer Targets, BindGroupId Frame) into, List<TransparentStep> steps,
        in SceneGeometry glass, in ParticleDraws particles)
    {
        var frame = into.Frame;
        var run = BeginRun(commands, into.Targets);
        var bound = Binding.None;
        foreach (var step in steps)
        {
            if (step.Kind == TransparentStepKind.Copy)
            {
                EndRun(run);
                _targets.CopyScene(commands, into.Targets);
                run = BeginRun(commands, into.Targets);
                bound = Binding.None;
            }
            else if (step.Kind is TransparentStepKind.Particles or TransparentStepKind.Pool)
            {
                bound = DrawParticles(run.Commands, frame, step, particles, bound);
            }
            else
            {
                if (bound != Binding.Glass)
                {
                    BindGlass(run.Commands, frame);
                    bound = Binding.Glass;
                }

                DrawGlass(run, step, glass);
            }
        }

        EndRun(run);
    }

    // Draws the frame's particles or a pool's, binding particles first unless they are bound. A pool's particles are
    // a vertex buffer of their own, so the frame's particles after one bind theirs again.
    private static Binding DrawParticles(CommandList commands, BindGroupId frame, TransparentStep step, in ParticleDraws particles, Binding bound)
    {
        var wanted = step.Kind == TransparentStepKind.Pool ? Binding.Pool : Binding.Particles;
        if (bound != wanted && !(wanted == Binding.Pool && bound == Binding.Particles))
        {
            particles.Pass.Bind(commands, frame, particles.FrameIndex, particles.Camera, particles.Kept);
        }

        if (wanted == Binding.Pool)
        {
            var pool = particles.Pools.Draws[step.First];
            ParticlePass.DrawIndirect(commands, pool.Instances, pool.InstanceOffset, pool.Args, pool.ArgsOffset);
        }
        else
        {
            ParticlePass.Draw(commands, step.First, step.Count);
        }

        return wanted;
    }

    private SceneTarget BeginRun(CommandList commands, GBuffer targets)
    {
        var run = list.Begin(commands);
        TransparentTargets.Begin(run.Commands, targets);
        return run;
    }

    private static void EndRun(SceneTarget run) => run.Commands.EndPass();

    // Sets the groups glass reads, and forgets what the last glass bound, since particles may have drawn in between
    // with a layout of their own.
    private void BindGlass(CommandList commands, BindGroupId frame)
    {
        commands.SetBindGroup(0, frame);
        commands.SetBindGroup(2, environment.Id);
        _drawn = new SceneDraws.Bound();
    }

    private void DrawGlass(SceneTarget run, TransparentStep step, in SceneGeometry glass)
    {
        int index = step.First;
        var constants = SceneDraws.Constants(glass.Draws[index], cascade: 0, pipelines.Resources.Materials.SwayOf, glass.Details);
        constants.Tint.W = step.Refracts ? 1f : 0f;
        var copies = new SceneCopies(glass.Draws, MemoryMarshal.CreateReadOnlySpan(ref index, 1), glass.Meshes, glass.Instances);
        SceneDraws.Draw(run, pipelines, copies, constants, ref _drawn);
    }

    public void Dispose()
    {
        _targets.Dispose();
    }
}
