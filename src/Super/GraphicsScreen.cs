using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rendition;

namespace Super;

/// <summary>How frames reach the screen: how fast they come, how large the scene is drawn and what smooths its edges.</summary>
public sealed class GraphicsScreen
{
    internal const float DefaultUploadBudget = 2f;
    private const float MinUploadBudget = 0.25f;
    private const float MaxUploadBudget = 33f;

    /// <summary>
    /// Waits for the display before showing each frame, so the picture never tears and the frame rate
    /// stops at the display's, often 60. Off, the default, frames come as fast as the computer can draw
    /// them, and fast movement may tear. <c>--vsync</c> turns it on. Only play in a window follows it:
    /// recordings and profiles always wait for the display, and screenshots never do.
    /// </summary>
    public bool Vsync { get; set; }

    /// <summary>
    /// The most frames drawn in a second, or 0 for no limit. A limit saves power and keeps a
    /// laptop cool, and with vsync off it's how to stop at a steady rate. Only play in a window
    /// is limited; screenshots, recordings and profiles run at their own pace.
    /// </summary>
    public int MaxFramesPerSecond
    {
        get;
        set => field = value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The frame limit can't be negative. Use 0 for no limit.");
    }

    /// <summary>
    /// The most frames drawn in a second while the player is in another window. -1, the default, keeps to
    /// <see cref="MaxFramesPerSecond"/>, and 0 draws nothing until the window has focus again, so the GPU rests. A low
    /// limit, such as 10, saves power and keeps the fans quiet while the game waits in the background. It never draws
    /// faster than <see cref="MaxFramesPerSecond"/>. The game still ticks at its own rate; use
    /// <see cref="WindowInput.HasFocus"/> to pause it.
    /// </summary>
    public int UnfocusedMaxFramesPerSecond
    {
        get;
        set => field = value >= -1
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value,
                "The unfocused frame limit can be -1 to keep to MaxFramesPerSecond, 0 to draw nothing, or a frame rate.");
    } = -1;

    /// <summary>
    /// Draws a frame only when there is a reason to, for a tool or a game that mostly stands still, so the GPU rests
    /// while the picture stays as it is. Off, the default, frames come one after another. On, input, a change to the
    /// window, the interface changing or moving, content still loading and a capture bring frames by themselves, and
    /// the game asks for the rest with <see cref="GameDisplay.Redraw"/>: whatever its own Draw shows differently.
    /// The game still ticks at its own rate meanwhile, and its Draw isn't called. The frame limits hold on top. Only
    /// play in a desktop window follows it. See "Drawing on demand" in docs/rendering.md.
    /// </summary>
    public bool DrawOnDemand { get; set; }

    /// <summary>
    /// How large the scene is drawn against the window, from 0.5 to 2 each way; 1 draws it at the window's
    /// size. At 2 it's drawn with four times the pixels and shrunk to fit, which smooths thin things such as
    /// grass and railings, at about four times the cost of lighting and effects. At 0.5 it's drawn with a
    /// quarter of the pixels and stretched, which is much faster and softer. The interface and screenshots
    /// stay at the window's size. <c>--render-scale</c> sets it from the command line. A change while the
    /// game runs rebuilds the scene's targets before the next frame.
    /// </summary>
    public float RenderScale
    {
        get;
        set => field = SceneScale.Check(value);
    } = 1f;

    /// <summary>
    /// What smooths the scene's edges when <see cref="AntiAliasing"/> is on. <see cref="Upscaler.Taa"/> blends
    /// each frame with the last, at the window's size, so a <see cref="RenderScale"/> below 1 comes back sharper
    /// than a stretch. <see cref="Upscaler.Fsr"/> hands the frame to AMD FSR, which does the same with more care for
    /// thin detail. <see cref="Upscaler.Stretch"/> blends at the scene's size and stretches the result, softer but
    /// a little cheaper. FSR needs amd_fidelityfx_vk.dll next to the game and is used only at a render
    /// scale of 1 or less; otherwise TAA is used. <c>--upscaler</c> sets it from the command line, and
    /// <see cref="Graphics.Fastest"/> uses TAA.
    /// </summary>
    public Upscaler Upscaler { get; set; } = Upscaler.Taa;

    /// <summary>
    /// Milliseconds a frame for sending loaded models and textures to the GPU while they stream in, from 0.25 to 33.
    /// The default, 2, lets hundreds of small meshes made in code land in a few frames while a loading screen keeps
    /// moving. More loads faster and costs frame rate while it does. One item goes each frame however long it takes.
    /// Only play in a window streams; screenshots, recordings and profiles load everything before the first frame.
    /// </summary>
    public float UploadBudget
    {
        get;
        set => field = value is >= MinUploadBudget and <= MaxUploadBudget
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(CultureInfo.InvariantCulture,
                $"The upload budget can be from {MinUploadBudget} to {MaxUploadBudget} milliseconds."));
    } = DefaultUploadBudget;

    /// <summary>Smoothing jagged edges over several frames. Off, edges show their pixels, and nothing blurs as the camera moves.</summary>
    public bool AntiAliasing { get; set; } = true;

    /// <summary>
    /// Which GPU library draws: <see cref="GpuBackend.Auto"/>, the default, <see cref="GpuBackend.Vulkan"/> or
    /// <see cref="GpuBackend.Direct3D12"/>, which only Windows has. A profile writes it as <c>"auto"</c>,
    /// <c>"vulkan"</c> or <c>"d3d12"</c>. It's read when the window opens, so a change takes effect at the next start.
    /// <c>--gpu</c> wins over it.
    /// </summary>
    [JsonConverter(typeof(BackendJson))]
    public GpuBackend Backend { get; set; } = GpuBackend.Auto;

    /// <summary>Whether frames are drawn, as the window has focus or not.</summary>
    internal bool Draws(bool focused) => focused || UnfocusedMaxFramesPerSecond != 0;

    /// <summary>
    /// How many times a second the loop runs, or 0 for no limit, as the window has focus or not. While nothing is
    /// drawn it wakes once a tick, so the game keeps its pace without spinning.
    /// </summary>
    internal int FrameLimit(bool focused, int ticksPerSecond)
    {
        if (!Draws(focused))
        {
            return ticksPerSecond;
        }

        if (focused || UnfocusedMaxFramesPerSecond == -1)
        {
            return MaxFramesPerSecond;
        }

        return MaxFramesPerSecond == 0 ? UnfocusedMaxFramesPerSecond : Math.Min(MaxFramesPerSecond, UnfocusedMaxFramesPerSecond);
    }

    /// <summary>
    /// Takes back vsync, the frame limits and drawing on demand from <paramref name="before"/>, except those
    /// <paramref name="named"/> holds, and takes the backend from <paramref name="profile"/> only when
    /// <paramref name="named"/> holds it, as applying a
    /// profile leaves the backend alone.
    /// </summary>
    internal void KeepGameChoices(GraphicsScreen before, GraphicsScreen profile, IReadOnlySet<string> named)
    {
        if (named.Contains(nameof(Backend)))
        {
            Backend = profile.Backend;
        }

        if (!named.Contains(nameof(Vsync)))
        {
            Vsync = before.Vsync;
        }

        if (!named.Contains(nameof(MaxFramesPerSecond)))
        {
            MaxFramesPerSecond = before.MaxFramesPerSecond;
        }

        if (!named.Contains(nameof(UnfocusedMaxFramesPerSecond)))
        {
            UnfocusedMaxFramesPerSecond = before.UnfocusedMaxFramesPerSecond;
        }

        if (!named.Contains(nameof(DrawOnDemand)))
        {
            DrawOnDemand = before.DrawOnDemand;
        }
    }

    /// <summary>
    /// Takes every setting from <paramref name="other"/> but <see cref="Backend"/>, which is the player's or the game's
    /// choice rather than a quality, so applying a preset keeps it.
    /// </summary>
    internal void CopyFrom(GraphicsScreen other)
    {
        Vsync = other.Vsync;
        MaxFramesPerSecond = other.MaxFramesPerSecond;
        UnfocusedMaxFramesPerSecond = other.UnfocusedMaxFramesPerSecond;
        DrawOnDemand = other.DrawOnDemand;
        RenderScale = other.RenderScale;
        Upscaler = other.Upscaler;
        UploadBudget = other.UploadBudget;
        AntiAliasing = other.AntiAliasing;
    }

    /// <summary>Writes and reads <see cref="Backend"/> by its <c>--gpu</c> name.</summary>
    internal sealed class BackendJson : JsonConverter<GpuBackend>
    {
        public override GpuBackend Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            string given = text is null ? $"a {reader.TokenType.ToString().ToLowerInvariant()}" : $"\"{text}\"";
            return GpuBackends.TryParse(text, out var backend)
                ? backend
                : throw new JsonException($"Backend can be {GpuBackends.Choices}, not {given}.");
        }

        public override void Write(Utf8JsonWriter writer, GpuBackend value, JsonSerializerOptions options) =>
            writer.WriteStringValue(GpuBackends.Name(value));
    }
}
