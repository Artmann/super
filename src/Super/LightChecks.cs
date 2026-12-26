using System.Numerics;
using Rendition;

namespace Super;

/// <summary>The rules a view's lights keep. Each throws naming the argument as <c>name</c>.</summary>
internal static class LightChecks
{
    /// <summary>Throws for a mode that isn't Mixed, Realtime or Baked.</summary>
    public static void Mode(LightMode mode, string name)
    {
        // Not Enum.IsDefined: a game checks this every frame for every light, and that allocates.
        if (mode < LightMode.Mixed || mode > LightMode.Baked)
        {
            throw new ArgumentOutOfRangeException(
                name,
                (int)mode,
                $"A light's mode must be Mixed, Realtime or Baked, but it was {(int)mode}.");
        }
    }

    /// <summary>Throws for a point or spot light that can't be drawn, or for one past the most a frame holds.</summary>
    public static void Local(in LocalLight light, int count, string name)
    {
        Mode(light.Mode, name);

        if (count >= LocalLight.MaxPerFrame)
        {
            throw new InvalidOperationException(
                $"A frame can have at most {LocalLight.MaxPerFrame} point and spot lights. Leave out those too far away to see.");
        }

        Reach(light.Range, light.Radius, name);
        Look(light.Position, light.Radiance, light.Volumetric, name);
        Shape(light.Falloff, light.Wrap, name);
    }

    /// <summary>Throws for a light limit that isn't a brightness and a knee.</summary>
    public static void Limit(float most, float knee)
    {
        if (!(most > 0f) || !float.IsFinite(most))
        {
            throw new ArgumentOutOfRangeException(
                nameof(most), most, "The light limit must be more than 0 times a surface's base color.");
        }

        if (!(knee is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(knee), knee, "The light limit's knee must be from 0 to 1.");
        }
    }

    /// <summary>Throws for a daylight fade whose start isn't under its end.</summary>
    public static void DaylightFade(float start, float end)
    {
        if (!(start >= 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "The fade's start must be 0 or more.");
        }

        if (!(end > start) || !float.IsFinite(end))
        {
            throw new ArgumentOutOfRangeException(nameof(end), end, "The fade's end must be more than its start.");
        }
    }

    private static void Shape(LightFalloff? falloff, float wrap, string name)
    {
        if (!(wrap is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(name, wrap, "A light's wrap must be from 0 to 1.");
        }

        if (falloff is not { } drawn)
        {
            return;
        }

        if (!(drawn.FadeStart is >= 0f and <= LightFalloff.MostFadeStart))
        {
            throw new ArgumentOutOfRangeException(
                name, drawn.FadeStart, "A light falloff's fade start must be from 0 to 0.99 of the range.");
        }

        if (!(drawn.Curve > 0f) || !float.IsFinite(drawn.Curve))
        {
            throw new ArgumentOutOfRangeException(name, drawn.Curve, "A light falloff's curve must be more than 0.");
        }

        if (!(drawn.Core >= 0f) || !float.IsFinite(drawn.Core))
        {
            throw new ArgumentOutOfRangeException(name, drawn.Core, "A light falloff's core must be 0 or more.");
        }
    }

    /// <summary>Throws for a spot light with no direction, or with angles that make no cone.</summary>
    public static void Cone(Vector3 direction, float innerAngle, float outerAngle, string name)
    {
        if (!(direction.LengthSquared() > 1e-12f) || !float.IsFinite(direction.LengthSquared()))
        {
            throw new ArgumentException($"A spot light needs a direction to shine in, not {direction}.", name);
        }

        if (!(outerAngle > 0f && outerAngle < MathF.PI / 2f))
        {
            throw new ArgumentOutOfRangeException(
                name, outerAngle, "A spot light's outer angle must be more than 0 and less than π/2 radians.");
        }

        if (!(innerAngle >= 0f && innerAngle <= outerAngle))
        {
            throw new ArgumentOutOfRangeException(
                name, innerAngle, "A spot light's inner angle must be from 0 up to its outer angle.");
        }
    }

    /// <summary>
    /// Adds a spot light's cookie to the frame's <paramref name="cookies"/>. Throws for a roll that isn't a number, and for
    /// one cookie more than a frame can have.
    /// </summary>
    public static void Cookie(in LocalLight light, HashSet<LightCookie> cookies, string name)
    {
        if (!float.IsFinite(light.CookieRoll))
        {
            throw new ArgumentOutOfRangeException(name, light.CookieRoll, "A spot light's cookie roll must be a finite number of radians.");
        }

        if (light.AreaRight == Vector3.Zero && light.Cookie is { } cookie && cookies.Add(cookie) && cookies.Count > LightCookie.MaxPerFrame)
        {
            throw new InvalidOperationException(
                $"A frame's lights can use at most {LightCookie.MaxPerFrame} different cookies, and light {light.Key} brings one more. Make each cookie once and share it.");
        }
    }

    private static void Reach(float range, float radius, string name)
    {
        if (!(range > 0f) || !float.IsFinite(range))
        {
            throw new ArgumentOutOfRangeException(name, range, "A light's range must be more than 0 metres.");
        }

        if (!(radius > 0f && radius < range))
        {
            throw new ArgumentOutOfRangeException(
                name, radius, "A light's radius must be more than 0 metres and less than its range.");
        }
    }

    private static void Look(Vector3 position, Vector3 color, float volumetric, string name)
    {
        if (!float.IsFinite(position.X + position.Y + position.Z))
        {
            throw new ArgumentException($"A light can't be at {position}.", name);
        }

        if (!(volumetric >= 0f) || !float.IsFinite(volumetric))
        {
            throw new ArgumentOutOfRangeException(
                name, volumetric, "A light's volumetric strength must be 0 or more, and 0 leaves it out of the fog.");
        }

        if (!(color.X >= 0f && color.Y >= 0f && color.Z >= 0f) || !float.IsFinite(color.X + color.Y + color.Z))
        {
            throw new ArgumentException($"A light's color can't be negative, but it was {color}.", name);
        }
    }
}
