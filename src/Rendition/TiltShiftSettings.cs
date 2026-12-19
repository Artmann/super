using System.Globalization;
using static Rendition.SettingsMix;

namespace Rendition;

/// <summary>
/// The miniature look of a tilt-shift lens, in <see cref="LensSettings.TiltShift"/>: a band across the picture stays
/// sharp and the blur grows above and below it, so a town seen from above looks like a model on a table. It goes by
/// height on the screen, not by depth. Left at zero, it's off. See docs/rendering.md.
/// </summary>
public struct TiltShiftSettings
{
    /// <summary>The band's height when <see cref="Width"/> is 0: a fifth of the picture.</summary>
    public const float DefaultWidth = 0.2f;

    /// <summary>
    /// How blurred the top and bottom of the picture are, as a share of its height: 0.01 blurs them by a hundredth of
    /// the height. The blur grows evenly from the band's edges and reaches this at the top and bottom when the band is
    /// in the middle. 0, the default, turns the tilt-shift off.
    /// </summary>
    public float Blur;

    /// <summary>Where the band is, from -0.5 at the bottom of the picture to 0.5 at the top. 0 is the middle.</summary>
    public float Center;

    /// <summary>How high the sharp band is, as a share of the picture's height, under 1. 0 means the default of 0.2.</summary>
    public float Width;

    /// <summary>Whether the tilt-shift is on: whether it has a blur.</summary>
    public readonly bool IsOn => Blur > 0f;

    /// <summary>Whether <see cref="Check"/> would accept these settings, without throwing.</summary>
    public readonly bool IsValid =>
        float.IsFinite(Blur) && Blur >= 0f && Center is >= -0.5f and <= 0.5f && Width is >= 0f and < 1f;

    /// <summary>Throws unless the blur is 0 or more, the centre is from -0.5 to 0.5 and the width from 0 to under 1.</summary>
    public readonly void Check(string paramName)
    {
        if (!(float.IsFinite(Blur) && Blur >= 0f))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(CultureInfo.InvariantCulture, $"The tilt-shift blur must be 0 or more, a share of the picture's height, but it is {Blur}."));
        }

        if (!(Center is >= -0.5f and <= 0.5f))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(CultureInfo.InvariantCulture, $"The tilt-shift band's centre must be from -0.5 at the bottom to 0.5 at the top, but it is {Center}."));
        }

        if (!(Width is >= 0f and < 1f))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(CultureInfo.InvariantCulture, $"The tilt-shift band's width must be from 0 to under 1 of the picture's height, but it is {Width}."));
        }
    }

    /// <summary>
    /// The tilt-shift <paramref name="t"/> of the way from <paramref name="from"/> to <paramref name="to"/>. The blur
    /// mixes evenly. The band moves and widens only between two tilt-shifts; easing into or out of one keeps the band
    /// of the one that's on, so it doesn't slide in from the middle.
    /// </summary>
    public static TiltShiftSettings Lerp(in TiltShiftSettings from, in TiltShiftSettings to, float t)
    {
        var band = (from.IsOn, to.IsOn) switch
        {
            (true, true) => (Center: Mix(from.Center, to.Center, t), Width: Mix(Or(from.Width, DefaultWidth), Or(to.Width, DefaultWidth), t)),
            (false, true) => (to.Center, to.Width),
            (true, false) => (from.Center, from.Width),
            _ => t < 0.5f ? (from.Center, from.Width) : (to.Center, to.Width),
        };

        return new TiltShiftSettings { Blur = Mix(from.Blur, to.Blur, t), Center = band.Center, Width = band.Width };
    }
}
