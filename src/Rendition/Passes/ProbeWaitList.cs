using System.Numerics;

namespace Rendition;

/// <summary>
/// The probes that aren't clean, in blocks of 4 × 4 × 4 slots, each with one bit a slot for the never-captured ones
/// and one for the dirty ones. A frame works out the lowest number a block's probes can have from the block alone, so
/// it passes over the blocks too far away to matter and never looks at their probes.
/// </summary>
internal sealed class ProbeWaitList(int groups)
{
    private readonly ProbeBlocks[] _groups = Enumerable.Range(0, groups).Select(_ => new ProbeBlocks(default)).ToArray();

    /// <summary>How many blocks there are in all, waiting or not.</summary>
    public int Blocks { get; private set; }

    /// <summary>How many probes there are in all, waiting or not.</summary>
    public int Probes { get; private set; }

    /// <summary>Says where a probe is, which must be known while it is listed.</summary>
    public void Place(int group, int slot, Vector3 position) => _groups[group].Place(slot, position);

    /// <summary>Lists a probe, or when it is listed already, changes its tier.</summary>
    public void Enlist(int group, int slot, byte tier) => _groups[group].Enlist(slot, tier);

    /// <summary>Takes a probe off the list, if it is on it: it has been captured.</summary>
    public void Delist(int group, int slot) => _groups[group].Delist(slot);

    /// <summary>Replaces a group's probes with new ones, <paramref name="counts"/> along each axis, none listed yet.</summary>
    public void ReplaceGroup(int group, Int3 counts)
    {
        _groups[group] = new ProbeBlocks(counts);
        Blocks = _groups.Sum(blocks => blocks.Count);
        Probes = _groups.Sum(blocks => blocks.Probes);
    }

    /// <summary>
    /// Finds how near each block may be to the camera, and how far in front of it. Call it before <see cref="Bounds"/> and <see cref="Number"/>,
    /// each time the camera or the probes have moved.
    /// </summary>
    public void Measure(Vector3 camera, Vector3 forward)
    {
        foreach (var blocks in _groups)
        {
            blocks.Measure(camera, forward);
        }
    }

    /// <summary>
    /// Writes a number for each block with waiting probes, no higher than any of theirs, with the block's index where a
    /// probe's has its slot. Takes the dirty probes of the fine groups when <paramref name="near"/>, and otherwise all
    /// the others. Returns how many blocks that is.
    /// </summary>
    public int Bounds(bool near, Span<ulong> into)
    {
        int count = 0;
        for (int group = 0; group < _groups.Length; group++)
        {
            bool fine = ProbeFollowUps.IsFine(group);
            if (!near)
            {
                count += _groups[group].Bounds(ProbeStates.NeverCaptured, group, into[count..]);
            }

            if (near == fine)
            {
                count += _groups[group].Bounds(ProbeStates.Dirty, group, into[count..]);
            }
        }

        return count;
    }

    /// <summary>Writes the number of each waiting probe of a block <see cref="Bounds"/> gave, and returns how many.</summary>
    public int Number(ulong bound, Vector3 camera, Vector3 forward, Span<ulong> into)
    {
        var (group, block) = ProbeKeys.Id(bound);
        return _groups[group].Number(ProbeKeys.Tier(bound), group, block, (camera, forward), into);
    }
}
