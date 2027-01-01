namespace Rendition;

/// <summary>What the renderer draws into, how large, and how it starts out.</summary>
public sealed class RendererOptions
{
    /// <summary>The window drawn into, or <see cref="RendererSurface.Headless"/>.</summary>
    public required RendererSurface Surface { get; init; }

    public required int Width { get; init; }
    public required int Height { get; init; }
    public bool EnableValidation { get; init; }

    /// <summary>
    /// Draws as fast as the machine can instead of waiting for the display. Frames may
    /// tear. Displays that can't do this keep vsync on.
    /// </summary>
    public bool DisableVsync { get; init; }

    /// <summary>
    /// Makes the device without ray queries even where the GPU has them, so <see cref="GpuInfo.CanTrace"/> is false.
    /// For seeing what a player whose GPU can't trace gets.
    /// </summary>
    public bool DisableRayTracing { get; init; }

    /// <summary>
    /// How the GPU weighs this game's work against other programs'. <see cref="GpuPriority.High"/> raises the process's
    /// GPU scheduling class on Windows, and asks the driver for a high priority queue, falling back to a normal one
    /// where the driver has no way to raise it or refuses.
    /// </summary>
    public GpuPriority GpuPriority { get; init; }

    /// <summary>
    /// Which GPU library draws: <see cref="GpuBackend.Auto"/>, the default, <see cref="GpuBackend.Vulkan"/> or
    /// <see cref="GpuBackend.Direct3D12"/>. Direct3D 12 off Windows throws <see cref="PlatformNotSupportedException"/>
    /// before anything loads.
    /// </summary>
    public GpuBackend Backend { get; init; } = GpuBackend.Auto;

    /// <summary>
    /// What <see cref="GpuBackend.Auto"/> remembers of Vulkan failing on this GPU, from the player's user data, or null
    /// to start as if Vulkan never failed and remember nothing. See <see cref="BackendHistory"/>.
    /// </summary>
    public BackendHistory? History { get; init; }

    /// <summary>
    /// Makes the device without multiview even where the GPU has it, so cube captures draw their six faces a pass each,
    /// as they do where the GPU or the browser has none. For tests.
    /// </summary>
    internal bool DisableMultiview { get; init; }

    /// <summary>
    /// Starts Direct3D 12 on WARP, Windows' software device, instead of the GPU, so tests run the same on any Windows
    /// machine. For tests.
    /// </summary>
    internal bool UseWarp { get; init; }

    /// <summary>
    /// With <see cref="EnableValidation"/>, also has Direct3D 12 check on the GPU how shaders use what they're given,
    /// such as a texture sampled while it rests where only compute may use it. Much slower. For tests.
    /// </summary>
    internal bool CheckOnGpu { get; init; }

    /// <summary>How many texels across each of the sun's cascade maps starts: 1024, 2048 or 4096. See <see cref="RenderSettings.ShadowResolution"/>.</summary>
    public int ShadowResolution { get; init; } = 2048;

    /// <summary>How large the scene starts out drawn against the window, from 0.5 to 2. See <see cref="RenderSettings.RenderScale"/>.</summary>
    public float RenderScale { get; init; } = 1f;

    /// <summary>What anti-aliases the scene and, below a render scale of 1, upscales it. See <see cref="RenderSettings.Upscaler"/>.</summary>
    public Upscaler Upscaler { get; init; } = Upscaler.Taa;

    /// <summary>
    /// Keeps how each pipeline was made, so <see cref="RendererAssets.ReloadShaders"/> can build the ones that use a
    /// changed shader again while the game runs. For development; it costs a little memory per pipeline.
    /// </summary>
    public bool LiveShaders { get; init; }

    /// <summary>
    /// A file to keep the pipelines the driver builds in, so the next start builds them faster. It's read when the
    /// renderer starts and written when it's disposed. A file from another GPU or driver is ignored. Null keeps none.
    /// </summary>
    public string? PipelineCacheFile { get; init; }
}

/// <summary>How many light probes follow the camera, and so how much ground they cover and how much they cost.</summary>
public enum ProbeQuality
{
    /// <summary>Four cascades of 16 × 8 × 16 probes.</summary>
    Low,

    /// <summary>Four cascades of 24 × 12 × 24 probes.</summary>
    Medium,

    /// <summary>Four cascades of 32 × 16 × 32 probes.</summary>
    High
}

/// <summary>How many of the screen's pixels trace their reflection each frame.</summary>
public enum ReflectionResolution
{
    /// <summary>
    /// One pixel in four traces a reflection, a different one each frame, and the pixels between take theirs from the
    /// traced ones round them on the same surface. Anti-aliasing blends the frames into a full picture.
    /// </summary>
    Half,

    /// <summary>Every pixel traces its own reflection every frame.</summary>
    Full
}

