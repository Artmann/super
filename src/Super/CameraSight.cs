using System.Numerics;
using Super.Ui;

namespace Super;

/// <summary>Questions about what a <see cref="Camera"/> has in its picture, for gameplay code.</summary>
public static class CameraSight
{
    /// <summary>
    /// Whether a point in the world is inside the picture on a screen of this size. It doesn't know about walls: for
    /// that, cast a physics ray.
    /// </summary>
    public static bool CanSee(this Camera camera, Vector3 point, Vector2 screen) => camera.CanSee(point, 0f, screen);

    /// <summary>
    /// Whether any of a ball is inside the picture on a screen of this size. A ball just past a corner of the view can
    /// count as seen, so it errs towards seen.
    /// </summary>
    public static bool CanSee(this Camera camera, Vector3 center, float radius, Vector2 screen)
    {
        var sides = new ViewSides(camera, screen);
        for (int i = 0; i < ViewSides.Count; i++)
        {
            if (ViewSides.Distance(sides[i], center) < -radius)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether any of a box lined up with the axes is inside the picture on a screen of this size. Like the ball, it
    /// errs towards seen at the view's corners.
    /// </summary>
    public static bool CanSee(this Camera camera, Vector3 min, Vector3 max, Vector2 screen)
    {
        var sides = new ViewSides(camera, screen);
        for (int i = 0; i < ViewSides.Count; i++)
        {
            var side = sides[i];
            // The corner furthest into this side: if even that is outside, the whole box is.
            var deepest = new Vector3(side.X >= 0f ? max.X : min.X, side.Y >= 0f ? max.Y : min.Y, side.Z >= 0f ? max.Z : min.Z);
            if (ViewSides.Distance(side, deepest) < 0f)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The square a ball covers on a screen of this size, in pixels with the top left at zero, or null when none of it
    /// is in view. It isn't cut off at the screen's edges, and a ball the camera is inside covers the whole screen.
    /// Use it to put a frame round something.
    /// </summary>
    public static UiRect? ScreenBox(this Camera camera, Vector3 center, float radius, Vector2 screen)
    {
        if (!camera.CanSee(center, radius, screen))
        {
            return null;
        }

        if (Depth(camera, center) < Camera.NearPlane || camera.Pixel(center, screen) is not { } middle)
        {
            return new UiRect(0f, 0f, screen.X, screen.Y);
        }

        float across = camera.PixelsAcross(center, radius, screen);
        return new UiRect(middle.X - across / 2f, middle.Y - across / 2f, across, across);
    }

    /// <summary>
    /// How many pixels wide a ball shows on a screen of this size, whether or not it's in view. Use it to tell when
    /// something is too small to matter.
    /// </summary>
    public static float PixelsAcross(this Camera camera, Vector3 center, float radius, Vector2 screen)
    {
        var shown = camera.Fitted(screen.X / screen.Y);
        float unitsTall = camera.IsOrthographic
            ? shown.Size
            : 2f * MathF.Tan(shown.FieldOfView / 2f) * MathF.Max(Depth(camera, center), Camera.NearPlane);
        return 2f * radius * screen.Y / unitsTall;
    }

    /// <summary>
    /// The angle in radians between where the camera looks and a point: zero straight ahead, a quarter turn to the
    /// side. Use it for a cone of sight narrower than the picture.
    /// </summary>
    public static float Facing(this Camera camera, Vector3 point)
    {
        var toPoint = point - camera.Position;
        if (toPoint == Vector3.Zero)
        {
            return 0f;
        }

        return MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(toPoint), camera.Forward), -1f, 1f));
    }

    // How far in front of the camera a point is, along the way it looks.
    private static float Depth(in Camera camera, Vector3 point) => Vector3.Dot(point - camera.Position, camera.Forward);

    /// <summary>
    /// The six flat sides of what a camera sees, each facing inwards with a direction one unit long, so a point's
    /// distance to a side is how far inside it is.
    /// </summary>
    private readonly struct ViewSides
    {
        internal const int Count = 6;

        private readonly Vector4 _left, _right, _bottom, _top, _near, _far;

        internal ViewSides(in Camera camera, Vector2 screen)
        {
            var seen = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up) * camera.Matrix(screen.X / screen.Y);
            var x = new Vector4(seen.M11, seen.M21, seen.M31, seen.M41);
            var y = new Vector4(seen.M12, seen.M22, seen.M32, seen.M42);
            var z = new Vector4(seen.M13, seen.M23, seen.M33, seen.M43);
            var w = new Vector4(seen.M14, seen.M24, seen.M34, seen.M44);
            _left = Side(w + x);
            _right = Side(w - x);
            _bottom = Side(w + y);
            _top = Side(w - y);
            // Depth is reversed: the near side is where z reaches w, and the far side where it reaches zero.
            _near = Side(w - z);
            _far = Side(z);
        }

        internal Vector4 this[int index] => index switch
        {
            0 => _left,
            1 => _right,
            2 => _bottom,
            3 => _top,
            4 => _near,
            _ => _far,
        };

        internal static float Distance(Vector4 side, Vector3 point) => Vector4.Dot(side, new Vector4(point, 1f));

        // A perspective view has no far side, which shows as a side with no direction. Everything is inside it.
        private static Vector4 Side(Vector4 plane)
        {
            float length = new Vector3(plane.X, plane.Y, plane.Z).Length();
            return length > 1e-6f ? plane / length : new Vector4(0f, 0f, 0f, 1f);
        }
    }
}
