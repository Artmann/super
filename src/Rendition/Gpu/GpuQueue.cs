namespace Rendition.Gpu;

/// <summary>
/// Where a <see cref="GpuDevice"/>'s work is submitted, as WebGPU's <c>device.queue</c> is: a frame at a time into a
/// slot of the frame ring, or one-off work outside a frame.
/// </summary>
internal abstract class GpuQueue
{
    /// <summary>Waits until the GPU has run everything submitted, before what it used is destroyed or remade.</summary>
    public abstract void WaitIdle();

    /// <summary>
    /// Records work outside a frame, such as a texture made once at load, and submits it at once: the writes made before
    /// it land first, and it runs before anything submitted after it, so the next frame may read what it made. On
    /// Vulkan it also waits for the GPU, which ends the reads it asked for; in the browser nothing can wait, so a read
    /// asked for in it ends later, as a frame's does.
    /// </summary>
    public abstract void SubmitNow(Action<CommandList> record);

    /// <summary>
    /// Lands the writes made so far, and nothing else, now, as code that fills a texture or buffer once at load wants.
    /// On Vulkan it submits them and waits; in the browser writes go straight into the queue, so it has nothing to do.
    /// </summary>
    public abstract void Flush();

    /// <summary>
    /// Drops the writes still waiting for <paramref name="texture"/>, which nothing will sample again but which is
    /// destroyed only once the frames in flight are done, after the next frame would have copied into it.
    /// </summary>
    public abstract void DropWrites(TextureId texture);

    /// <summary>Drops the writes still waiting for <paramref name="buffer"/>, for the same reason, such as a destroyed mesh's.</summary>
    public abstract void DropWrites(BufferId buffer);

    /// <summary>
    /// Waits until the frame last submitted into <paramref name="slot"/> has run, which ends the reads asked for while
    /// it was recorded. A slot nothing was submitted into has nothing to wait for.
    /// </summary>
    public abstract void WaitFrame(int slot);

    /// <summary>
    /// Begins the frame in <paramref name="slot"/>, after <see cref="WaitFrame"/>, and returns the command list it
    /// records into. The writes made before it go first, so what it records may count on them; what they staged from
    /// goes to <paramref name="retire"/>, to be disposed once the frame has run.
    /// </summary>
    public abstract CommandList BeginFrame(int slot, List<IDisposable> retire);

    /// <summary>
    /// Ends the frame in <paramref name="slot"/> and submits it, with the writes made while it was recorded ahead of it,
    /// to draw into the image <paramref name="surface"/> acquired for it.
    /// </summary>
    public abstract void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface);
}
