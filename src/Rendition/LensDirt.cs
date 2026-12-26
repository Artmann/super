namespace Rendition;

/// <summary>
/// Smudges and dust on the lens, in <see cref="LensSettings.Dirt"/>, which the glow of a bright light behind them lights
/// up. <paramref name="Texture"/> is black where the glass is clean, and covers the whole picture, with the longer way
/// cropped to keep its shape. <paramref name="Strength"/> runs from 0, none: at 1 the texture's white parts add as much
/// light as the glow behind them holds. 0.5 is a dusty lens; higher is dirtier. Left at zero, the lens is clean.
/// </summary>
public readonly record struct LensDirt(TextureHandle? Texture, float Strength)
{
    /// <summary>
    /// The dirt <paramref name="t"/> of the way from <paramref name="from"/> to <paramref name="to"/>. Two different
    /// textures cross through none, as two colour tables do.
    /// </summary>
    public static LensDirt Lerp(in LensDirt from, in LensDirt to, float t) =>
        new((t < 0.5f ? from : to).Texture, SettingsMix.Cross(from.Texture == to.Texture, from.Strength, to.Strength, t));

    // The dirt is lit by the glow, so it goes with it. Dirt that doesn't show is none.
    internal LensDirt Without(RenderEffects off) =>
        (off & RenderEffects.Bloom) != 0 || Texture is null || !(Strength > 0f) ? default : this;
}
