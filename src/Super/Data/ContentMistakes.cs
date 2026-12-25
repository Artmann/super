namespace Super;

/// <summary>
/// What happens to the mistakes found while loading content. In play they stop the game. When the content is only being
/// checked, see <see cref="ContentCheck"/>, they're noted, and loading leaves out the records with mistakes and goes on,
/// so one run finds them all.
/// </summary>
internal sealed class ContentMistakes
{
    /// <summary>Whether mistakes are noted instead of stopping the game.</summary>
    public bool Noted { get; set; }

    /// <summary>The mistakes noted, in the order they were found.</summary>
    public List<string> Found { get; } = [];

    /// <summary>The game's own rules, which run at the end of a check.</summary>
    public ContentRules Rules { get; } = new();

    /// <summary>The folders whose files were read, so a check can say what it looked at.</summary>
    public SortedSet<string> Folders { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The list for a load to write its problems to. In a check it's <see cref="Found"/> itself, so nothing written is
    /// lost when an error ends the load early.
    /// </summary>
    public List<string> Begin() => Noted ? Found : [];

    /// <summary>Ends a load that wrote to <paramref name="problems"/>: with any, it stops the game in play.</summary>
    public void End(List<string> problems)
    {
        if (!Noted && problems.Count > 0)
        {
            throw new ContentException(problems);
        }
    }
}
