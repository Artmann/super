using System.Globalization;
using static Rendition.SettingsMix;

namespace Rendition;

/// <summary>
/// Motion blur, in <see cref="LensSettings.MotionBlur"/>: what moves fast on screen streaks along its motion, as a film
/// camera's shutter blurs it, whether the thing moved or the camera turned. Left at zero, it's on with a half-open
/// shutter, as film is shot. See docs/rendering.md.
/// </summary>
public struct MotionBlurSettings
{
    /// <summary>The shutter angle when <see cref="ShutterAngle"/> is 0: open for half of each frame, as film is shot.</summary>
    public const float DefaultShutterAngle = 180f;

    /// <summary>
    /// How long the shutter stays open, in degrees of a turn per frame, from 0 to 360: 180, the default, streaks a
    /// thing over half the distance it moves in a frame, 360 over all of it, and 90 over a quarter for a crisper,
    /// more nervous look. 0 means the default.
    /// </summary>
    public float ShutterAngle;

    /// <summary>Turns motion blur off for this view, such as for a menu or a game that wants every frame sharp.</summary>
    public bool Off;

    /// <summary>
    /// Leaves the camera's own motion out, so only things that move by themselves streak and turning the camera keeps
    /// the picture sharp. Some players find blur from turning tiring, so games often offer this as a setting.
    /// </summary>
    public bool ObjectsOnly;

    /// <summary>Whether <see cref="Check"/> would accept these settings, without throwing.</summary>
    public readonly bool IsValid => ShutterAngle is >= 0f and <= 360f;

    /// <summary>Throws unless the shutter angle is from 0 to 360.</summary>
    public readonly void Check(string paramName)
    {
        if (!IsValid)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The motion blur's shutter angle must be from 0 to 360 degrees, with 0 for the default of 180, but it is {ShutterAngle}."));
        }
    }

    /// <summary>
    /// The motion blur <paramref name="t"/> of the way from <paramref name="from"/> to <paramref name="to"/>. The shutter
    /// angle mixes evenly, from 180 for one left at 0; turning it off and leaving the camera out change at the halfway
    /// point.
    /// </summary>
    public static MotionBlurSettings Lerp(in MotionBlurSettings from, in MotionBlurSettings to, float t)
    {
        var near = t < 0.5f ? from : to;
        return new MotionBlurSettings
        {
            ShutterAngle = Mix(Or(from.ShutterAngle, DefaultShutterAngle), Or(to.ShutterAngle, DefaultShutterAngle), t),
            Off = near.Off,
            ObjectsOnly = near.ObjectsOnly,
        };
    }
}
