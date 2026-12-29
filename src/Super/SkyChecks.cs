using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Refuses sky settings the renderer can't draw, for <see cref="ViewSurroundings.Sky"/>.</summary>
internal static class SkyChecks
{
    private const float MaxSkyExposure = 20f;

    public static void Check(in SkySettings settings)
    {
        CheckSkyLight(settings);
        CheckSkyBodies(settings);
        CheckClouds(settings);
        RefuseBadFog(settings.Fog, nameof(settings));
    }

    private static void CheckSkyLight(in SkySettings settings)
    {
        if (settings.Brightness < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), settings.Brightness, "The sky's brightness can't be negative.");
        }

        if (settings.HazeStart < 0f || settings.HazeEnd < settings.HazeStart)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                $"The haze must start at zero or further and end no nearer than it starts, but it runs from {settings.HazeStart} to {settings.HazeEnd} metres.");
        }

        float turbidity = settings.Turbidity;
        if (!(turbidity == 0f || turbidity is >= SkySettings.MinTurbidity and <= SkySettings.MaxTurbidity))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The sky's turbidity must be 0 for the gradient sky, or from {SkySettings.MinTurbidity} to {SkySettings.MaxTurbidity} for a clear one, but it is {turbidity}."));
        }
    }

    // The moon, the stars and a photographed sky's turn and exposure.
    private static void CheckSkyBodies(in SkySettings settings)
    {
        if (!(float.IsFinite(settings.Moon.X) && float.IsFinite(settings.Moon.Y) && float.IsFinite(settings.Moon.Z))
            || !float.IsFinite(settings.StarRotation))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The moon's direction and the stars' rotation must be numbers, but they are {settings.Moon} and {settings.StarRotation}."));
        }

        if (!float.IsFinite(settings.Rotation) || !(settings.Exposure is >= -MaxSkyExposure and <= MaxSkyExposure))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The sky image's rotation must be a number and its exposure from {-MaxSkyExposure} to {MaxSkyExposure} stops, but they are {settings.Rotation} and {settings.Exposure}."));
        }
    }

    // The clouds' cover, thickness, height and wind.
    private static void CheckClouds(in SkySettings settings)
    {
        if (settings.Clouds is not { } clouds)
        {
            return;
        }

        bool fractions = clouds.Coverage is >= 0f and <= 1f && clouds.Cirrus is >= 0f and <= 1f;
        bool density = clouds.Density is >= 0f and <= CloudSettings.MaxDensity;
        bool altitude = clouds.Altitude is >= 0f and <= CloudSettings.MaxAltitude;
        bool thickness = clouds.Thickness == 0f || clouds.Thickness is >= CloudSettings.MinThickness and <= CloudSettings.MaxThickness;
        bool wind = float.IsFinite(clouds.Wind.X) && float.IsFinite(clouds.Wind.Y);
        if (!(fractions && density && altitude && thickness && wind))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The clouds' coverage and cirrus must be from 0 to 1, their density from 0 to {CloudSettings.MaxDensity}, their altitude from 0 to {CloudSettings.MaxAltitude} metres, their thickness 0 or from {CloudSettings.MinThickness} to {CloudSettings.MaxThickness} metres and their wind a number, but they are {clouds.Coverage}, {clouds.Cirrus}, {clouds.Density}, {clouds.Altitude}, {clouds.Thickness} and {clouds.Wind}."));
        }
    }

    private static void RefuseBadFog(in FogSettings fog, string paramName)
    {
        RefuseBelowZero(fog.Density, "density", "per metre");
        RefuseBelowZero(fog.Falloff, "falloff", "per metre, and 0 is fog of one density at every height");
        RefuseBelowZero(fog.SunScatter, "sun scatter", "and 0 gives no glow towards the sun");
        if (!float.IsFinite(fog.Height))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(CultureInfo.InvariantCulture, $"The fog's height must be a number of metres, but it is {fog.Height}."));
        }

        if (!(MathF.Abs(fog.Anisotropy) <= FogSettings.MaxAnisotropy))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The fog's anisotropy must be from -0.9 to 0.9, where 0 scatters light evenly and more scatters it onwards, but it is {fog.Anisotropy}."));
        }

        RefuseBelowZero(fog.VolumetricDistance, "volumetric distance", "in metres, and 0 is the plain fog only");
        if (!(fog.Scattering is >= 0f and <= 1f))
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The fog's scattering must be from 0, which leaves what's behind it sharp, to 1, but it is {fog.Scattering}."));
        }

        void RefuseBelowZero(float value, string name, string unit)
        {
            if (!(float.IsFinite(value) && value >= 0f))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    string.Create(CultureInfo.InvariantCulture, $"The fog's {name} must be 0 or more, {unit}, but it is {value}."));
            }
        }
    }
}
