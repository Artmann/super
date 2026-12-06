using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>A placed draw as a pass draws it: the part, and its run of copies in the frame's instance buffer.</summary>
internal readonly record struct PlacedCopy(DrawItem Look, int First, int Count);

/// <summary>
/// Draws parts where the game's compute shaders placed them. Each frame keeps a run at the start of the instance buffer
/// for each storage buffer of placings, which every placed draw of that buffer shares, and fills it on the GPU, after the
/// game's dispatches, with <c>placed_copies.comp</c>. The placings are kept from frame to frame, so each copy knows
/// where it stood last frame for motion vectors. See "Placed copies" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class PlacedCopies(SceneStores stores, RendererStorageBuffers buffers) : IDisposable
{
    private const string Shader = "placed_copies.comp";
    private const int GroupSize = 64;

    private readonly List<(StorageBufferHandle Handle, int First, int Count)> _runs = [];
    private readonly Dictionary<int, Kept> _kept = [];
    private PlacedCopy[] _all = [];
    private PlacedCopy[] _seen = [];
    private int _seenCount;
    private ComputePass? _pass;
    private long _frame;

    /// <summary>Every placed draw this frame, for the sun's shadows.</summary>
    public ReadOnlyMemory<PlacedCopy> All => _all;

    /// <summary>The placed draws the camera can see this frame.</summary>
    public ReadOnlyMemory<PlacedCopy> Seen => _seen.AsMemory(0, _seenCount);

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
    /// Works out the runs the frame's placed draws share, which <see cref="Check"/> passed, and returns how many copies
    /// they hold, for the instance buffer to keep at its start.
    /// </summary>
    public int Plan(ReadOnlySpan<PlacedDraw> placed)
    {
        _frame++;
        _runs.Clear();
        int total = 0;
        foreach (ref readonly var draw in placed)
        {
            // A run holds a buffer's placings from its start to the end of the furthest range drawn.
            int end = draw.First + draw.Count;
            int run = RunOf(draw.Placings);
            if (run < 0)
            {
                _runs.Add((draw.Placings, 0, end));
            }
            else if (end > _runs[run].Count)
            {
                _runs[run] = _runs[run] with { Count = end };
            }
        }

        for (int i = 0; i < _runs.Count; i++)
        {
            _runs[i] = _runs[i] with { First = total };
            total += _runs[i].Count;
        }

        return total;
    }

    /// <summary>
    /// Gives each placed draw its run, which the instance buffer has kept at its start, and picks the ones the camera's
    /// <paramref name="view"/> can see.
    /// </summary>
    public void Pick(ReadOnlySpan<PlacedDraw> placed, in DetailView view)
    {
        if (_all.Length != placed.Length)
        {
            _all = new PlacedCopy[placed.Length];
            _seen = new PlacedCopy[placed.Length];
        }

        _seenCount = 0;
        for (int i = 0; i < placed.Length; i++)
        {
            ref readonly var draw = ref placed[i];
            var look = draw.Part with { Transform = Matrix4x4.Identity, Swim = default, Bones = default, Ghost = null, Dither = 0f };
            _all[i] = new PlacedCopy(look, _runs[RunOf(draw.Placings)].First + draw.First, draw.Count);
            if (view.CanSee(draw.Bounds))
            {
                _seen[_seenCount++] = _all[i];
            }
        }
    }

    /// <summary>
    /// Fills each run from its placings, after the game's dispatches, then keeps the placings for the next frame. A
    /// buffer no placed draw used this frame lets go of what was kept of it.
    /// </summary>
    public void Record(CommandList list, InstanceBuffer instances)
    {
        foreach (var (handle, first, count) in _runs)
        {
            if (!_kept.TryGetValue(handle.Index, out var kept))
            {
                var made = stores.Gpu.CreateBuffer(new BufferDescription(buffers.SizeOf(handle), BufferUsage.Storage | BufferUsage.CopyDestination));
                kept = new Kept(stores.Gpu, made);
                _kept.Add(handle.Index, kept);
            }

            bool history = kept.Frame == _frame - 1 && kept.Count >= count;
            var placings = buffers.BufferOf(handle);
            var pass = _pass ??= new ComputePass(stores.Gpu, Shader);
            var group = new ImageGroup(stores.Gpu, default);
            // Made for this frame alone, since a buffer, the instance buffer or the kept copy may be new next frame.
            stores.Retired.AfterRecording.FreedOthers.Add(group);
            group.Make(pass.Pipeline, 0, [],
                [("placings", placings), ("kept", kept.Buffer), ("models", instances.Models), ("previous", instances.Previous)]);
            var parameters = new Int4(first, count, history ? 1 : 0);
            pass.Record(list, [group.Id], MemoryMarshal.AsBytes(new ReadOnlySpan<Int4>(in parameters)), ((count + GroupSize - 1) / GroupSize, 1, 1));
            list.Copy(placings, 0, kept.Buffer, 0, count * PlacedDraw.PlacingSize);
            kept.Frame = _frame;
            kept.Count = count;
        }

        foreach (var (index, kept) in _kept)
        {
            if (kept.Frame != _frame)
            {
                _kept.Remove(index);
                stores.Retired.AfterLastSubmitted.FreedOthers.Add(kept);
            }
        }
    }

    // Which of this frame's runs is a buffer's, or -1 before it has one.
    private int RunOf(StorageBufferHandle handle)
    {
        for (int i = 0; i < _runs.Count; i++)
        {
            if (_runs[i].Handle == handle)
            {
                return i;
            }
        }

        return -1;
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
        _pass?.Dispose();
        foreach (var kept in _kept.Values)
        {
            kept.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Int4(int X, int Y, int Z, int W = 0);

    // The placings of a buffer as they were at the end of the frame that last drew them.
    private sealed class Kept(GpuDevice gpu, BufferId buffer) : IDisposable
    {
        public BufferId Buffer { get; } = buffer;
        public long Frame { get; set; } = -1;
        public int Count { get; set; }

        public void Dispose() => gpu.Destroy(Buffer);
    }
}
