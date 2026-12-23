using System.Numerics;

namespace Super;

/// <summary>A moving world target filtered once per tick for one character's gaze.</summary>
public sealed class GazeTracker(Gaze gaze)
{
    private Vector3? _target;

    /// <summary>Forget the previous target after a cut or teleport.</summary>
    public void Reset() => _target = null;

    /// <summary>Follow a world point with an exponential response. Zero smoothing follows immediately.</summary>
    public void Track(AnimationPose pose, Matrix4x4 model, Vector3 target, float seconds, float smoothing = 0.1f,
        float weight = 1, float maxAngle = MathF.PI)
    {
        if (!(seconds >= 0 && smoothing >= 0) || !float.IsFinite(seconds + smoothing + target.LengthSquared()) ||
            !Matrix4x4.Invert(model, out var inverse))
        {
            throw new ArgumentException("Use a finite target, invertible transform and nonnegative times.");
        }

        float amount = smoothing == 0 ? 1 : 1 - MathF.Exp(-seconds / smoothing);
        var filtered = Vector3.Lerp(_target ?? target, target, amount);
        pose.Look(gaze, Vector3.Transform(filtered, inverse), weight, maxAngle);
        _target = filtered;
    }
}
