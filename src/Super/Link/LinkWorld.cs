using System.Text.Json;

namespace Super;

/// <summary>
/// How the world gets to one program on the link: the game's thread shows it, and the thread that sends writes down what
/// the program doesn't know yet.
/// </summary>
internal sealed class LinkWorld
{
    private readonly WorldCopy _copy;
    private readonly LinkEntities _entities;

    // Goes up when what the program watches changes, so a world that was copied for what it watched before isn't sent.
    private volatile int _watch;
    private int _copiedFor;

    /// <param name="values">How components are written.</param>
    public LinkWorld(JsonSerializerOptions values)
    {
        var components = new LinkComponents(values);
        _copy = new WorldCopy(components);
        _entities = new LinkEntities(components);
    }

    /// <summary>Whether a world waits to be written. While one does, the game can't show the next.</summary>
    public bool Waits => _copy.Filled;

    /// <summary>
    /// Leaves out a world that was shown and not written yet, as the program now wants all of it or none. Call it before
    /// the program is answered, so that nothing of what it watched before comes after the answer.
    /// </summary>
    public void Forget() => _watch++;

    /// <summary>
    /// Shows the world at the end of a tick, on the game's thread. Returns false, having done nothing, while an earlier
    /// one still waits.
    /// </summary>
    /// <param name="afresh">Whether to tell of everything there is, and not only of what changed.</param>
    public bool TryShow(World world, Scene? open, long tick, bool afresh)
    {
        if (_copy.Filled)
        {
            return false;
        }

        _copiedFor = _watch;
        _copy.Fill(world, open, tick, afresh);
        return true;
    }

    /// <summary>Writes the world that waits, on the thread that sends. The answers there are must be on their way already.</summary>
    public void Write(LinkLines lines)
    {
        if (_copiedFor == _watch)
        {
            _entities.Write(_copy, lines);
        }

        _copy.Release();
    }
}
