using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// A frame's placed draws as jobs for the GPU to cull: each placed draw from each view, the camera and every sun cascade,
/// that can see its bounds, with a run of its own at the start of the instance buffer and a bin for each version of its
/// part, and the draws each view makes of those bins. See <see cref="PlacedCopies"/>.
/// </summary>
internal sealed class PlacedPlan(MeshStore meshes, bool indirect)
{
    /// <summary>The most bins a job has: the full mesh and up to four simpler versions. MaxBins in placed_cull.glsl.</summary>
    public const int MaxBins = 5;

    /// <summary>The words of a bin's arguments, as VkDrawIndexedIndirectCommand.</summary>
    public const int ArgsWords = 5;

    private const int Views = 1 + ShadowPass.MaxCascades;
    private const int ArgsStride = ArgsWords * sizeof(uint);

    private readonly List<int> _buffers = [];
    private readonly List<GpuJob> _jobs = [];
    private readonly List<uint> _args = [];
    private readonly List<PlacedCopy>[] _views = [.. Enumerable.Range(0, Views).Select(_ => new List<PlacedCopy>())];

    // Each view's draws, copied out of _views once planned, so a pass reads them without allocating.
    private readonly PlacedCopy[][] _drawn = [.. Enumerable.Range(0, Views).Select(_ => Array.Empty<PlacedCopy>())];

    /// <summary>The jobs of each storage buffer of placings, which share its dispatches.</summary>
    public List<PlacedRun> Runs { get; } = [];

