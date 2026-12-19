namespace Rendition.Gpu;

/// <summary>
/// The reads <see cref="GpuDevice.Read(BufferId, Span{byte})"/> asked for, on the desktop backends, where a buffer the CPU
/// reads is mapped for its whole life. A read asked for while a frame is recorded covers that frame: the frame's submit
/// tags it with the frame's slot and fence, and it ends once that fence is signalled, as a WebGPU map ends once the GPU
/// is done, or when the wait for that slot's fence comes round. Until the bytes are taken nothing may copy into the
/// buffer, as on the web, where it is being mapped. A fence is a Vulkan fence, or a Direct3D 12 fence value.
/// </summary>
/// <param name="signalled">Whether a fence is signalled, asked without waiting.</param>
internal sealed class BufferReads<TFence>(Func<TFence, bool> signalled)
    where TFence : struct
{
    private enum Stage
    {
        // Asked for in the frame being recorded, which may still copy into the buffer.
        Asked,

        // Asked for in the frame being recorded, set aside while a one-off submit goes ahead of the frame's own.
        Held,

        // Submitted with a frame whose fence hasn't been waited for.
        Running,

        // The bytes are there.
        Done,
    }

    private readonly List<(int Id, Stage Stage, int Slot, TFence Fence)> _reads = [];

    /// <summary>
    /// Whether the read of buffer <paramref name="id"/> is done, which ends it. Asks for one when none was, and
    /// returns false.
    /// </summary>
    public bool Take(int id)
    {
        int at = IndexOf(id);
        if (at < 0)
        {
            _reads.Add((id, Stage.Asked, -1, default));
            return false;
        }

        var read = _reads[at];
        // A fence is reset only once its slot's wait has ended the reads it covers, so a running read's fence is its own.
        if (read.Stage is Stage.Asked or Stage.Held || (read.Stage == Stage.Running && !signalled(read.Fence)))
        {
            return false;
        }

        _reads.RemoveAt(at);
        return true;
    }

    /// <summary>Tags the reads asked for since the last submit with the slot and fence of the frame just submitted.</summary>
    public void Submitted(int slot, TFence fence)
    {
        for (int i = 0; i < _reads.Count; i++)
        {
            if (_reads[i].Stage == Stage.Asked)
            {
                _reads[i] = (_reads[i].Id, Stage.Running, slot, fence);
            }
        }
    }

    /// <summary>
    /// Sets the reads asked for so far aside while a one-off submit is recorded and submitted in the middle of a frame,
    /// so it covers only the reads asked for in it; <see cref="Release"/> gives them back to the frame.
    /// </summary>
    public void Hold() => Move(Stage.Asked, Stage.Held);

    /// <summary>Gives the reads <see cref="Hold"/> set aside back to the frame being recorded.</summary>
    public void Release() => Move(Stage.Held, Stage.Asked);

    /// <summary>Ends the reads submitted with the frame in <paramref name="slot"/>, whose fence has been waited for.</summary>
    public void Finished(int slot)
    {
        for (int i = 0; i < _reads.Count; i++)
        {
            if (_reads[i].Stage == Stage.Running && _reads[i].Slot == slot)
            {
                _reads[i] = _reads[i] with { Stage = Stage.Done };
            }
        }
    }

    /// <summary>Whether any read is asked for and not yet there.</summary>
    public bool Waiting => _reads.Exists(read => read.Stage != Stage.Done);

    /// <summary>Ends every read, once the queue is idle.</summary>
    public void FinishAll()
    {
        for (int i = 0; i < _reads.Count; i++)
        {
            _reads[i] = _reads[i] with { Stage = Stage.Done };
        }
    }

    /// <summary>Throws when buffer <paramref name="id"/>'s read was submitted and hasn't ended, so nothing may copy into it.</summary>
    public void CheckCopy(int id)
    {
        int at = IndexOf(id);
        if (at >= 0 && _reads[at].Stage is not (Stage.Asked or Stage.Held))
        {
            throw new InvalidOperationException($"Buffer {id} is being read; copy into it again once Read has returned true.");
        }
    }

    /// <summary>Drops the read of a buffer being destroyed.</summary>
    public void Remove(int id)
    {
        int at = IndexOf(id);
        if (at >= 0)
        {
            _reads.RemoveAt(at);
        }
    }

    private void Move(Stage from, Stage to)
    {
        for (int i = 0; i < _reads.Count; i++)
        {
            if (_reads[i].Stage == from)
            {
                _reads[i] = _reads[i] with { Stage = to };
            }
        }
    }

    private int IndexOf(int id)
    {
        for (int i = 0; i < _reads.Count; i++)
        {
            if (_reads[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
