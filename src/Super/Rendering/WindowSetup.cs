namespace Super;

/// <summary>What a game window is opened with: its title and size, and how it shows.</summary>
/// <param name="Title">The window's title.</param>
/// <param name="Width">The window's width, in the screen's units.</param>
/// <param name="Height">The window's height, in the screen's units.</param>
internal sealed record WindowSetup(string Title, int Width, int Height)
{
    /// <summary>For a screenshot, a recording, a profile or a bake: nobody sees it, and it keeps the size asked for.</summary>
    public bool Hidden { get; init; }

    /// <summary>Whether the renderer runs under the Vulkan validation layers.</summary>
    public bool Validate { get; init; }

    /// <summary>Opens the window filling the screen. A hidden window ignores it.</summary>
    public bool Maximized { get; init; }

    /// <summary>Opens the window with no title bar or border. A hidden window ignores it.</summary>
    public bool Borderless { get; init; }

    /// <summary>
    /// A window of another program to open inside, as <c>--parent-window</c> asks, or zero for a window of its own.
    /// Only on Windows, and a hidden window ignores it.
    /// </summary>
    public nint ParentWindow { get; init; }

    /// <summary>Draws without tracing rays, as on a GPU that can't, as <c>--no-trace</c> asks.</summary>
    public bool NoRayTracing { get; init; }

    /// <summary>How the GPU weighs the game's work against other programs'. See <see cref="GameOptions.GpuPriority"/>.</summary>
    public Rendition.GpuPriority GpuPriority { get; init; }

    /// <summary>The backend <c>--gpu</c> asked for, which wins over the graphics profile's, or null when it wasn't given.</summary>
    public Rendition.GpuBackend? Gpu { get; init; }

    /// <summary>
    /// The backends the renderer will try, in order, from <see cref="Rendition.GpuBackends.Order"/>. GLFW is started on
    /// Vulkan's loader only when Vulkan is first, and only refuses to start without Vulkan when there's nothing after it.
    /// </summary>
    public IReadOnlyList<Rendition.GpuBackend> Backends { get; init; } = [Rendition.GpuBackend.Vulkan];

    /// <summary>
    /// The player's user data folder, where <c>auto</c> keeps its <see cref="Rendition.BackendRecord"/>, or null for a
    /// run nobody plays, such as a screenshot, which neither reads nor writes it.
    /// </summary>
    public string? BackendRecordFolder { get; init; }

    /// <summary>Where the renderer keeps the pipelines it builds between runs, or null to keep none.</summary>
    public string? PipelineCacheFile { get; init; }
}