    /// <summary>Every job, as the culling passes read them.</summary>
    public ReadOnlySpan<byte> Jobs => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_jobs));

    /// <summary>Every bin's arguments before the culling passes count into them.</summary>
    public ReadOnlySpan<uint> Args => CollectionsMarshal.AsSpan(_args);

    /// <summary>The placed draws the camera draws this frame.</summary>
    public ReadOnlyMemory<PlacedCopy> Camera => _drawn[0].AsMemory(0, _views[0].Count);

    /// <summary>The placed draws the sun's <paramref name="cascade"/> draws this frame.</summary>
    public ReadOnlyMemory<PlacedCopy> Shadow(int cascade) => _drawn[1 + cascade].AsMemory(0, _views[1 + cascade].Count);

    /// <summary>
    /// Plans the frame's jobs from the <paramref name="camera"/> and each of the sun's <paramref name="cascades"/>, and
    /// returns how many copies their runs hold. The indirect draws read their arguments from <paramref name="args"/>,
    /// which must hold <see cref="Args"/> by the time they're drawn.
    /// </summary>
    public int Plan(ReadOnlySpan<PlacedDraw> placed, in DetailView camera, ReadOnlySpan<DetailView> cascades, Func<int, BufferId> args)
    {
        Runs.Clear();
        _jobs.Clear();
        _args.Clear();
        foreach (var view in _views)
        {
            view.Clear();
        }

        int total = 0;
        FindBuffers(placed);
        foreach (int buffer in _buffers)
        {
            var run = new PlacedRun(new StorageBufferHandle(buffer), _jobs.Count);
            foreach (ref readonly var draw in placed)
            {
                if (draw.Placings.Index == buffer)
                {
                    run.Placings = Math.Max(run.Placings, draw.First + draw.Count);
                    run.MostCopies = Math.Max(run.MostCopies, draw.Count);
                    total = AddJobs(draw, camera, cascades, total);
                }
            }

            run.Jobs = _jobs.Count - run.FirstJob;
            Runs.Add(run);
        }

        CopyOut(args(_args.Count * sizeof(uint)));
        return total;
    }

    // Copies each view's draws to where the passes read them, the indirect ones reading their arguments from `args`.
    private void CopyOut(BufferId args)
    {
        for (int view = 0; view < Views; view++)
        {
            ReusedArrays.Grow(ref _drawn[view], _views[view].Count);
            var drawn = _drawn[view];
            for (int i = 0; i < _views[view].Count; i++)
            {
                var copy = _views[view][i];
                drawn[i] = copy.Args is null ? copy : copy with { Args = args };
            }
        }
    }

    // Adds a job for each view that can see a placed draw, its run starting at `start`, and returns where the next starts.
    private int AddJobs(in PlacedDraw draw, in DetailView camera, ReadOnlySpan<DetailView> cascades, int start)
    {
        for (int view = 0; view <= cascades.Length; view++)
        {
            var from = view == 0 ? camera : cascades[view - 1];
            if (from.CanSee(draw.Bounds))
            {
                AddJob(draw, from, _views[view], start);
                start += draw.Count;
            }
        }

        return start;
    }

    // Adds a job for a placed draw seen from a view, and a copy for each of its bins to the view's draws.
    private void AddJob(in PlacedDraw draw, in DetailView view, List<PlacedCopy> into, int start)
    {
        var look = draw.Part with { Transform = Matrix4x4.Identity, Swim = default, Bones = default, Ghost = null, Dither = 0f };
        var detail = meshes.DetailSlots[look.Detail.Index];
        // A part with no ball can't be culled, so it is kept whole, as is every part where indirect draws can't be.
        bool cull = indirect && detail.Radius > 0f;
        int levels = cull ? Math.Min(detail.Levels.Length, MaxBins - 1) : 0;
        int firstBin = _args.Count / ArgsWords;
        var job = new GpuJob
        {
            Eye = new Vector4(view.Eye, view.PixelsAtOneUnit),
            Sizes = new Vector4(view.PixelsPerUnit, view.MaxError, detail.Radius, cull ? 1f : 0f),
            Center = new Vector4(detail.Center, levels),
            Range = new Int4(draw.First, draw.Count, start, firstBin),
        };
        view.Planes(job.Planes);
        for (int level = 0; level < levels; level++)
        {
            job.Errors[level] = detail.Levels[level].Error;
        }

        _jobs.Add(job);
        for (int bin = 0; bin <= levels; bin++)
        {
            var version = look;
            if (bin > 0)
            {
                version.FirstIndex = detail.Levels[bin - 1].FirstIndex;
                version.IndexCount = detail.Levels[bin - 1].IndexCount;
            }

            _args.AddRange((ReadOnlySpan<uint>)[version.IndexCount, 0u, version.FirstIndex, 0u, 0u]);
            // The indirect draws are given the slot's arguments once they are planned.
            into.Add(cull ? new PlacedCopy(version, default(BufferId), (firstBin + bin) * ArgsStride, 0) : new PlacedCopy(version, null, start, draw.Count));
        }
    }

    // Lists the storage buffers the placed draws read, each once, in the order they first come.
    private void FindBuffers(ReadOnlySpan<PlacedDraw> placed)
    {
        _buffers.Clear();
        foreach (ref readonly var draw in placed)
        {
            if (!_buffers.Contains(draw.Placings.Index))
            {
                _buffers.Add(draw.Placings.Index);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Int4(int X, int Y, int Z, int W = 0);

    /// <summary>One placed draw from one view: 176 bytes. Must match Job in Shaders/placed_cull.glsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GpuJob
    {
        public PlaneArray Planes;
        public Vector4 Eye;
        public Vector4 Sizes;
        public Vector4 Center;
        public ErrorArray Errors;
        public Int4 Range;
    }

    [InlineArray(DetailView.PlaneCount)]
    private struct PlaneArray
    {
        private Vector4 _first;
    }

    [InlineArray(MaxBins - 1)]
    private struct ErrorArray
    {
        private float _first;
    }
}

/// <summary>The jobs of one storage buffer of placings, which share its dispatches.</summary>
internal sealed class PlacedRun(StorageBufferHandle handle, int firstJob)
{
    public StorageBufferHandle Handle { get; } = handle;

    public int FirstJob { get; } = firstJob;

    public int Jobs { get; set; }

    /// <summary>How many placings from the start of the buffer the jobs read.</summary>
    public int Placings { get; set; }

    /// <summary>The most copies any one of the jobs has.</summary>
    public int MostCopies { get; set; }
}
