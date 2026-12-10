using System.Numerics;
using Super;

namespace Reef;

/// <summary>Where a fish starts: its place, its velocity, its kind and school, and how far into a stroke it is.</summary>
internal readonly record struct StartingFish(Vector3 Position, Vector3 Velocity, int Species, int School, float Phase)
{
    /// <summary>
    /// Every fish in <paramref name="settings"/>, each school gathered round a spot in the open water, numbered across
    /// the species, and how many schools that makes.
    /// </summary>
    public static (StartingFish[] Fish, int Schools) Place(ReefSettings settings, RandomStream stream)
    {
        var fish = new List<StartingFish>();
        int firstSchool = 0;
        var species = settings.Species;
        for (int kind = 0; kind < species.Count; kind++)
        {
            var details = species[kind];
            var centers = new Vector3[details.Schools];
            for (int i = 0; i < centers.Length; i++)
            {
                var spot = stream.InsideCircle(settings.Radius * 0.7f);
                centers[i] = new Vector3(spot.X, stream.Between(8f, settings.SurfaceHeight - 8f), spot.Y);
            }

            for (int i = 0; i < details.Count; i++)
            {
                int school = i % details.Schools;
                var position = centers[school] + stream.InsideSphere(MathF.Cbrt(details.Count / (float)details.Schools) * details.Personal * 1.2f);
                position.Y = Math.Clamp(position.Y, Seabed.Height(position.X, position.Z) + 1f, settings.SurfaceHeight - 1f);
                var velocity = stream.Direction3D() * details.MinSpeed;
                fish.Add(new StartingFish(position, velocity, kind, firstSchool + school, stream.Angle()));
            }

            firstSchool += details.Schools;
        }

        return (fish.ToArray(), firstSchool);
    }
}
