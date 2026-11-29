using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The browser's queue. The page can't wait for the GPU, so waiting does nothing: the browser runs one frame at a time,
/// and what the CPU reads back comes later through a map. Writes go straight into WebGPU's queue, ahead of the next
/// submit, so the only writes kept here are the bytes marked in buffers the CPU writes in place.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebQueue(WebBuffers buffers, WebWords words) : GpuQueue
{
    private readonly CommandList _frame = new();
    private readonly CommandList _now = new();

    public override void WaitIdle()
    {
    }

    public override void SubmitNow(Action<CommandList> record)
    {
        _now.Reset();
        record(_now);
        Submit(_now, capture: false);
    }

    public override void Flush() => buffers.Push();

    // A texture's writes go to WebGPU's queue as they are made, so none wait here.
    public override void DropWrites(TextureId texture)
    {
    }

    public override void DropWrites(BufferId buffer) => buffers.Drop(buffer);

    public override void WaitFrame(int slot)
    {
    }

    public override CommandList BeginFrame(int slot, List<IDisposable> retire)
    {
        _frame.Reset();
        return _frame;
    }

    public override void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface)
    {
        Submit(_frame, surface is WebSurface { Capturing: true });
        // Nothing staged for the frame outlives its submit: the page has taken every byte.
        foreach (var retired in retire)
        {
            retired.Dispose();
        }

        retire.Clear();
    }

    private void Submit(CommandList list, bool capture)
    {
        buffers.Push();
        WebPageCalls.Run(WebPageCalls.Writable(words.Rewrite(list.Words)), capture);
    }
}
