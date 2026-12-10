using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// A placed draw as a pass draws it: the part, at the version of one bin, and where its copies are. With
/// <paramref name="Args"/>, an indirect draw whose arguments sit at <paramref name="Offset"/> bytes into it; without,
/// a direct draw of <paramref name="Count"/> copies from <paramref name="Offset"/> in the instance buffer.
/// </summary>
internal readonly record struct PlacedCopy(DrawItem Look, BufferId? Args, int Offset, int Count);

/// <summary>
/// Draws parts where the game's compute shaders placed them, culled and simplified copy by copy on the GPU. Each
/// placed draw seen from each view, the camera and every sun cascade, is a job with a run of its own at the start of
/// the instance buffer. After the game's dispatches, <c>placed_count.comp</c> puts each copy the view can see in the
/// bin of the version its size on screen calls for, whole or fading with distance, <c>placed_offsets.comp</c> lays the bins out in the job's run, and
/// <c>placed_write.comp</c> writes the copies there; each bin is then one indirect draw. The placings are kept from
/// frame to frame, so each copy knows where it stood last frame for motion vectors. On a GPU whose indirect draws
/// can't start past the first copy, every copy is kept whole and drawn directly. See "Placed copies" in
/// docs/design/gpu-layer.md.
/// </summary>
internal sealed class PlacedCopies(SceneStores stores, RendererStorageBuffers buffers) : IDisposable
{
    private readonly PlacedPlan _plan = new(stores.Meshes, stores.Resources.Materials.FadeOf, stores.Gpu.Abilities.IndirectFirstInstance);
    private readonly Dictionary<int, Kept> _kept = [];
    private readonly Slot[] _slots = new Slot[FrameRing.Count];
    private readonly PlacedPasses _passes = new(stores.Gpu, stores.Retired);
    private Func<int, BufferId>? _argsOfSize;
    private long _frame;

    /// <summary>The placed draws the camera draws this frame.</summary>
    public ReadOnlyMemory<PlacedCopy> Camera => _plan.Camera;

    /// <summary>The placed draws the sun's <paramref name="cascade"/> draws this frame.</summary>
    public ReadOnlyMemory<PlacedCopy> Shadow(int cascade) => _plan.Shadow(cascade);