/// <summary>How many of the screen's pixels sum the point and spot lights' diffuse light each frame.</summary>
public enum LocalLightResolution
{
    /// <summary>Every pixel works out every light that reaches it.</summary>
    Full,

    /// <summary>
    /// One pixel in four sums the lights' diffuse light, and the pixels beside it that face the same way and are lit
    /// at the same place, or on the same surface right next to it, take its sum. A pixel with none beside it sums its
    /// own, as every pixel of a curved or normal-mapped surface does. It takes effect on plain matte surfaces while
    /// specular light is off, as a highlight is each pixel's own, and leaves out the sheen such a surface keeps where
    /// the view and a light both skim it.
    /// </summary>
    Half
}

/// <summary>How many of the screen's pixels work out their ambient occlusion each frame.</summary>
public enum OcclusionResolution
{
    /// <summary>
    /// One pixel in four works out its occlusion, a different one each frame, and the pixels between take theirs from
    /// the ones round them at the same depth. Anti-aliasing blends the frames into a full picture.
    /// </summary>
    Half,

    /// <summary>Every pixel works out its own occlusion every frame.</summary>
    Full,

    /// <summary>
    /// One pixel in sixteen works out its occlusion, a different one each frame, and the pixels between take theirs
    /// from the ones round them at the same depth. The cheapest, and soft: it suits wide, gentle occlusion, and thin
    /// things lose theirs. It needs the average over the last frames, or anti-aliasing, to blend the frames. It comes
    /// last so the others keep their numbers.
    /// </summary>
    Quarter
}

/// <summary>How long one render pass took on the GPU.</summary>
public readonly record struct GpuPassTime(string Name, double Milliseconds);

/// <summary>
/// How many times the GPU ran each kind of shader in one render pass. Unlike the time, it is exact: a pass whose work
/// is skipped runs none, and one that still runs counts every shader, even those that leave at once.
/// </summary>
public readonly record struct GpuPassWork(string Name, ulong VertexShaders, ulong FragmentShaders, ulong ComputeShaders)
{
    /// <summary>Every shader the pass ran, of any kind.</summary>
    public ulong Shaders => VertexShaders + FragmentShaders + ComputeShaders;
}

/// <summary>What kind of GPU draws the game, as the driver says.</summary>
public enum GpuKind
{
    /// <summary>Not known yet, or a kind the driver didn't name.</summary>
    Unknown,

    /// <summary>A graphics card of its own, with its own memory: the fastest kind.</summary>
    Discrete,

    /// <summary>Built into the processor, sharing the computer's memory, as in most laptops.</summary>
    Integrated,

    /// <summary>A virtual machine's GPU, or the processor drawing in software: the slowest kind.</summary>
    Virtual,
}

/// <summary>How the GPU weighs this game's work against other programs drawing at the same time.</summary>
public enum GpuPriority
{
    /// <summary>The same as every other program. The default.</summary>
    Normal,

    /// <summary>
    /// Ahead of other programs' work, where the driver allows it, so the game keeps its frame rate while another
    /// game or a video shares the GPU. Those programs, and the desktop, get less of it.
    /// </summary>
    High,
}

/// <summary>The GPU the renderer draws with.</summary>
/// <param name="Name">The name the driver gives it, such as "NVIDIA GeForce RTX 4060 Ti".</param>
/// <param name="Kind">Whether it's a card of its own, built into the processor or virtual.</param>
/// <param name="MemoryBytes">
/// The size of its largest memory heap of its own. On an integrated GPU this is a share of the computer's memory.
/// </param>
/// <param name="CanTrace">
/// Whether it traces rays, with ray queries turned on for the device. Nothing requires it: a GPU that can't, or
/// <see cref="RendererOptions.DisableRayTracing"/>, just draws without tracing. <see cref="Renderer.NoTraceReason"/>
/// says why not.
/// </param>
/// <param name="Backend">
/// The GPU library the renderer draws with: <see cref="GpuBackend.Vulkan"/> or <see cref="GpuBackend.Direct3D12"/> on
/// the desktop, <see cref="GpuBackend.WebGpu"/> in the browser.
/// </param>
public readonly record struct GpuInfo(string Name, GpuKind Kind, long MemoryBytes, bool CanTrace, GpuBackend Backend)
{
    /// <summary>
    /// Why it can't show <see cref="DebugView.Wireframe"/>, which draws triangles as lines, such as "no
    /// fillModeNonSolid", or null when it can. WebGPU never can: it has no such mode.
    /// </summary>
    public string? NoWireframeReason { get; init; }

    /// <summary>
    /// The driver's version, for a crash report: as Windows gives it on Direct3D 12, such as <c>32.0.15.6094</c>, and as
    /// the driver writes it itself on Vulkan, such as <c>560.94</c>. Empty when it can't be told, as in a browser.
    /// </summary>
    public string DriverVersion { get; init; } = "";
}
