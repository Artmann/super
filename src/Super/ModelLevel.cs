using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A simpler version of a model that a game made itself, drawn in the model's place from further away: a spruce of
/// 1,500 triangles for one of 9,000, say. The model before it fades out over <paramref name="Swap"/>, in metres from
/// the camera, as this one fades in over the same distances, with each keeping the pixels the other leaves.
/// See <see cref="ModelOptions.Levels"/>.
/// </summary>
public readonly record struct ModelLevel(ModelRef Model, DistanceFade Swap);

/// <summary>Which of a model's own levels a frame draws, and the draw each of them makes.</summary>
internal static class ModelLevels
{
    /// <summary>
    /// Says why a model's levels can't be used, or returns null when they can: each swap must be sound and start no
    /// nearer than the one before it ends.
    /// </summary>
    public static string? Problem(IReadOnlyList<ModelLevel> levels)
    {
        // Checked every frame, so the distances are only turned into text when there is a problem to tell.
        for (int i = 0; i < levels.Count; i++)
        {
            var swap = levels[i].Swap;
            if (DistanceFade.Problem(swap) is { } problem)
            {
                return string.Create(CultureInfo.InvariantCulture, $"level {i + 1} {problem}");
            }

            if (i > 0 && swap.Start < levels[i - 1].Swap.End)
            {
                return string.Create(CultureInfo.InvariantCulture,
                    $"level {i + 1} swaps in from {swap.Start}, before level {i} has swapped in at {levels[i - 1].Swap.End}.");
            }
        }

        return null;
    }

    /// <summary>Where a draw's levels measure their swaps from: the place its range swaps from, or where it stands.</summary>
    public static Vector3 SwapFrom(in ModelDraw draw) => draw.Range?.SwapFrom ?? draw.Transform.Translation;

    /// <summary>
    /// Whether level <paramref name="level"/> of a draw, 0 for the model itself, shows any of itself
    /// <paramref name="distance"/> from the camera: from where its swap in starts to where its swap out ends.
    /// </summary>
    public static bool Shows(IReadOnlyList<ModelLevel> levels, int level, float distance) =>
        (level == 0 || distance >= levels[level - 1].Swap.Start) && (level == levels.Count || distance <= levels[level].Swap.End);

    /// <summary>
    /// The level that holds most of the draw <paramref name="distance"/> from the camera, 0 for the model itself: the
    /// last one whose swap in is past its middle.
    /// </summary>
    public static int Nearest(IReadOnlyList<ModelLevel> levels, float distance)
    {
        int nearest = 0;
        for (int i = 0; i < levels.Count; i++)
        {
            var swap = levels[i].Swap;
            if (distance >= (swap.Start + swap.End) * 0.5f)
            {
                nearest = i + 1;
            }
        }

        return nearest;
    }

    /// <summary>
    /// The draw level <paramref name="level"/> of <paramref name="draw"/> makes, 0 for the model itself: its model, all
    /// its meshes for a simpler one, and the swaps either side of it, measured from the place the levels share.
    /// </summary>
    public static ModelDraw Level(in ModelDraw draw, IReadOnlyList<ModelLevel> levels, int level)
    {
        var range = (draw.Range ?? default) with
        {
            LevelIn = level == 0 ? null : levels[level - 1].Swap,
            LevelOut = level == levels.Count ? null : levels[level].Swap,
            SwapFrom = SwapFrom(draw),
        };

        return draw with
        {
            Model = level == 0 ? draw.Model : levels[level - 1].Model,
            Meshes = level == 0 ? draw.Meshes : null,
            Range = range,
            Levels = null,
        };
    }
}
