using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The draws one view of the scene picked this frame, kept for the frame's recording, with the placed chunk each is
/// relit as on frames that relight one. Its arrays are kept from frame to frame.
/// </summary>
internal sealed class PickedDraws
{
    private DrawItem[] _items = [];
    // Which draw each picked draw came from. Only filled on frames that relight a chunk.
    private int[] _sources = [];
    private int[] _chunks = [];

    /// <summary>How many draws the view picked.</summary>
    public int Count { get; private set; }

    /// <summary>The picked draws.</summary>
    public ReadOnlySpan<DrawItem> Items => _items.AsSpan(0, Count);

    /// <summary>The placed chunk each picked draw is relit as, -1 for none. Only filled on frames that relight a chunk.</summary>
    public int[] Chunks => _chunks;

    /// <summary>How many draws in view were left out for being smaller than the view's smallest size.</summary>
    public int TooSmall { get; private set; }

    /// <summary>
    /// Picks what <paramref name="view"/> sees of the measured <paramref name="draws"/> and returns how many. While
    /// chunks are relit, each picked draw also keeps the chunk its source is relit as.
    /// </summary>
    public int Pick(in DetailView view, ReadOnlySpan<DrawItem> draws, DrawBalls measured, ChunkRelight relight)
    {
        // A draw near swapping to a finer version is drawn twice, cross-fading, so there is room for two of each.
        ReusedArrays.Grow(ref _items, draws.Length * 2);
        if (!relight.Active)
        {
            Count = DrawSelection.Select(view, draws, measured, _items, out int small);
            TooSmall = small;
            return Count;
        }

        if (_sources.Length < _items.Length)
        {
            _sources = new int[_items.Length];
            _chunks = new int[_items.Length];
        }

        Count = DrawSelection.Select(view, draws, measured, _items, out int tooSmall, _sources);
        TooSmall = tooSmall;
        for (int i = 0; i < Count; i++)
        {
            _chunks[i] = relight.ChunkOf(_sources[i]);
        }

        return Count;
    }
}
