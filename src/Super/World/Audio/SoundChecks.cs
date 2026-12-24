using System.Numerics;

namespace Super;

/// <summary>Checks an entity's <see cref="Sound"/>, naming the entity when something in it is wrong.</summary>
internal static class SoundChecks
{
    /// <param name="at">Where the sound is, when <paramref name="placed"/>.</param>
    public static void Check(Entity entity, Sound sound, bool placed, Vector3 at)
    {
        CheckLevels(entity, sound);
        CheckPitch(entity, sound);
        if (!AudioChecks.IsChannel(sound.Channel))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Channel, $"Entity {entity.Id}'s Sound has Channel {sound.Channel}; it must be one of the Channel values.");
        }

        if (!(sound.Near >= 0) || !float.IsFinite(sound.Near))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Near, $"Entity {entity.Id}'s Sound has Near {sound.Near}; it must be a distance of at least 0.");
        }

        if (!(sound.Far > sound.Near) || !float.IsFinite(sound.Far))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Far, $"Entity {entity.Id}'s Sound has Far {sound.Far}; it must be finite and further than its Near, {sound.Near}.");
        }

        if (placed && !AudioChecks.IsFinite(at))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), at, $"Entity {entity.Id}'s Sound is at {at}, which isn't a finite position. Check its Transform and its parents'.");
        }
    }

    // The amounts that scale the sound: volume and Doppler are finite and at least 0, and occlusion and reverb are shares.
    private static void CheckLevels(Entity entity, Sound sound)
    {
        if (!(sound.Volume >= 0) || !float.IsFinite(sound.Volume))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Volume, $"Entity {entity.Id}'s Sound has Volume {sound.Volume}; it must be a number of at least 0.");
        }

        if (!(sound.Doppler >= 0) || !float.IsFinite(sound.Doppler))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Doppler, $"Entity {entity.Id}'s Sound has Doppler {sound.Doppler}; it must be a number of at least 0.");
        }

        if (!(sound.Occlusion >= 0 && sound.Occlusion <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Occlusion, $"Entity {entity.Id}'s Sound has Occlusion {sound.Occlusion}; it must be from 0 to 1.");
        }

        if (!(sound.Reverb >= 0 && sound.Reverb <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Reverb, $"Entity {entity.Id}'s Sound has Reverb {sound.Reverb}; it must be from 0 to 1.");
        }
    }

    private static void CheckPitch(Entity entity, Sound sound)
    {
        if (!(sound.Pitch > 0) || !float.IsFinite(sound.Pitch))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.Pitch, $"Entity {entity.Id}'s Sound has Pitch {sound.Pitch}; it must be a number above 0.");
        }

        if (!(sound.PitchVariation >= 0 && sound.PitchVariation < 1))
        {
            throw new ArgumentOutOfRangeException(nameof(sound), sound.PitchVariation, $"Entity {entity.Id}'s Sound has PitchVariation {sound.PitchVariation}; it must be from 0 up to, but not including, 1.");
        }
    }
}
