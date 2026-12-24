namespace Rendition;

/// <summary>
/// The near probes that need more than one update after the light on them changed, as the first still sees light its
/// neighbours kept from before. A probe is dirtied again only once every near probe is clean, so the probes take turns
/// and each round also gathers what the last one bounced.
/// </summary>
internal sealed class ProbeFollowUps(int groups)
{
    // Per group and slot: the updates a probe has had since the light on it changed, and whether it is in the list.
    private readonly byte[]?[] _had = new byte[]?[groups];
    private readonly bool[]?[] _listed = new bool[]?[groups];
    private readonly List<ProbeId> _next = [];

    /// <summary>The probes for the next round. Call <see cref="Clear"/> once they are dirty again.</summary>
    public IReadOnlyList<ProbeId> Next => _next;

    /// <summary>Whether a group is near the camera or placed by the game: cascades 0 and 1 and the fixed grid.</summary>
    public static bool IsFine(int group) => group <= 1 || group == ProbeStates.GridGroup;

    /// <summary>A group has <paramref name="count"/> new probes, which need nothing.</summary>
    public void ReplaceGroup(int group, int count)
    {
        _had[group] = new byte[count];
        _listed[group] = new bool[count];
        _next.RemoveAll(id => id.Cascade == group);
    }

    /// <summary>The light on a captured probe changed, so its updates are counted from the start.</summary>
    public void Changed(int group, int slot) => _had[group]![slot] = 0;

    /// <summary>A dirty probe was updated. A near one joins the next round until it has had <paramref name="wanted"/>.</summary>
    public void Updated(ProbeId id, int wanted)
    {
        ref byte had = ref _had[id.Cascade]![id.Slot];
        had++;
        ref bool listed = ref _listed[id.Cascade]![id.Slot];
        if (had < wanted && !listed && IsFine(id.Cascade))
        {
            listed = true;
            _next.Add(id);
        }
    }

    /// <summary>Empties the list for the round after.</summary>
    public void Clear()
    {
        foreach (var id in _next)
        {
            _listed[id.Cascade]![id.Slot] = false;
        }

        _next.Clear();
    }
}
