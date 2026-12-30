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
    private const int StateSize = 64;
    private const int KeySize = 16;
    private const int ArgsSize = 16;
    private const int EventSize = 16;

    // The keys a workgroup of particle_sort.comp sorts in shared memory, SORT_BLOCK there.
    private const int SortBlock = 1024;

    // The step dispatch that settles the pools started by events, POOL_SETTLE in particle_step.comp.
    private const int Settle = -1;

    private readonly GpuDevice _gpu;
    private readonly ParticlePools _pools;
    private readonly SimulatedJobs _jobs = new();
    private readonly (ComputePass Step, ComputePass Gather, ComputePass Sort, ComputePass Write) _passes;
    private readonly SlotBuffers _slots;
    private readonly Groups?[] _groups = new Groups?[FrameRing.Count];
    private readonly PoolBuffers _buffers;
    // What the last Record drew, and whether a frame has been recorded since the last Upload.
    private (List<PoolDraw> Draws, bool Recorded) _last = ([], false);

    /// <summary>Pools for at most <paramref name="capacity"/> particles in all.</summary>
    public SimulatedParticles(GpuDevice gpu, int capacity = Particle.MaxSimulated)
    {
        _gpu = gpu;
        _buffers = new PoolBuffers(gpu, capacity);
        _pools = new ParticlePools(capacity);
        _passes = (
            new ComputePass(gpu, "particle_step.comp"),
            new ComputePass(gpu, "particle_gather.comp"),
            new ComputePass(gpu, "particle_sort.comp"),
            new ComputePass(gpu, "particle_write.comp"));
        _slots = new SlotBuffers(gpu);
        Models = new PoolModels(gpu, capacity);
    }

    /// <summary>Every slot's state, 64 bytes each, as <c>ParticleState</c> in <c>particle_ops.glsl</c> lays it out. Made by the first <see cref="Record"/> with a pool.</summary>
    public BufferId States => _buffers.States;

    /// <summary>The particles the pools draw, each pool's from its first slot on. Made with <see cref="States"/>.</summary>
    public BufferId Instances => _buffers.Instances;

    /// <summary>The placings the pools drawn as models write, and the parts the last <see cref="Record"/> drew them as.</summary>
    public PoolModels Models { get; }

    /// <summary>What each pool drawn this frame steps through, as the last <see cref="Upload"/> worked it out.</summary>
    public ReadOnlySpan<PoolWork> Work => _pools.Work;

    /// <summary>The pools drawn by the last <see cref="Record"/>, or none once a frame has gone by without one.</summary>
    public ReadOnlySpan<PoolDraw> Draws => CollectionsMarshal.AsSpan(_last.Draws);

    /// <summary>Takes this frame's draws: the same key as last frame is the same pool, a key not drawn lets its pool go.</summary>
    public void Upload(ReadOnlySpan<SimulatedParticleDraw> draws)
    {
        if (!_last.Recorded)
        {
            // The last frame recorded no pools, as under the trace debug view. What it left is stale, and a picture drawn
            // before the next Record would read arguments that Record may then free.
            _last.Draws.Clear();
        }

        _last.Recorded = false;
        _pools.BeginFrame();
        foreach (var draw in draws)
        {
            _pools.Draw(draw);
        }

        _pools.EndFrame();
        _jobs.Pack(_pools.Work);
    }

    /// <summary>
    /// Takes the depth and normals the scene drew this frame, which particles that collide run into: a depth image and an
    /// image whose first two channels hold each pixel's world normal, folded octahedrally.
    /// </summary>
    public void SetScene(ViewId depth, ViewId normal) => _slots.Scene = (depth, normal);

    /// <summary>
    /// Records the frame's steps and draws into frame slot <paramref name="slot"/>, with the particles sorted along the
    /// view's forward from its eye. Particles that collide run into the scene seen through the view when
    /// <paramref name="collide"/> is on, and fly on through it when it is off.
    /// </summary>
    public void Record(CommandList list, int slot, TransparentView view, bool collide)
    {
        _last.Draws.Clear();
        _last.Recorded = true;
        var jobs = _jobs.Jobs;
        Models.Take(_pools.Work, jobs);
        if (jobs.IsEmpty)
        {
            return;
        }

        _buffers.Make();
        var groups = GroupsFor(slot, view.ViewProjection, collide, Models.BufferFor(jobs));
        var (slots, keys) = _jobs.Most;
        var parameters = new PoolParameters { Eye = new Vector4(view.Eye, 0f), Forward = new Vector4(view.Forward, 0f) };
        Span<byte> constants = stackalloc byte[Marshal.SizeOf<PoolParameters>()];
        Step(list, groups.Step, parameters, constants, (slots, jobs.Length));
        _passes.Gather.RecordRows(list, groups.Gather.Id, parameters.Into(constants, 0, 0), (keys, jobs.Length));
        _passes.Gather.RecordRows(list, groups.Gather.Id, parameters.Into(constants, 1, 0), (slots, jobs.Length));
        BitonicSort.Record(list, (_passes.Sort, groups.Sort.Id), parameters, constants, (keys, jobs.Length));
        _passes.Write.RecordRows(list, groups.Write.Id, [], (keys, jobs.Length));
        var work = _pools.Work;
        for (int i = 0; i < work.Length; i++)
        {
            if (PoolModels.Draws(jobs[i]))
            {
                continue;
            }

            var overGlass = ((int)jobs[i].SpriteIds.Z & Particle.OverGlass) != 0;
            _last.Draws.Add(new PoolDraw(work[i].Range, Instances, groups.Binds.Args, i * ArgsSize, work[i].Transform.Translation, overGlass));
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
                list.ClearBuffer(_buffers.Events, work.Range.First * EventSize, EventSize);
            }
        }

        for (int generation = 0; generation < _jobs.Generations; generation++)
        {
            _passes.Step.RecordRows(list, group.Id, parameters.Into(constants, generation, 0), size);
        }

        if (_jobs.Generations > 1)
        {
            _passes.Step.RecordRows(list, group.Id, parameters.Into(constants, Settle, 0), size);
        }
    }

    // One dispatch with a thread for each of the threads of every job, a row of workgroups to a job.
    // Writes the slot's buffers and remakes the slot's groups when a buffer they bind has changed. The slot's last
    // frame is done on the GPU by the time this one records.
    private Groups GroupsFor(int slot, Matrix4x4 viewProjection, bool collide, BufferId placings)
    {
        var binds = _slots.Write(slot, _jobs, viewProjection, collide);
        if (_groups[slot] is { } kept && kept.Binds == binds && kept.Placings == placings)
        {
            return kept;
        }

        _groups[slot]?.Dispose();
        var (states, ops, tables, jobs) = (("states", States), ("particleOps", binds.Ops), ("particleTables", binds.Tables), ("jobs", binds.Jobs));
        var (args, keys) = (("args", binds.Args), ("keys", _buffers.Keys));
        var groups = new Groups(binds, placings, new ImageGroup(_gpu, _slots.Sampler), new ImageGroup(_gpu, default), new ImageGroup(_gpu, default), new ImageGroup(_gpu, default));
        groups.Step.Make(_passes.Step.Pipeline, 0, [("sceneDepthTexture", binds.Depth), ("sceneNormalTexture", binds.Normal)],
            [states, ops, tables, jobs, ("steps", binds.Steps), ("events", _buffers.Events), ("scene", binds.Scene)]);
        groups.Gather.Make(_passes.Gather.Pipeline, 0, [], [states, ops, tables, jobs, args, keys]);
        groups.Sort.Make(_passes.Sort.Pipeline, 0, [], [ops, tables, jobs, keys]);
        groups.Write.Make(_passes.Write.Pipeline, 0, [], [states, ops, tables, jobs, keys, ("instances", Instances), ("placings", placings)]);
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
        _buffers.Dispose();
        Models.Dispose();
    }

    // The pools' particles, with the keys they are sorted by and the events they raise. They hold every particle there may
    // be, about 50 MB, so a game with no simulated emitter never makes them.
    private sealed class PoolBuffers(GpuDevice gpu, int capacity) : IDisposable
    {
        public BufferId States { get; private set; }

        public BufferId Keys { get; private set; }

        public BufferId Events { get; private set; }

        public BufferId Instances { get; private set; }

        public void Make()
        {
            if (States.Value != 0)
            {
                return;
            }

            States = Create(StateSize, BufferUsage.Storage | BufferUsage.CopySource);
            Keys = Create(2 * KeySize, BufferUsage.Storage);
            Events = Create(EventSize, BufferUsage.Storage | BufferUsage.CopyDestination);
            Instances = Create(Marshal.SizeOf<Particle>(), BufferUsage.Vertex | BufferUsage.Storage | BufferUsage.CopySource);
        }

        public void Dispose()
        {
            if (States.Value == 0)
            {
                return;
            }

            gpu.Destroy(States);
            gpu.Destroy(Keys);
            gpu.Destroy(Events);
            gpu.Destroy(Instances);
        }

        private BufferId Create(int bytesEach, BufferUsage usage) =>
            gpu.CreateBuffer(new BufferDescription((long)capacity * bytesEach, usage));
    }

    // The buffers each frame slot writes the frame's jobs, steps, ops, tables, camera and draw arguments into, and the
    // scene's images, which stand in as a 1×1 sky with no scene given.
    private sealed class SlotBuffers : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly FrameBuffers _jobs;
        private readonly FrameBuffers _steps;
        private readonly FrameBuffers _ops;
        private readonly FrameBuffers _tables;
        private readonly FrameBuffers _camera;
        private readonly BufferId[] _args = new BufferId[FrameRing.Count];
        private readonly int[] _argsJobs = new int[FrameRing.Count];
        // How many times each slot's buffers or the scene's images were made anew. A remade buffer or image can take the
        // id of the one it replaced, so its groups are remade when this changes rather than when an id does.
        private readonly int[] _made = new int[FrameRing.Count];
        private readonly (TextureId Depth, TextureId Normal) _sky;

        public SlotBuffers(GpuDevice gpu)
        {
            _gpu = gpu;
            _jobs = new FrameBuffers(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
            _steps = new FrameBuffers(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
            _ops = new FrameBuffers(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
            _tables = new FrameBuffers(gpu, FrameRing.Count, 4096, BufferUsage.Storage);
            _camera = new FrameBuffers(gpu, FrameRing.Count, Marshal.SizeOf<SceneCamera>(), BufferUsage.Storage);
            _sky = (Blank(GpuFormat.R32Float, 4, out var depth), Blank(GpuFormat.Rgba16Float, 8, out var normal));
            Scene = (depth, normal);
            Sampler = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
        }

        // The scene's depth and normals that particles collide with.
        public (ViewId Depth, ViewId Normal) Scene
        {
            get;
            set
            {
                field = value;
                for (int slot = 0; slot < _made.Length; slot++)
                {
                    _made[slot]++;
                }
            }
        }

        public SamplerId Sampler { get; }

        // Writes the packed jobs and the camera into the slot, growing what they no longer fit in, and says which
        // buffers and images hold them.
        public Binds Write(int slot, SimulatedJobs jobs, Matrix4x4 viewProjection, bool collide)
        {
            Matrix4x4.Invert(viewProjection, out var inverse);
            _camera.Write(slot, [new SceneCamera(viewProjection, inverse, new Vector4(collide ? 1f : 0f, 0f, 0f, 0f))]);
            bool grew = WriteGrowing(_jobs, slot, jobs.Jobs) | WriteGrowing(_steps, slot, jobs.Steps)
                | WriteGrowing(_ops, slot, jobs.Ops) | WriteGrowing(_tables, slot, jobs.Tables);
            int jobCount = jobs.Jobs.Length;
            if (_argsJobs[slot] < jobCount)
            {
                if (_args[slot].Value != 0)
                {
                    _gpu.Destroy(_args[slot]);
                }

                grew = true;
                _argsJobs[slot] = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(jobCount, 16));
                _args[slot] = _gpu.CreateBuffer(new BufferDescription(
                    (long)_argsJobs[slot] * ArgsSize, BufferUsage.Indirect | BufferUsage.Storage | BufferUsage.CopySource));
            }

            if (grew)
            {
                _made[slot]++;
            }

            return new Binds(_jobs[slot], _steps[slot], _ops[slot], _tables[slot], _args[slot], _camera[slot], Scene.Depth, Scene.Normal, _made[slot]);
        }

        // A 1×1 image of zeros: a depth of nothing but sky, or a normal never read.
        private TextureId Blank(GpuFormat format, int bytes, out ViewId view)
        {
            var texture = _gpu.CreateTexture(new TextureDescription(1, 1, format, TextureUsage.Sampled | TextureUsage.CopyDestination));
            _gpu.WriteTexture(texture, default, new byte[bytes]);
            view = _gpu.CreateView(texture, default);
            return texture;
        }

        private static bool WriteGrowing<T>(FrameBuffers buffers, int slot, ReadOnlySpan<T> items) where T : unmanaged
        {
            long bytes = (long)items.Length * Marshal.SizeOf<T>();
            bool grew = buffers.Size(slot) < bytes;
            if (grew)
            {
                buffers.Grow(slot, (long)BitOperations.RoundUpToPowerOf2((ulong)bytes));
            }

            buffers.Write(slot, items);
            return grew;
        }

        public void Dispose()
        {
            foreach (var args in _args)
            {
                if (args.Value != 0)
                {
                    _gpu.Destroy(args);
                }
            }

            _jobs.Dispose();
            _steps.Dispose();
            _ops.Dispose();
            _tables.Dispose();
            _camera.Dispose();
            _gpu.Destroy(_sky.Depth);
            _gpu.Destroy(_sky.Normal);
        }

        // PoolScene in particle_step.comp: the camera the scene was drawn from, and in x of Collide whether to run into it.
        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct SceneCamera(Matrix4x4 ViewProjection, Matrix4x4 InverseViewProjection, Vector4 Collide);
    }

    private static class BitonicSort
    {
        // Sorts every pool's keys: each block whole in shared memory, then for each larger merge, the compare and swaps
        // across blocks a dispatch a distance and the rest of the merge within the blocks. A distance of 0 is the block pass.
        public static void Record(CommandList list, (ComputePass Pass, BindGroupId Group) sort, PoolParameters parameters, Span<byte> constants, (int Keys, int Jobs) size)
        {
            var blocks = (Math.Max(1, size.Keys / SortBlock), size.Jobs, 1);
            sort.Pass.Record(list, [sort.Group], parameters.Into(constants, 0, 0), blocks);
            for (int merge = SortBlock * 2; merge <= size.Keys; merge *= 2)
            {
                for (int distance = merge / 2; distance >= SortBlock; distance /= 2)
                {
                    sort.Pass.Record(list, [sort.Group], parameters.Into(constants, merge, distance), (size.Keys / 256, size.Jobs, 1));
                }

                sort.Pass.Record(list, [sort.Group], parameters.Into(constants, merge, 0), blocks);
            }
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

    // The buffers and images of one slot's groups that can change from frame to frame, and how many times they were made.
    private readonly record struct Binds(
        BufferId Jobs, BufferId Steps, BufferId Ops, BufferId Tables, BufferId Args, BufferId Scene, ViewId Depth, ViewId Normal, int Made);

    // One slot's groups, and what they bind.
    private sealed record Groups(Binds Binds, BufferId Placings, ImageGroup Step, ImageGroup Gather, ImageGroup Sort, ImageGroup Write) : IDisposable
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
