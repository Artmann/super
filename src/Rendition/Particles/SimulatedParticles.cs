using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// One pool as drawn this frame: its slots, and where its particles and its indirect draw's arguments sit, the
/// particles furthest first from <see cref="InstanceOffset"/> in <see cref="Instances"/>.
/// </summary>
internal readonly record struct PoolDraw(PoolRange Range, BufferId Instances, BufferId Args, int ArgsOffset, Vector3 Center, bool OverGlass)
{
    /// <summary>Where the pool's first particle sits in <see cref="Instances"/>, in bytes.</summary>
    public int InstanceOffset => Range.First * Marshal.SizeOf<Particle>();
}

/// <summary>
/// The simulated emitters' pools on the GPU. <see cref="Upload"/> takes the frame's draws and works out each pool's
/// steps; <see cref="Record"/> steps the pools in <c>particle_step.comp</c>, gathers each pool's live particles with
/// their depths in <c>particle_gather.comp</c>, sorts them furthest first in <c>particle_sort.comp</c> and writes them
/// as instances in <c>particle_write.comp</c>, with an indirect draw's arguments for each pool.
/// </summary>
internal sealed class SimulatedParticles : IDisposable
{
    private const int GroupSize = 64;
    private const int StateSize = 64;
    private const int KeySize = 16;
    private const int ArgsSize = 16;
    private const int EventSize = 16;

    // The step dispatch that settles the pools started by events, POOL_SETTLE in particle_step.comp.
    private const int Settle = -1;
    private static readonly int ParticleBytes = Marshal.SizeOf<Particle>();

    private readonly GpuDevice _gpu;
    private readonly ParticlePools _pools;
    private readonly SimulatedJobs _jobs = new();
    private readonly (ComputePass Step, ComputePass Gather, ComputePass Sort, ComputePass Write) _passes;
    private readonly SlotBuffers _slots;
    private readonly Groups?[] _groups = new Groups?[FrameRing.Count];
    private readonly (BufferId Keys, BufferId Events) _scratch;
    private readonly List<PoolDraw> _draws = [];

    /// <summary>Pools for at most <paramref name="capacity"/> particles in all.</summary>
    public SimulatedParticles(GpuDevice gpu, int capacity = Particle.MaxSimulated)
    {
        _gpu = gpu;
        _pools = new ParticlePools(capacity);
        _passes = (
            new ComputePass(gpu, "particle_step.comp"),
            new ComputePass(gpu, "particle_gather.comp"),
            new ComputePass(gpu, "particle_sort.comp"),
            new ComputePass(gpu, "particle_write.comp"));
        States = gpu.CreateBuffer(new BufferDescription((long)capacity * StateSize, BufferUsage.Storage | BufferUsage.CopySource));
        _scratch = (
            gpu.CreateBuffer(new BufferDescription(2L * capacity * KeySize, BufferUsage.Storage)),
            gpu.CreateBuffer(new BufferDescription((long)capacity * EventSize, BufferUsage.Storage | BufferUsage.CopyDestination)));
        Instances = gpu.CreateBuffer(new BufferDescription((long)capacity * ParticleBytes, BufferUsage.Vertex | BufferUsage.Storage | BufferUsage.CopySource));
        _slots = new SlotBuffers(gpu);
    }

    /// <summary>Every slot's state, 64 bytes each, as <c>ParticleState</c> in <c>particle_ops.glsl</c> lays it out.</summary>
    public BufferId States { get; }

    /// <summary>The particles the pools draw, each pool's from its first slot on.</summary>
    public BufferId Instances { get; }

    /// <summary>What each pool drawn this frame steps through, as the last <see cref="Upload"/> worked it out.</summary>
    public ReadOnlySpan<PoolWork> Work => _pools.Work;

    /// <summary>The pools drawn by the last <see cref="Record"/>.</summary>
    public ReadOnlySpan<PoolDraw> Draws => CollectionsMarshal.AsSpan(_draws);

    /// <summary>Takes this frame's draws: the same key as last frame is the same pool, a key not drawn lets its pool go.</summary>
    public void Upload(ReadOnlySpan<SimulatedParticleDraw> draws)
    {
        _pools.BeginFrame();
        foreach (var draw in draws)
        {
            _pools.Draw(draw);
        }

        _pools.EndFrame();
        _jobs.Pack(_pools.Work);
    }

