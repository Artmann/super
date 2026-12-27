using System.Runtime.InteropServices;
using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// Brings what a view's camera saw back to the CPU, so later frames can leave out what lies behind it. Each frame
/// <c>occluders.comp</c> shrinks the scene's depth to the grid of <see cref="Occluders"/> and a copy of it is read
/// back, without waiting, a few frames later. <see cref="Hiding"/> moves the newest one back to where the camera is now.
/// </summary>
/// <remarks>
/// A buffer being read can't be copied into, so there are a few of them: one holds the newest depth that is back and
/// the others are on their way. See "Occlusion culling" in docs/design/rendition.md.
/// </remarks>
internal sealed class OccluderCapture : IDisposable
{
    private const int Bytes = Occluders.Cells * sizeof(float);

    // One held and up to three on their way: more than the frames a read takes, so every frame is captured.
    private const int Copies = 4;

    // What was seen this many frames ago says too little about now, as when reads stop coming back.
    private const int Oldest = 8;

    private struct Copy
    {
        public BufferId Buffer;
        public byte[] Depths;
        public OccluderCamera Camera;

        // The frame that saw it, or 0 for none, or one since forgotten.
        public int Frame;
        public bool Reading;
    }

    private readonly GpuDevice _gpu;
    private readonly BufferId _cells;
    private readonly GroupLayoutId _layout;
    private readonly ImageGroup _group;
    private readonly ComputePass _pass;
    private readonly Copy[] _copies = new Copy[Copies];
    private readonly Occluders _occluders = new();
    private OccluderCamera _now;
    private int _frame;
    private bool _aimed;

    /// <summary>Reads depth through <paramref name="depthSampler"/>, which doesn't blend its pixels.</summary>
    public OccluderCapture(GpuDevice gpu, SamplerId depthSampler)
    {
        _gpu = gpu;
        _cells = gpu.CreateBuffer(new BufferDescription(Bytes, BufferUsage.Storage | BufferUsage.CopySource));
        _layout = gpu.CreateGroupLayout(
        [
            new GroupEntry("cells", 0, ResourceKind.StorageBuffer, ShaderStages.Compute),
            new GroupEntry("depthTexture", 1, ResourceKind.ImageWithSampler, ShaderStages.Compute),
        ]);
        _group = new ImageGroup(gpu, depthSampler);
        _pass = new ComputePass(gpu, "occluders.comp", [_layout]);
        for (int i = 0; i < Copies; i++)
        {
            _copies[i].Buffer = gpu.CreateBuffer(new BufferDescription(Bytes, BufferUsage.CpuReads | BufferUsage.CopyDestination));
            _copies[i].Depths = new byte[Bytes];
        }
    }

    /// <summary>Points the capture at the scene's depth. Only call it while no frame in flight uses the group.</summary>
    public void SetDepth(ViewId depth) =>
        _group.Make(_layout, [new GroupImage("depthTexture", depth)], [("cells", _cells)]);

    /// <summary>
    /// What hides things from the camera at <paramref name="now"/> this frame, or null when <paramref name="hides"/>
    /// is false and nothing is to be left out for being hidden. It is the newest depth that is back, moved to where the
    /// camera is, and it hides nothing until one is back or when the newest is too old. A <paramref name="cut"/>
    /// forgets what the last shot saw, as a frame that hides nothing does. <see cref="Record"/> then captures the frame.
    /// A camera without perspective hides nothing whatever it saw, so its frames aren't captured either.
    /// </summary>
    public Occluders? Hiding(bool hides, bool cut, in OccluderCamera now)
    {
        bool aims = hides && now.HasPerspective;
        if (!aims || cut)
        {
            Forget();
        }

        return aims ? Aim(now) : null;
    }

    // Starts a frame that leaves out what is hidden, and returns what hides things from now: the newest depth that is
    // back, moved to where the camera is. It hides nothing until one is back, or when the newest is too old.
    private Occluders Aim(in OccluderCamera now)
    {
        _frame++;
        _now = now;
        _aimed = true;
        Collect();
        int newest = Newest();
        if (newest < 0 || _frame - _copies[newest].Frame > Oldest)
        {
            _occluders.Clear();
        }
        else
        {
            _occluders.Take(MemoryMarshal.Cast<byte, float>(_copies[newest].Depths), _copies[newest].Camera, now);
        }

        return _occluders;
    }

    // Forgets everything seen so far, the depths still on their way included. The frame isn't captured unless Aim follows.
    private void Forget()
    {
        _aimed = false;
        _occluders.Clear();
        for (int i = 0; i < Copies; i++)
        {
            _copies[i].Frame = 0;
        }
    }

    /// <summary>
    /// Records the capture of the frame <see cref="Hiding"/> started, after its opaque things are drawn and before
    /// anything see-through is, and asks for it back. A frame with every copy still on its way is skipped.
    /// </summary>
    public void Record(CommandList list)
    {
        if (!_aimed)
        {
            return;
        }

        _aimed = false;
        int free = Free();
        if (free < 0)
        {
            return;
        }

        _pass.Record(list, [_group.Id], default, (Occluders.Width / 8, Occluders.Height / 8, 1));
        ref var copy = ref _copies[free];
        list.Copy(_cells, 0, copy.Buffer, 0, Bytes);
        (copy.Camera, copy.Frame) = (_now, _frame);
        // Asks for the bytes as they are once this frame has run.
        copy.Reading = !_gpu.Read(copy.Buffer, copy.Depths);
    }

    public void Dispose()
    {
        _pass.Dispose();
        _group.Dispose();
        _gpu.Destroy(_layout);
        _gpu.Destroy(_cells);
        foreach (var copy in _copies)
        {
            _gpu.Destroy(copy.Buffer);
        }
    }

    // Takes the copies that have come back.
    private void Collect()
    {
        for (int i = 0; i < Copies; i++)
        {
            ref var copy = ref _copies[i];
            if (copy.Reading && _gpu.Read(copy.Buffer, copy.Depths))
            {
                copy.Reading = false;
            }
        }
    }

    // The copy that is back from the latest frame, or -1 for none.
    private int Newest()
    {
        int newest = -1;
        for (int i = 0; i < Copies; i++)
        {
            ref var copy = ref _copies[i];
            if (!copy.Reading && copy.Frame > 0 && (newest < 0 || copy.Frame > _copies[newest].Frame))
            {
                newest = i;
            }
        }

        return newest;
    }

    // A copy to capture into: one that isn't on its way and isn't the newest back, which later frames still go by.
    private int Free()
    {
        int newest = Newest();
        for (int i = 0; i < Copies; i++)
        {
            if (i != newest && !_copies[i].Reading)
            {
                return i;
            }
        }

        return -1;
    }
}
