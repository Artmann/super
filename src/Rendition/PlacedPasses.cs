using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>The buffers the culling passes bind for one storage buffer of placings in one frame slot.</summary>
internal readonly record struct PlacedBinds(
    BufferId Jobs, BufferId Args, BufferId Bins, BufferId Placings, BufferId Kept, BufferId Models, BufferId Previous);

/// <summary>
/// The three passes that cull placed copies, <c>placed_count.comp</c>, <c>placed_offsets.comp</c> and
/// <c>placed_write.comp</c>, and their bind groups, kept for each frame slot and storage buffer of placings and made
/// again only when one of the buffers they bind changes, so a steady frame makes none. See <see cref="PlacedCopies"/>.
/// </summary>
internal sealed class PlacedPasses(GpuDevice gpu, RetiredResources retired) : IDisposable
{
    private const int GroupSize = 64;

    private readonly Dictionary<(int Slot, int Buffer), Groups> _groups = [];
    private (ComputePass Count, ComputePass Offsets, ComputePass Write)? _passes;

    /// <summary>
    /// Records the passes over <paramref name="run"/>'s jobs in frame slot <paramref name="slot"/>, given the
    /// <paramref name="constants"/> they share.
    /// </summary>
    public void Record(CommandList list, int slot, PlacedRun run, in PlacedBinds binds, ReadOnlySpan<byte> constants)
    {
        var (count, offsets, write) = _passes ??= (
            new ComputePass(gpu, "placed_count.comp"),
            new ComputePass(gpu, "placed_offsets.comp"),
            new ComputePass(gpu, "placed_write.comp"));
        var groups = GroupsFor(slot, run.Handle.Index, binds);
        var copies = ((run.MostCopies + GroupSize - 1) / GroupSize, run.Jobs, 1);
        count.Record(list, [groups.Count.Id], constants, copies);
        offsets.Record(list, [groups.Offsets.Id], constants, ((run.Jobs + GroupSize - 1) / GroupSize, 1, 1));
        write.Record(list, [groups.Write.Id], constants, copies);
    }

    /// <summary>Lets go of the groups of a storage buffer no placed draw uses any more, once the GPU is done with them.</summary>
    public void Forget(int buffer)
    {
        for (int slot = 0; slot < FrameRing.Count; slot++)
        {
            if (_groups.Remove((slot, buffer), out var groups))
            {
                retired.AfterLastSubmitted.FreedOthers.Add(groups);
            }
        }
    }

    // The slot's groups for a buffer, made again when what they bind has changed. The slot's last frame is done on the
    // GPU by the time this one records, so groups made for it go at once.
    private Groups GroupsFor(int slot, int buffer, in PlacedBinds binds)
    {
        if (_groups.TryGetValue((slot, buffer), out var groups) && groups.Binds == binds)
        {
            return groups;
        }

        groups?.Dispose();
        var (count, offsets, write) = _passes!.Value;
        var (jobs, args, bins, placings) = (("jobs", binds.Jobs), ("args", binds.Args), ("bins", binds.Bins), ("placings", binds.Placings));
        groups = new Groups(binds, new ImageGroup(gpu, default), new ImageGroup(gpu, default), new ImageGroup(gpu, default));
        groups.Count.Make(count.Pipeline, 0, [], [jobs, args, bins, placings]);
        groups.Offsets.Make(offsets.Pipeline, 0, [], [jobs, args, bins]);
        groups.Write.Make(write.Pipeline, 0, [], [jobs, args, bins, placings, ("kept", binds.Kept), ("models", binds.Models), ("previous", binds.Previous)]);
        _groups[(slot, buffer)] = groups;
        return groups;
    }

    public void Dispose()
    {
        foreach (var groups in _groups.Values)
        {
            groups.Dispose();
        }

        if (_passes is var (count, offsets, write))
        {
            count.Dispose();
            offsets.Dispose();
            write.Dispose();
        }
    }

    // One slot's groups for one buffer, and what they bind.
    private sealed record Groups(PlacedBinds Binds, ImageGroup Count, ImageGroup Offsets, ImageGroup Write) : IDisposable
    {
        public void Dispose()
        {
            Count.Dispose();
            Offsets.Dispose();
            Write.Dispose();
        }
    }
}