    /// <summary>
    /// Records the frame's steps and draws into frame slot <paramref name="slot"/>, with the particles sorted along
    /// <paramref name="forward"/> from <paramref name="eye"/>.
    /// </summary>
    public void Record(CommandList list, int slot, Vector3 eye, Vector3 forward)
    {
        _draws.Clear();
        var jobs = _jobs.Jobs;
        if (jobs.IsEmpty)
        {
            return;
        }

        var groups = GroupsFor(slot);
        var (slots, keys) = _jobs.Most;
        var parameters = new PoolParameters { Eye = new Vector4(eye, 0f), Forward = new Vector4(forward, 0f) };
        Span<byte> constants = stackalloc byte[Marshal.SizeOf<PoolParameters>()];
        Step(list, groups.Step, parameters, constants, (slots, jobs.Length));
        Dispatch(list, _passes.Gather, groups.Gather, parameters.Into(constants, 0, 0), (keys, jobs.Length));
        Dispatch(list, _passes.Gather, groups.Gather, parameters.Into(constants, 1, 0), (slots, jobs.Length));
        for (int size = 2; size <= keys; size *= 2)
        {
            for (int distance = size / 2; distance > 0; distance /= 2)
            {
                Dispatch(list, _passes.Sort, groups.Sort, parameters.Into(constants, size, distance), (keys, jobs.Length));
            }
        }

        Dispatch(list, _passes.Write, groups.Write, [], (keys, jobs.Length));
        var work = _pools.Work;
        for (int i = 0; i < work.Length; i++)
        {
            var overGlass = ((int)jobs[i].SpriteIds.Z & Particle.OverGlass) != 0;
            _draws.Add(new PoolDraw(work[i].Range, Instances, groups.Binds.Args, i * ArgsSize, work[i].Transform.Translation, overGlass));
        }
    }

    // Steps the pools a generation at a time, so a pool started by another's events steps once they are all in. A pool
    // that starts again has no events from before: its count and cursor are cleared first. A last dispatch moves the
    // started pools' cursors on and empties their events for the next frame.
    private void Step(CommandList list, ImageGroup group, PoolParameters parameters, Span<byte> constants, (int Threads, int Jobs) size)
    {
        foreach (var work in _pools.Work)
        {
            if (work.Reset && work.Family.PerEvent > 0)
            {
                list.ClearBuffer(_scratch.Events, work.Range.First * EventSize, EventSize);
            }
        }

        for (int generation = 0; generation < _jobs.Generations; generation++)
        {
            Dispatch(list, _passes.Step, group, parameters.Into(constants, generation, 0), size);
        }

        if (_jobs.Generations > 1)
        {
            Dispatch(list, _passes.Step, group, parameters.Into(constants, Settle, 0), size);
        }
    }

    // One dispatch with a thread for each of the threads of every job, a row of workgroups to a job.
    private static void Dispatch(CommandList list, ComputePass pass, ImageGroup group, ReadOnlySpan<byte> constants, (int Threads, int Jobs) size) =>
        pass.Record(list, [group.Id], constants, ((size.Threads + GroupSize - 1) / GroupSize, size.Jobs, 1));

    // Writes the slot's buffers and remakes the slot's groups when a buffer they bind has changed. The slot's last
    // frame is done on the GPU by the time this one records.
    private Groups GroupsFor(int slot)
    {
        var binds = _slots.Write(slot, _jobs);
        if (_groups[slot] is { } kept && kept.Binds == binds)
        {
            return kept;
        }

        _groups[slot]?.Dispose();
        var (states, ops, tables, jobs) = (("states", States), ("particleOps", binds.Ops), ("particleTables", binds.Tables), ("jobs", binds.Jobs));
        var (args, keys) = (("args", binds.Args), ("keys", _scratch.Keys));
        var groups = new Groups(binds, new ImageGroup(_gpu, default), new ImageGroup(_gpu, default), new ImageGroup(_gpu, default), new ImageGroup(_gpu, default));
        groups.Step.Make(_passes.Step.Pipeline, 0, [], [states, ops, tables, jobs, ("steps", binds.Steps), ("events", _scratch.Events)]);
        groups.Gather.Make(_passes.Gather.Pipeline, 0, [], [states, ops, tables, jobs, args, keys]);
        groups.Sort.Make(_passes.Sort.Pipeline, 0, [], [ops, tables, jobs, keys]);
        groups.Write.Make(_passes.Write.Pipeline, 0, [], [states, ops, tables, jobs, keys, ("instances", Instances)]);
        _groups[slot] = groups;
        return groups;
    }

