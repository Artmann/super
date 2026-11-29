namespace Rendition.Gpu.Vulkan;

/// <summary>
/// One buffer for each frame in flight, which the CPU writes in place, so a pass can write a frame's items while the
/// GPU reads another's. A frame's buffer can be made bigger once the GPU is done with it.
/// </summary>
internal sealed class FrameBuffers : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly BufferUsage _usage;
    private readonly CpuBuffer[] _buffers;

    /// <summary><paramref name="frames"/> buffers of <paramref name="bytes"/> each, used as <paramref name="usage"/> says.</summary>
    public FrameBuffers(GpuDevice gpu, int frames, long bytes, BufferUsage usage)
    {
        (_gpu, _usage) = (gpu, usage);
        _buffers = new CpuBuffer[frames];
        for (int frame = 0; frame < frames; frame++)
        {
            _buffers[frame] = CpuBuffer.Create(_gpu, bytes, _usage);
        }
    }

    /// <summary>Frame <paramref name="frame"/>'s buffer, for vertex buffers and bind groups.</summary>
    public BufferId this[int frame] => _buffers[frame].Id;

    /// <summary>How many bytes frame <paramref name="frame"/>'s buffer holds.</summary>
    public long Size(int frame) => _buffers[frame].Size;

    /// <summary>
    /// Writes <paramref name="items"/> at the start of frame <paramref name="frame"/>'s buffer, and marks them written,
    /// so only they go to the GPU.
    /// </summary>
    public void Write<T>(int frame, ReadOnlySpan<T> items) where T : unmanaged => _buffers[frame].Write(0, items);

    /// <summary>
    /// Replaces frame <paramref name="frame"/>'s buffer with one of <paramref name="bytes"/>, which drops what it held
    /// and changes its id, so bind groups holding it must be made again.
    /// </summary>
    public void Grow(int frame, long bytes)
    {
        _buffers[frame].Dispose();
        _buffers[frame] = CpuBuffer.Create(_gpu, bytes, _usage);
    }

    public void Dispose()
    {
        foreach (var buffer in _buffers)
        {
            buffer.Dispose();
        }
    }
}