    /// <summary>Throws for a placed draw that can't be drawn, before anything of the frame is touched.</summary>
    public void Check(ReadOnlySpan<PlacedDraw> placed)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(placed.Length, PlacedDraw.MaxPerFrame, nameof(placed));
        foreach (ref readonly var draw in placed)
        {
            CheckOne(draw);
        }
    }

    /// <summary>
    /// Plans the frame's jobs: each placed draw, which <see cref="Check"/> passed, from the <paramref name="camera"/> and
    /// each of the sun's <paramref name="cascades"/> that can see its bounds. Writes them into this frame's slot, and
    /// returns how many copies their runs hold, for the instance buffer to keep at its start. Call it once the GPU is
    /// done with this frame's slot.
    /// </summary>
    public int Plan(ReadOnlySpan<PlacedDraw> placed, in DetailView camera, ReadOnlySpan<DetailView> cascades)
    {
        _frame++;
        int total = _plan.Plan(placed, camera, cascades, _argsOfSize ??= ArgsOfSize);
        Upload(total);
        return total;
    }

    /// <summary>
    /// Culls and writes the copies of every job, after the game's dispatches, then keeps the placings for the next
    /// frame. A buffer no placed draw used this frame lets go of what was kept of it.
    /// </summary>
    public void Record(CommandList list, InstanceBuffer instances)
    {
        var slot = _slots[stores.Ring.Index];
        foreach (var run in _plan.Runs)
        {
            if (run.Jobs > 0)
            {
                RecordRun(list, instances, slot, run);
            }
        }

        foreach (var (index, kept) in _kept)
        {
            if (kept.Frame != _frame)
            {
                _kept.Remove(index);
                _passes.Forget(index);
                stores.Retired.AfterLastSubmitted.FreedOthers.Add(kept);
            }
        }
    }

    private void RecordRun(CommandList list, InstanceBuffer instances, in Slot slot, PlacedRun run)
    {
        if (!_kept.TryGetValue(run.Handle.Index, out var kept))
        {
            var made = stores.Gpu.CreateBuffer(new BufferDescription(buffers.SizeOf(run.Handle), BufferUsage.Storage | BufferUsage.CopyDestination));
            kept = new Kept(stores.Gpu, made);
            _kept.Add(run.Handle.Index, kept);
        }

        bool history = kept.Frame == _frame - 1 && kept.Count >= run.Placings;
        var placings = buffers.BufferOf(run.Handle);
        var parameters = new Int4(run.FirstJob, run.Jobs, history ? 1 : 0);
        var binds = new PlacedBinds(slot.Jobs.Id, slot.Args.Id, slot.Bins, placings, kept.Buffer, instances.Models, instances.Previous);
        _passes.Record(list, stores.Ring.Index, run, binds, MemoryMarshal.AsBytes(new ReadOnlySpan<Int4>(in parameters)));
        list.Copy(placings, 0, kept.Buffer, 0, run.Placings * PlacedDraw.PlacingSize);
        kept.Frame = _frame;
        kept.Count = run.Placings;
    }

    // This frame's slot's arguments buffer, grown to hold `size` bytes.
    private BufferId ArgsOfSize(int size)
    {
        ref var slot = ref _slots[stores.Ring.Index];
        slot.Args = Grown(slot.Args, size, BufferUsage.Storage | BufferUsage.Indirect);
        return slot.Args.Id;
    }

    // Writes the jobs and the bins' starting arguments into this frame's slot, growing its buffers to fit first.
    private void Upload(int copies)
    {
        ref var slot = ref _slots[stores.Ring.Index];
        slot.Jobs = Grown(slot.Jobs, _plan.Jobs.Length, BufferUsage.Storage);
        if (slot.BinsSize < Math.Max(copies, 1))
        {
            if (slot.BinsSize > 0)
            {
                stores.Gpu.Destroy(slot.Bins);
            }

            slot.BinsSize = Math.Max(Math.Max(copies, 16), slot.BinsSize * 2);
            slot.Bins = stores.Gpu.CreateBuffer(new BufferDescription(slot.BinsSize * sizeof(int), BufferUsage.Storage));
        }

        if (!_plan.Jobs.IsEmpty)
        {
            slot.Jobs.Write(0, _plan.Jobs);
            slot.Args.Write(0, _plan.Args);
        }
    }

    // A buffer of at least `size` bytes: the one given when it's big enough. A slot only grows while the GPU is done
    // with it, so the old one goes at once.
    private CpuBuffer Grown(CpuBuffer buffer, int size, BufferUsage usage)
    {
        size = Math.Max(size, 16);
        if (buffer.Size >= size)
        {
            return buffer;
        }

        if (buffer.Size > 0)
        {
            buffer.Dispose();
        }

        return CpuBuffer.Create(stores.Gpu, Math.Max(size, buffer.Size * 2), usage);
    }

    private void CheckOne(in PlacedDraw draw)
    {
        int size = buffers.SizeOf(draw.Placings);
        int holds = size / PlacedDraw.PlacingSize;
        if (draw.Count < 1 || draw.First < 0 || draw.First > holds - draw.Count)
        {
            throw new ArgumentException(
                $"A placed draw draws from 1 copy to as many as its buffer of {size} bytes holds, {holds}, not {draw.Count} from placing {draw.First}.");
        }

        if ((stores.Resources.Materials[draw.Part.Material].Flags & MaterialFlags.Transparent) != 0)
        {
            throw new ArgumentException("A placed draw can't have a transparent material.");
        }

        var bounds = draw.Bounds;
        if (!(float.IsFinite(bounds.X + bounds.Y + bounds.Z + bounds.W) && bounds.W >= 0f))
        {
            throw new ArgumentException("A placed draw's bounds need a finite middle and a radius of 0 or more.");
        }
    }

    public void Dispose()
    {
        _passes.Dispose();
        foreach (var kept in _kept.Values)
        {
            kept.Dispose();
        }

        foreach (var slot in _slots)
        {
            slot.Dispose(stores.Gpu);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Int4(int X, int Y, int Z, int W = 0);

    // What one frame in flight writes its jobs into, so a frame never writes what the one before is still reading.
    private struct Slot
    {
        public CpuBuffer Jobs;
        public CpuBuffer Args;
        public BufferId Bins;
        public int BinsSize;

        public readonly void Dispose(GpuDevice gpu)
        {
            if (Jobs.Size > 0)
            {
                Jobs.Dispose();
            }

            if (Args.Size > 0)
            {
                Args.Dispose();
            }

            if (BinsSize > 0)
            {
                gpu.Destroy(Bins);
            }
        }
    }

    // The placings of a buffer as they were at the end of the frame that last drew them.
    private sealed class Kept(GpuDevice gpu, BufferId buffer) : IDisposable
    {
        public BufferId Buffer { get; } = buffer;
        public long Frame { get; set; } = -1;
        public int Count { get; set; }

        public void Dispose() => gpu.Destroy(Buffer);
    }
}
