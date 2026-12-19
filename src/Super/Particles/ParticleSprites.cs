using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Frames in a particle texture. Use zero frames per second to play once over each particle's lifetime.</summary>
public readonly record struct ParticleFlipbook(int Columns, int Rows, float FramesPerSecond = 0f)
{
    /// <summary>Gives each particle one frame, picked at random, for its whole life, where the frames would play in turn.</summary>
    public bool PickOne { get; init; }
}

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

    /// <summary>
    /// Lays the particle flat, facing up, with the texture's top towards -z, where it would face the
    /// camera. It's meant to lie on a surface, so it doesn't melt into what's behind it. It turns with
    /// the transform the emitter is drawn with, so it can lie on a slope or a wall, and it can't be
    /// seen from behind.
    /// </summary>
    public bool Flat { get; init; }

    /// <summary>Keeps the particle whole right up to a surface it meets, where it would melt into it.</summary>
    public bool Sharp { get; init; }

    /// <summary>Draws the particle over whatever solid is in front of it, such as a mark above a character's head.</summary>
    public bool OnTop { get; init; }

    /// <summary>
    /// Draws the particle after all glass and the other particles, where it would be sorted with them by distance.
    /// For particles on a large pane, such as glints on water, which would otherwise be covered by the pane wherever
    /// they are further away than its middle.
    /// </summary>
    public bool OverGlass { get; init; }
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

    /// <param name="roll">The particle's own number from 0 up to 1, for a flipbook that picks one frame.</param>
    internal static void Put(ref Particle particle, ParticleSprite sprite, float age, float lifetime, float roll)
    {
        particle.SpriteIndex = checked(sprite.Texture.Index + 1);
        particle.SpriteGeneration = sprite.Texture.Generation;
        particle.SpriteFlags = Flags(sprite);
        particle.SpriteUv = sprite.Flipbook is { } book ? Uv(book, Frame(book, age, lifetime, roll)) : new Vector4(0f, 0f, 1f, 1f);
    }

    /// <summary>The sprite's switches as <see cref="Particle.SpriteFlags"/> holds them.</summary>
    internal static int Flags(ParticleSprite sprite) =>
        (sprite.Unlit ? Particle.Unlit : 0) | (sprite.Additive ? Particle.Additive : 0)
        | (sprite.Flat ? Particle.Flat : 0) | (sprite.Sharp ? Particle.Sharp : 0) | (sprite.OnTop ? Particle.OnTop : 0)
        | (sprite.OverGlass ? Particle.OverGlass : 0);

    private static int Frame(ParticleFlipbook book, float age, float lifetime, float roll)
    {
        int count = book.Columns * book.Rows;
        if (book.PickOne)
        {
            return Math.Min((int)(roll * count), count - 1);
        }

        return book.FramesPerSecond == 0f
            ? Math.Min((int)(age / lifetime * count), count - 1)
            : (int)(Math.Floor((double)age * book.FramesPerSecond) % count);
    }

    private static Vector4 Uv(ParticleFlipbook book, int frame)
    {
        float width = 1f / book.Columns;
        float height = 1f / book.Rows;
        return new Vector4(frame % book.Columns * width, frame / book.Columns * height, width, height);
    }
}
