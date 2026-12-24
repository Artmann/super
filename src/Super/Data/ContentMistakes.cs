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

    /// <summary>The folders whose files were read, so a check can say what it looked at.</summary>
    public SortedSet<string> Folders { get; } = new(StringComparer.Ordinal);

    /// <summary>Notes the problems, or stops with them in play.</summary>
    public void Report(List<string> problems)
    {
        if (!Noted)
        {
            throw new ContentException(problems);
        }

        Found.AddRange(problems);
    }
}
