namespace Super;

/// <summary>
/// Content that hasn't arrived from the game's sources yet, in a browser, which can't wait for it. The loader catches
/// it and tries again once <see cref="Arrival"/> is done; anything else that meets it, such as a game reading a model's
/// rig while it loads, is told how to have the object in time.
/// </summary>
internal sealed class ObjectNotHereException(string what, Task arrival)
    : Exception($"{what} hasn't arrived yet, and a browser can't wait for it here. List it in the project's <SuperPageContent> items, which go in the page, or wait for content.Fetch(\"{what}\") before reading it.")
{
    /// <summary>Done once the content has arrived, or failed for good.</summary>
    public Task Arrival { get; } = arrival;
}
