using System.Numerics;
using Super;

namespace Gallery;

/// <summary>
/// The Gallery's camera. It tours the rooms on its own; F lets you fly it with WASD, Q and E and the mouse, and F again
/// goes back to the tour.
/// </summary>
internal sealed class GalleryCamera(Input input)
{
    private const float FlySpeed = 4f;
    private const float TurnPerPixel = 0.0025f;

    private readonly FlyCamera _fly = new() { FieldOfView = 1f, LooksAhead = 1f };
    private bool _flying;

    /// <summary>
    /// Turns flying on and off with F, and flies one tick of <paramref name="tickSeconds"/>. Gives the camera for this
    /// tick: where it flies, or the tour's shot at <paramref name="seconds"/>.
    /// </summary>
    public Camera Update(Tour tour, float seconds, float tickSeconds)
    {
        if (input.Pressed(Key.F))
        {
            _flying = !_flying;
            if (_flying)
            {
                // Take over from wherever the tour is, looking the same way.
                var shot = tour.At(seconds);
                var look = Vector3.Normalize(shot.Target - shot.Position);
                _fly.Position = shot.Position;
                _fly.Yaw = MathF.Atan2(-look.X, -look.Z);
                _fly.Pitch = MathF.Asin(look.Y);
            }
        }

        input.Mouse.Locked = _flying;
        if (!_flying)
        {
            return tour.At(seconds);
        }

        _fly.Turn(input.Mouse.Delta * TurnPerPixel);
        _fly.Move(new Vector3(Axis(Key.D, Key.A), Axis(Key.E, Key.Q), Axis(Key.W, Key.S)) * FlySpeed, tickSeconds);
        _fly.Update();
        return _fly.Current;
    }

    private float Axis(Key positive, Key negative) =>
        (input.Down(positive) ? 1f : 0f) - (input.Down(negative) ? 1f : 0f);
}
