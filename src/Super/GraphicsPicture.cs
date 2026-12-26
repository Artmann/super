using Rendition;

namespace Super;

/// <summary>The finish on the whole picture: glow, exposure, focus, corners, grain, sharpening, colour grade and screen effects.</summary>
public sealed class GraphicsPicture
{
    /// <summary>The glow round bright things, such as lamps, flames and the sun on water.</summary>
    public bool Bloom { get; set; } = true;

    /// <summary>
    /// The smudges and dust on the lens set with <see cref="LensSettings.Dirt"/>, which the glow lights up. Off, the
    /// lens is clean, as it is with <see cref="Bloom"/> off. It costs two reads a pixel while there is dirt, so
    /// <see cref="Graphics.Fastest"/>, which has no glow, leaves it on.
    /// </summary>
    public bool LensDirt { get; set; } = true;

    /// <summary>
    /// Metering the picture for <see cref="PostSettings.AutoExposure"/>, so the brightness follows what the
    /// camera sees, as an eye does. Off, the fixed <see cref="PostSettings.Exposure"/> sets it, as for a view
    /// that never asked. It costs a pass over the frame, so <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool AutoExposure { get; set; } = true;

    /// <summary>
    /// Blurring what's nearer or further than <see cref="LensSettings.FocusDistance"/>, as a camera lens does,
    /// for views whose <see cref="LensSettings.Aperture"/> opens the lens. Off, everything is sharp, as for a
    /// view that never asked. It costs a few passes at half size, so <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool DepthOfField { get; set; } = true;

    /// <summary>
    /// Streaking what moves fast along its motion, as a film camera's shutter does, set with
    /// <see cref="LensSettings.MotionBlur"/>. Off, every frame is sharp, which some players prefer, so a game can offer it
    /// as a setting. It costs a few passes, most of them over small tiles, so <see cref="Graphics.Fastest"/> and
    /// <see cref="GraphicsQuality.Low"/> turn it off.
    /// </summary>
    public bool MotionBlur { get; set; } = true;

    /// <summary>
    /// The darkening towards the picture's corners set with <see cref="PostSettings.Vignette"/>. Off, the corners are as
    /// bright as the middle. <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool Vignette { get; set; } = true;

    /// <summary>
    /// The film grain set with <see cref="PostSettings.Grain"/>. Off, the picture is clean. <see cref="Graphics.Fastest"/>
    /// turns it off.
    /// </summary>
    public bool Grain { get; set; } = true;

    /// <summary>Final quantization dither, independent of film grain and retro dithering.</summary>
    public bool Dither { get; set; } = true;

    /// <summary>
    /// The sharpening set with <see cref="PostSettings.Sharpen"/>, which wins back the detail anti-aliasing softens. Off,
    /// the finish pass skips it. <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool Sharpening { get; set; } = true;

    /// <summary>
    /// The colour grade set in <see cref="PostSettings"/>: contrast, saturation, lift, gain, white balance, the channel
    /// mixer, the hue shift, the shadow, midtone and highlight tints and split toning. Off, they're all neutral. The
    /// exposure, the bloom and the tonemapper with its look stay, as the picture needs them. It costs almost nothing, so
    /// <see cref="Graphics.Fastest"/> leaves it on.
    /// </summary>
    public bool ColorGrading { get; set; } = true;

    /// <summary>
    /// The artist's colour table set with <see cref="ColorGrade.Lut"/>. Off, the picture is as if the view named none.
    /// It is baked into the grade's own table, so it costs nothing a frame and <see cref="Graphics.Fastest"/> leaves it on.
    /// </summary>
    public bool ColorLut { get; set; } = true;

    /// <summary>
    /// The colour fringes set with <see cref="Rendition.ScreenEffects.ChromaticAberration"/>. Off, the picture is read once a pixel
    /// instead of three times, so <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool ChromaticAberration { get; set; } = true;

    /// <summary>
    /// The blur at speed set with <see cref="Rendition.ScreenEffects.SpeedBlur"/>. Off, the picture is read once a pixel instead of
    /// sixteen times while it shows, so <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool SpeedBlur { get; set; } = true;

    /// <summary>
    /// The flashes set with <see cref="Rendition.ScreenEffects.Flash"/>. Turn it off for a player who is sensitive to flashing
    /// light; the fade stays. It costs nothing, so <see cref="Graphics.Fastest"/> leaves it on.
    /// </summary>
    public bool Flashes { get; set; } = true;

    /// <summary>
    /// All of <see cref="Rendition.ScreenEffects"/> but the fade: the fringes, the speed blur, the flash, the edge tints, the loss
    /// of colour and the paper. Off, the picture is as if the game set none of them; the fade stays, as a game uses it to
    /// say something. <see cref="Graphics.Fastest"/> leaves it on and turns off the two that cost time.
    /// </summary>
    public bool ScreenEffects { get; set; } = true;

    /// <summary>
    /// The glints from the sun and the lights a game names, set with <see cref="ViewLights.LensFlare"/>. Off, its passes
    /// don't run. It costs little, but <see cref="Graphics.Fastest"/> turns it off.
    /// </summary>
    public bool LensFlare { get; set; } = true;

    /// <summary>
    /// The oil-paint look set with <see cref="ViewEffects.Paint"/>. Off, its passes don't run and the picture is left
    /// unpainted. While a game paints the whole picture it takes a good share of the GPU frame, so <see cref="GraphicsQuality.Low"/> and
    /// <see cref="Graphics.Fastest"/> turn it off.
    /// </summary>
    public bool Paint { get; set; } = true;

    /// <summary>
    /// The big pixels, fewer shades and dots set with a <see cref="ArtLook"/>'s <see cref="ArtLook.Retro"/>. Off, the picture
    /// keeps its own pixels and every shade. It is a few sums in the finish pass, so <see cref="Graphics.Fastest"/>
    /// leaves it on.
    /// </summary>
    public bool Retro { get; set; } = true;

    /// <summary>Takes every setting from <paramref name="other"/>.</summary>
    internal void CopyFrom(GraphicsPicture other)
    {
        Bloom = other.Bloom;
        LensDirt = other.LensDirt;
        AutoExposure = other.AutoExposure;
        DepthOfField = other.DepthOfField;
        MotionBlur = other.MotionBlur;
        Vignette = other.Vignette;
        Grain = other.Grain;
        Dither = other.Dither;
        Sharpening = other.Sharpening;
        ColorGrading = other.ColorGrading;
        ColorLut = other.ColorLut;
        ChromaticAberration = other.ChromaticAberration;
        SpeedBlur = other.SpeedBlur;
        Flashes = other.Flashes;
        ScreenEffects = other.ScreenEffects;
        LensFlare = other.LensFlare;
        Paint = other.Paint;
        Retro = other.Retro;
    }
}
