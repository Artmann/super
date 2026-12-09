using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Frames in a particle texture. Use zero frames per second to play once over each particle's lifetime.</summary>
public readonly record struct ParticleFlipbook(int Columns, int Rows, float FramesPerSecond = 0f);

/// <summary>A particle texture and the way it is drawn.</summary>
public readonly record struct ParticleSprite(TextureRef Texture)
{
    public ParticleFlipbook? Flipbook { get; init; }
    public bool Unlit { get; init; }
    public bool Additive { get; init; }

    /// <summary>Adds this many seconds of travel to the sprite's length. Zero keeps it square.</summary>
    public float StretchSeconds { get; init; }

    /// <summary>
    /// Starts every particle turned this many radians counter-clockwise, where each would start at an
    /// angle of its own. Zero draws the texture the right way up. A spin still turns it.
    /// </summary>
    public float? StartAngle { get; init; }
}

public static class ParticleSprites
{
    /// <summary>Draws a texture instead of the emitter's default soft puff.</summary>
    public static ParticleEmitter Sprite(this ParticleEmitter emitter, ParticleSprite sprite)
    {
        if (sprite.Flipbook is { } book && !Playable(book))
        {
            throw new ArgumentOutOfRangeException(nameof(sprite), "The flipbook must have positive dimensions and a finite rate.");
        }

        if (!(sprite.StretchSeconds >= 0f) || !float.IsFinite(sprite.StretchSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(sprite), "Stretch seconds must be finite and nonnegative.");
        }

        if (sprite.StartAngle is { } angle && !float.IsFinite(angle))
        {
            throw new ArgumentOutOfRangeException(nameof(sprite), "The start angle must be finite.");
        }

        return emitter.With(emitter.Settings with { Sprite = sprite });
    }

    private static bool Playable(ParticleFlipbook book) =>
        book.Columns > 0 && book.Rows > 0
        && (long)book.Columns * book.Rows <= int.MaxValue
        && book.FramesPerSecond >= 0f && float.IsFinite(book.FramesPerSecond);

    internal static void Put(ref Particle particle, ParticleSprite sprite, float age, float lifetime)
    {
        particle.SpriteIndex = checked(sprite.Texture.Index + 1);
        particle.SpriteGeneration = sprite.Texture.Generation;
        particle.SpriteFlags = (sprite.Unlit ? 1 : 0) | (sprite.Additive ? 2 : 0);
        particle.SpriteUv = sprite.Flipbook is { } book ? Uv(book, age, lifetime) : new Vector4(0f, 0f, 1f, 1f);
    }

    private static Vector4 Uv(ParticleFlipbook book, float age, float lifetime)
    {
        int count = book.Columns * book.Rows;
        int frame = book.FramesPerSecond == 0f
            ? Math.Min((int)(age / lifetime * count), count - 1)
            : (int)(Math.Floor((double)age * book.FramesPerSecond) % count);
        float width = 1f / book.Columns;
        float height = 1f / book.Rows;
        return new Vector4(frame % book.Columns * width, frame / book.Columns * height, width, height);
    }
}
