namespace Rendition;

/// <summary>
/// How the shaders saved while the game runs got on, from <see cref="ShaderWatch"/>. It compiles on another thread, and
/// the game reads this one between frames.
/// </summary>
public sealed class ShaderResults
{
    private static readonly IReadOnlySet<string> Nothing = new HashSet<string>();

    private readonly Lock _gate = new();
    private HashSet<string> _changed = [];
    private volatile IReadOnlyList<string> _failing = [];
    private volatile bool _needsRestart;

    internal ShaderResults()
    {
    }

    /// <summary>
    /// The shaders whose newest version didn't compile, so the game still draws with an older one. The same list as
    /// before until that changes.
    /// </summary>
    public IReadOnlyList<string> Failing => _failing;

    /// <summary>
    /// Whether the sources moved to another commit since the game started, so no more shaders are swapped in until it
    /// starts again.
    /// </summary>
    public bool NeedsRestart
    {
        get => _needsRestart;
        internal set => _needsRestart = value;
    }

    /// <summary>Notes that a shader's newest version didn't compile.</summary>
    internal void Failed(string name)
    {
        if (!_failing.Contains(name))
        {
            _failing = [.. _failing, name];
        }
    }

    /// <summary>
    /// Adds a compiled shader for the game to take. It stops failing only after that, so whoever reads
    /// <see cref="Failing"/> before <see cref="TakeChanged"/> never sees it as neither.
    /// </summary>
    internal void Compiled(string name)
    {
        lock (_gate)
        {
            _changed.Add(name);
        }

        if (_failing.Contains(name))
        {
            _failing = [.. _failing.Where(other => other != name)];
        }
    }

    /// <summary>What changed since the last call.</summary>
    internal IReadOnlySet<string> TakeChanged()
    {
        lock (_gate)
        {
            if (_changed.Count == 0)
            {
                return Nothing;
            }

            var changed = _changed;
            _changed = [];
            return changed;
        }
    }
}
