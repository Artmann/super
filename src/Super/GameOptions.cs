using Rendition;

namespace Super;

public sealed class GameOptions
{
    public string Title { get; init; } = "Super";

    /// <summary>
    /// Names the folder the player's <see cref="UserData"/> is kept in, such as "reef". Never
    /// change it once the game ships, or players lose their settings. Left empty, the title is used.
    /// </summary>
    public string? Id { get; init; }
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;

    /// <summary>
    /// Opens the window maximized, filling the screen's work area (the screen without the taskbar), instead of
    /// at <see cref="Width"/> by <see cref="Height"/>. Runs without a window, such as <c>--screenshot</c>, ignore it.
    /// </summary>
    public bool Maximized { get; init; }

    /// <summary>
    /// Opens the window without a title bar or frame. With <see cref="Maximized"/> that fills the work area.
    /// Runs without a window ignore it.
    /// </summary>
    public bool Borderless { get; init; }

    /// <summary>
    /// How many pixels one unit of the interface covers, so 2 makes all of it twice as big.
    /// <c>--ui-scale</c> overrides it. See <see cref="Ui.UiTree.Scale"/>.
    /// </summary>
    public float UiScale { get; init; } = 1f;

    /// <summary>How many times per second Update runs.</summary>
    public int TicksPerSecond { get; init; } = 30;

    /// <summary>
    /// How the game is drawn: vsync, a frame limit, and which effects are on. Ask for
    /// <see cref="Super.Graphics"/> in a constructor to change it while the game runs.
    /// </summary>
    public Graphics Graphics { get; init; } = new();

    /// <summary>
    /// How the GPU weighs the game's work against other programs drawing at the same time. <see cref="GpuPriority.High"/>
    /// keeps the frame rate up while another game or a video shares the GPU, where the driver allows it, and leaves
    /// less of the GPU to them. It's set when the window opens. See "GPU priority" in docs/rendering.md.
    /// </summary>
    public GpuPriority GpuPriority { get; init; }

    /// <summary>
    /// Called when the GPU stops responding while the game is played, just before the game exits with code 1, so it can
    /// write the loss to its own log or crash report. It's the last thing the game runs, on the main thread: keep it
    /// short, and draw nothing. Runs without a window throw <see cref="GpuLostException"/> instead. See "When the GPU
    /// stops responding" in docs/rendering.md.
    /// </summary>
    public Action<GpuLoss>? OnGpuLost { get; init; }

    /// <summary>Picks the random numbers. Left empty, each run gets a new seed and prints it.</summary>
    public int? Seed { get; init; }
}
