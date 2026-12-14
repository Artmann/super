namespace Rendition;

/// <summary>
/// Moves the draws only pictures see, marked <see cref="DrawMarks.PicturesOnly"/>, behind the scene's, keeping the
/// order of each, so everything but the picture cameras can take the scene's alone as the head of the list.
/// </summary>
internal sealed class StudioSplit
{
    private DrawItem[] _split = [];

    /// <summary>
    /// The frame's draws with the scene's first, and how many of them there are. A frame with nothing only for
    /// pictures gets its own draws back.
    /// </summary>
    public ReadOnlySpan<DrawItem> Split(ReadOnlySpan<DrawItem> draws, out int sceneCount)
    {
        int first = FirstStudio(draws);
        if (first < 0)
        {
            sceneCount = draws.Length;
            return draws;
        }

        ReusedArrays.Grow(ref _split, draws.Length);
        draws[..first].CopyTo(_split);
        int scene = first;
        int studio = 0;
        for (int i = first; i < draws.Length; i++)
        {
            if (IsStudio(draws[i]))
            {
                studio++;
            }
            else
            {
                _split[scene++] = draws[i];
            }
        }

        // A second pass puts the studio's behind the scene's, so neither needs room of its own.
        int at = scene;
        for (int i = first; i < draws.Length; i++)
        {
            if (IsStudio(draws[i]))
            {
                _split[at++] = draws[i];
            }
        }

        sceneCount = scene;
        return _split.AsSpan(0, scene + studio);
    }

    private static int FirstStudio(ReadOnlySpan<DrawItem> draws)
    {
        for (int i = 0; i < draws.Length; i++)
        {
            if (IsStudio(draws[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsStudio(in DrawItem draw) => (draw.Marks & DrawMarks.PicturesOnly) != 0;
}

/// <summary>A frame's draws, the scene's first and then those only pictures see. See <see cref="StudioSplit"/>.</summary>
internal readonly ref struct FrameDrawList(ReadOnlySpan<DrawItem> all, int sceneCount)
{
    /// <summary>Every draw, for the picture cameras.</summary>
    public ReadOnlySpan<DrawItem> All { get; } = all;

    /// <summary>The scene's draws, for everything else.</summary>
    public ReadOnlySpan<DrawItem> Scene { get; } = all[..sceneCount];
}
