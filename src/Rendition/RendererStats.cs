using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The GPU's own memory, in bytes, all zero where the GPU can't tell. The system lets each program use a share of it, its
/// <see cref="Budget"/>, and moves what a program holds past that out to system memory, where passes that read it are slow.
/// Other programs' GPU memory shrinks the budget.
/// </summary>
/// <param name="Used">What this program holds in the GPU's memory now, the renderer's and the driver's.</param>
/// <param name="Budget">How much the system lets this program hold there.</param>
/// <param name="Size">How much the GPU has.</param>
public readonly record struct GpuMemoryBudget(long Used, long Budget, long Size)
{
    /// <summary>
    /// Whether other programs hold so much of the GPU's memory that the budget is under three quarters of it. The game's
    /// memory may then be moved out, and its GPU times are slower than they should be.
    /// </summary>
    public bool Crowded => Budget > 0 && Budget < Size * 3 / 4;
}

/// <summary>
/// What the renderer measured of its last frames: the GPU's times and work, the waits, the triangles, shadow tiles and
/// draw calls drawn, the GPU memory held and the upscaler in use. Read through <see cref="Renderer.Stats"/>.
/// </summary>
public sealed class RendererStats
{
    private readonly (Func<(long Used, long Reserved)> Memory, Func<GpuMemoryBudget> Budget, Func<int> IdleWaits, Func<string?> LostReason) _device;
    private readonly GpuTimer _gpuTimer;
    private readonly GpuWorkCounter? _gpuWork;
    private readonly Func<string?> _upscalerVersion;

    internal RendererStats((Func<(long Used, long Reserved)> Memory, Func<GpuMemoryBudget> Budget, Func<int> IdleWaits, Func<string?> LostReason) device, GpuTimer gpuTimer, GpuWorkCounter? gpuWork, Func<string?> upscalerVersion)
    {
        _device = device;
        _gpuTimer = gpuTimer;
        _gpuWork = gpuWork;
        _upscalerVersion = upscalerVersion;
    }

    /// <summary>The FSR version in use, such as "3.1.4", or null while FSR isn't drawing the picture.</summary>
    public string? UpscalerVersion => _upscalerVersion();

    /// <summary>Times from the newest finished frame, while <see cref="RenderSettings.MeasureGpu"/> is on. Empty if the GPU can't time passes.</summary>
    public ReadOnlySpan<GpuPassTime> GpuTimes => _gpuTimer.Times;

    /// <summary>
    /// The shaders each pass ran in the newest finished frame, while <see cref="RenderSettings.MeasureGpu"/> is on. Empty if the GPU
    /// can't count them. A pass that is switched off runs none.
    /// </summary>
    public ReadOnlySpan<GpuPassWork> GpuWork => _gpuWork is { } counter ? counter.Work : default;

    /// <summary>How long the last frame waited for the GPU to finish earlier work and for the display, while <see cref="RenderSettings.MeasureGpu"/> is on.</summary>
    public double WaitMilliseconds { get; internal set; }

    /// <summary>
    /// Triangles in the last frame's camera and shadow passes, while <see cref="RenderSettings.MeasureGpu"/> is on. The
    /// shadows count the sun's cascades and the point and spot light tiles drawn that frame, not the ones kept from
    /// earlier frames.
    /// </summary>
    public (long Camera, long Shadows) DrawnTriangles { get; internal set; }

    /// <summary>
    /// How many point and spot light shadow tiles the last frame drew, and how many it kept as earlier frames drew them,
    /// while <see cref="RenderSettings.MeasureGpu"/> is on.
    /// </summary>
    public (int Drawn, int Kept) ShadowTiles { get; internal set; }

    /// <summary>
    /// How many of the last frame's draws were left out for distance and size, while <see cref="RenderSettings.MeasureGpu"/>
    /// is on: those past a fade or a swap with a stand-in, those in the camera's view too small on screen, by the
    /// frame's smallest size or their own, and, of the ones still drawn, those past their shadow range.
    /// </summary>
    public RangeCounts LeftOut { get; internal set; }

    /// <summary>
    /// The model draw calls the last frame recorded, while <see cref="RenderSettings.MeasureGpu"/> is on: one for each
    /// batch of copies of a model part, in the camera, shadow, reflection and probe passes together.
    /// </summary>
    public int DrawCalls { get; internal set; }

    /// <summary>
    /// GPU memory the renderer holds: the bytes in use, and the bytes taken from the device, which also counts the
    /// free room in its memory blocks.
    /// </summary>
    public (long Used, long Reserved) GpuMemoryBytes => _device.Memory();

    /// <summary>The GPU's own memory: what the game uses, what the system lets it use, and what the GPU has.</summary>
    public GpuMemoryBudget GpuMemoryBudget => _device.Budget();

    /// <summary>
    /// How many times the renderer has stopped until the GPU had nothing left to do, as it must to swap out
    /// something a frame in flight still reads. A frame that does is a hitch, so profiles count them.
    /// </summary>
    public int GpuIdleWaits => _device.IdleWaits();

    /// <summary>
    /// Why the driver says the GPU was lost, such as <c>DXGI_ERROR_DEVICE_HUNG</c>, after a <see cref="GpuLostException"/>.
    /// Null on Vulkan, which gives no reason, and while nothing is wrong.
    /// </summary>
    public string? GpuLostReason => _device.LostReason();
}
