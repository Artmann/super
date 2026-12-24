using System.Numerics;

namespace Super;

/// <summary>Sends how much of each entity's <see cref="ReverbZone"/> the camera hears.</summary>
internal sealed class ReverbSync(World world, Audio audio)
{
    // This frame's zones, and how much of each the camera hears, kept between frames so a frame makes no garbage.
    private readonly List<ReverbZone> _zones = [];
    private (int Priority, float Weight)[] _weights = new (int, float)[8];

    /// <summary>For a camera at <paramref name="listener"/>, <paramref name="blend"/> of the way to the next tick.</summary>
    public void Sync(Vector3 listener, float blend)
    {
        _zones.Clear();
        foreach (var row in world.Query<ReverbZone>())
        {
            if (WorldFrame.IsHidden(world, row.Entity))
            {
                continue;
            }

            ReverbZone zone = row.First;
            Check(row.Entity, zone);
            if (_weights.Length == _zones.Count)
            {
                Array.Resize(ref _weights, _weights.Length * 2);
            }

            _weights[_zones.Count] = AmbienceZoneWeights.Of(world, row.Entity, listener, blend);
            _zones.Add(zone);
        }

        AmbienceZoneWeights.Mute(_weights.AsSpan(0, _zones.Count));
        ReverbPlaces places = audio.Mix.Places;
        places.Start();
        for (int i = 0; i < _zones.Count; i++)
        {
            places.Hear(_zones[i].Reverb, _zones[i].Amount * _weights[i].Weight);
        }

        places.End();
    }

    private static void Check(Entity entity, ReverbZone zone)
    {
        if (zone.Reverb is null)
        {
            throw new ArgumentException($"Entity {entity.Id}'s ReverbZone has no Reverb; give it one such as Reverb.Cave.", nameof(zone));
        }

        zone.Reverb.Check(nameof(zone));
        if (!(zone.Amount >= 0 && zone.Amount <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(zone), zone.Amount, $"Entity {entity.Id}'s ReverbZone has Amount {zone.Amount}; it must be from 0 to 1.");
        }
    }
}