    public void Dispose()
    {
        foreach (var groups in _groups)
        {
            groups?.Dispose();
        }

        _passes.Step.Dispose();
        _passes.Gather.Dispose();
        _passes.Sort.Dispose();
        _passes.Write.Dispose();
        _slots.Dispose();
        _gpu.Destroy(States);
        _gpu.Destroy(_scratch.Keys);
        _gpu.Destroy(_scratch.Events);
        _gpu.Destroy(Instances);
    }

    // The buffers each frame slot writes the frame's jobs, steps, ops, tables and draw arguments into.
    private sealed class SlotBuffers(GpuDevice gpu) : IDisposable
    {
        private readonly FrameBuffers _jobs = new(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
        private readonly FrameBuffers _steps = new(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
        private readonly FrameBuffers _ops = new(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
        private readonly FrameBuffers _tables = new(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
        private readonly BufferId[] _args = new BufferId[FrameRing.Count];
        private readonly int[] _argsJobs = new int[FrameRing.Count];

        // Writes the packed jobs into the slot, growing what they no longer fit in, and says which buffers hold them.
        public Binds Write(int slot, SimulatedJobs jobs)
        {
            WriteGrowing(_jobs, slot, jobs.Jobs);
            WriteGrowing(_steps, slot, jobs.Steps);
            WriteGrowing(_ops, slot, jobs.Ops);
            WriteGrowing(_tables, slot, jobs.Tables);
            int jobCount = jobs.Jobs.Length;
            if (_argsJobs[slot] < jobCount)
            {
                if (_args[slot].Value != 0)
                {
                    gpu.Destroy(_args[slot]);
                }

                _argsJobs[slot] = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(jobCount, 16));
                _args[slot] = gpu.CreateBuffer(new BufferDescription(
                    (long)_argsJobs[slot] * ArgsSize, BufferUsage.Indirect | BufferUsage.Storage | BufferUsage.CopySource));
            }

            return new Binds(_jobs[slot], _steps[slot], _ops[slot], _tables[slot], _args[slot]);
        }

        private static void WriteGrowing<T>(FrameBuffers buffers, int slot, ReadOnlySpan<T> items) where T : unmanaged
        {
            long bytes = (long)items.Length * Marshal.SizeOf<T>();
            if (buffers.Size(slot) < bytes)
            {
                buffers.Grow(slot, (long)BitOperations.RoundUpToPowerOf2((ulong)bytes));
            }

            buffers.Write(slot, items);
        }

        public void Dispose()
        {
            foreach (var args in _args)
            {
                if (args.Value != 0)
                {
                    gpu.Destroy(args);
                }
            }

            _jobs.Dispose();
            _steps.Dispose();
            _ops.Dispose();
            _tables.Dispose();
        }
    }

    // PoolParameters in particle_pool.glsl.
    [StructLayout(LayoutKind.Sequential)]
    private struct PoolParameters
    {
        public int X, Y, Z, W;
        public Vector4 Eye;
        public Vector4 Forward;

        // These parameters with value's x and y set, written into bytes as a dispatch takes them.
        public readonly ReadOnlySpan<byte> Into(Span<byte> bytes, int x, int y)
        {
            var copy = this with { X = x, Y = y };
            MemoryMarshal.Write(bytes, in copy);
            return bytes;
        }
    }

    // The buffers of one slot's groups that can change from frame to frame.
    private readonly record struct Binds(BufferId Jobs, BufferId Steps, BufferId Ops, BufferId Tables, BufferId Args);

    // One slot's groups, and what they bind.
    private sealed record Groups(Binds Binds, ImageGroup Step, ImageGroup Gather, ImageGroup Sort, ImageGroup Write) : IDisposable
    {
        public void Dispose()
        {
            Step.Dispose();
            Gather.Dispose();
            Sort.Dispose();
            Write.Dispose();
        }
    }
}
