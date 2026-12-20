using System.Globalization;
using System.Numerics;
using Rendition;
using Rendition.Passes;

namespace Super;

/// <summary>
/// Where a <see cref="Shot"/>'s lens is focused: on a subject, at its distance along the camera's view, and then on
/// others as the focus pulls from one to the next. A pull moves evenly in dioptres, one over the distance, as a focus
/// ring turns, so it lingers on the far subject instead of rushing past what lies between.
/// </summary>
internal sealed class ShotFocus
{
    private readonly Func<Vector3> _subject;
    private readonly float _aperture;
    private readonly float _focalLength;
    private readonly List<(float At, float Seconds, Func<Vector3> Subject, Easing Easing)> _pulls = [];

    public ShotFocus(Func<Vector3> subject, float aperture, float focalLength)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (!(aperture > 0f) || !float.IsFinite(aperture))
        {
            throw new ArgumentOutOfRangeException(
                nameof(aperture),
                string.Create(CultureInfo.InvariantCulture, $"A shot's aperture must be an f-number above 0, but it is {aperture}."));
        }

        if (!(focalLength >= 0f) || !float.IsFinite(focalLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(focalLength),
                string.Create(CultureInfo.InvariantCulture, $"A shot's focal length must be 0 for the default or above 0 millimetres, but it is {focalLength}."));
        }

        _subject = subject;
        _aperture = aperture;
        _focalLength = focalLength;
    }

    /// <summary>Pulls the focus to another subject, starting <paramref name="at"/> seconds into a shot of <paramref name="shot"/> seconds.</summary>
    public void Pull(float at, float seconds, Func<Vector3> subject, Easing easing, float shot)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (!(at >= 0f) || !float.IsFinite(at))
        {
            throw new ArgumentOutOfRangeException(
                nameof(at),
                string.Create(CultureInfo.InvariantCulture, $"A focus pull must start from 0 seconds into the shot, but it starts at {at}."));
        }

        if (!(seconds > 0f) || !float.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds),
                string.Create(CultureInfo.InvariantCulture, $"A focus pull must last more than 0 seconds, but it lasts {seconds}."));
        }

        if (at + seconds > shot)
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds),
                string.Create(CultureInfo.InvariantCulture, $"A focus pull must end within the shot's {shot} seconds, but it ends at {at + seconds}."));
        }

        // In the order they start, whatever order they're added in, so each pulls from where the one before left off.
        int after = _pulls.FindLastIndex(pull => pull.At <= at);
        _pulls.Insert(after + 1, (at, seconds, subject, easing));
    }

    /// <summary>The lens <paramref name="seconds"/> into the shot, through <paramref name="camera"/>.</summary>
    public LensSettings At(float seconds, Camera camera)
    {
        float focalLength = ThinLens.FocalLength(_focalLength);
        float dioptres = 1f / Along(_subject(), camera, focalLength);
        foreach (var (at, length, subject, easing) in _pulls)
        {
            if (seconds <= at)
            {
                break;
            }

            float amount = Ease.Apply(easing, MathF.Min((seconds - at) / length, 1f));
            dioptres = float.Lerp(dioptres, 1f / Along(subject(), camera, focalLength), amount);
        }

        return new LensSettings { FocusDistance = 1f / dioptres, Aperture = _aperture, FocalLength = _focalLength };
    }

    // How far the subject is along the camera's view, held just beyond the lens, where a thin lens can focus.
    private static float Along(Vector3 subject, Camera camera, float focalLength)
    {
        var forward = Vector3.Normalize(camera.Target - camera.Position);
        return MathF.Max(Vector3.Dot(subject - camera.Position, forward), focalLength / 1000f + 0.01f);
    }
}
