namespace Super;

/// <summary>
/// The line <c>super-cook --watch</c> ends each cook with. The cook writes it and the running game reads it, since a
/// cook that fails leaves nothing else to notice.
/// </summary>
internal static class CookLines
{
    /// <summary>Starts the line of a cook that worked.</summary>
    public const string Cooked = "Cooked.";

    /// <summary>Starts the line of a cook that didn't.</summary>
    public const string NotCooked = "Not cooked:";

    /// <summary>Ends the line of a cook that didn't work and that starts again by itself.</summary>
    public const string TryingAgain = "Trying again.";

    /// <summary>Whether this line says that a cook worked or that it failed, or null when it says neither.</summary>
    public static bool? Worked(string line)
    {
        if (line.StartsWith(Cooked, StringComparison.Ordinal))
        {
            return true;
        }

        bool failed = line.StartsWith(NotCooked, StringComparison.Ordinal) && !line.EndsWith(TryingAgain, StringComparison.Ordinal);
        return failed ? false : null;
    }
}
