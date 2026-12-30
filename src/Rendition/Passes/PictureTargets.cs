using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The picture after anti-aliasing: the resolved image at <see cref="Display"/> and last frame's, then the tonemapped
/// one and a held earlier frame for a transition, with what each holds so far. New targets start empty.
/// </summary>
internal sealed class PictureTargets : IDisposable
{
    // Whether Ldr and Held were handed on.
    private bool _released;

    /// <summary>The lit picture's format, which <see cref="GBuffer.HdrFormat"/> is too.</summary>
    public const GpuFormat HdrFormat = GpuFormat.Rgba16Float;

    /// <summary>The tonemapped picture's format.</summary>
    public const GpuFormat LdrFormat = GpuFormat.Rgba8UnormSrgb;

    /// <summary>Makes the targets, with those <paramref name="uses"/> leaves out one pixel big.</summary>
    public PictureTargets(GpuDevice gpu, GpuExtent display, GpuExtent history, TargetUses uses)
    {
        Display = display;
        Uses = uses;
        var pixel = new GpuExtent(1, 1);
        Resolved = new RenderTarget(
            gpu, HdrFormat, uses.HasFlag(TargetUses.AntiAliased) ? display : pixel,
            TextureUsage.RenderTarget | TextureUsage.CopySource | TextureUsage.Storage);
        History = new RenderTarget(gpu, HdrFormat, uses.HasFlag(TargetUses.History) ? history : pixel, TextureUsage.CopyDestination);
        Ldr = new RenderTarget(
            gpu, LdrFormat, display, TextureUsage.RenderTarget | TextureUsage.CopySource);
        // A picture camera finishes its picture into Held and copies it out from there.
        Held = new RenderTarget(
            gpu, LdrFormat, display, TextureUsage.RenderTarget | TextureUsage.CopyDestination | TextureUsage.CopySource);
    }

    /// <summary>
    /// The size of the picture after anti-aliasing: <see cref="Resolved"/>, <see cref="Ldr"/> and <see cref="Held"/>.
    /// The scene's own size, unless FSR or TAA upscales it to the window's.
    /// </summary>
    public GpuExtent Display { get; }

    /// <summary>Which of the view's targets that depend on the effects are full size. The others are one pixel big.</summary>
    public TargetUses Uses { get; }

    /// <summary><see cref="Display"/>, or one pixel for a target <see cref="Uses"/> leaves out.</summary>
    public GpuExtent SizeFor(TargetUses use) => Uses.HasFlag(use) ? Display : new GpuExtent(1, 1);

    /// <summary>The lit image with anti-aliasing applied, at <see cref="Display"/>. TAA draws it and FSR writes it from compute.</summary>
    public RenderTarget Resolved { get; }

    /// <summary>
    /// Last frame's Resolved, for anti-aliasing and reflections: at <see cref="Display"/> while TAA draws Resolved,
    /// and at the scene's size while FSR, which keeps its own, has the lit image copied here.
    /// </summary>
    public RenderTarget History { get; }

    public RenderTarget Ldr { get; private set; }

    /// <summary>An earlier frame's Ldr, kept for a dissolve or wipe to show over the new one.</summary>
    public RenderTarget Held { get; private set; }

    /// <summary>Whether <see cref="History"/> holds the last frame. Until then the lighting binds it empty and reflections trace nothing.</summary>
    public bool HistoryReady { get; set; }

    /// <summary>Whether <see cref="Held"/> holds a picture for the transition to show.</summary>
    public bool HeldReady { get; set; }

    /// <summary>Whether <see cref="Ldr"/> holds a finished frame, which a new hold copies.</summary>
    public bool LdrReady { get; set; }

    /// <summary>
    /// Takes the finished and held pictures out of these targets, which are about to be disposed, for the ones that
    /// replace them to <see cref="Adopt"/>, so a transition still has a picture to show.
    /// </summary>
    public FinishedPictures Release()
    {
        _released = true;
        return new FinishedPictures(Display, (Ldr, LdrReady), (Held, HeldReady));
    }

    /// <summary>Takes <paramref name="kept"/> in place of its own new pictures, or frees them when the size changed.</summary>
    public void Adopt(in FinishedPictures kept)
    {
        if (kept.Display != Display)
        {
            kept.Ldr.Target.Dispose();
            kept.Held.Target.Dispose();
            return;
        }

        Ldr.Dispose();
        Held.Dispose();
        (Ldr, LdrReady) = kept.Ldr;
        (Held, HeldReady) = kept.Held;
    }

    public void Dispose()
    {
        Resolved.Dispose();
        History.Dispose();
        if (!_released)
        {
            Ldr.Dispose();
            Held.Dispose();
        }
    }
}

/// <summary>A view's finished and held pictures, on their way from the targets being replaced to the new ones.</summary>
internal readonly record struct FinishedPictures(
    GpuExtent Display, (RenderTarget Target, bool Ready) Ldr, (RenderTarget Target, bool Ready) Held);
