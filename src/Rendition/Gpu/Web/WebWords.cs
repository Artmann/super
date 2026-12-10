namespace Rendition.Gpu.Web;

/// <summary>
/// Sets bind groups the way WebGPU takes them. A group's layout on the web depends on the pipeline's shaders, so the
/// group a bind group becomes is made for one pipeline: this holds each <see cref="Command.SetBindGroup"/> back and sets,
/// at each draw or dispatch, the group made for that draw's pipeline, for each group the pipeline reads, once a pass
/// while it stays the same. Everything else goes through as it came.
/// </summary>
/// <param name="groupsOf">The groups a pipeline reads, one bit a group, without the constants' group.</param>
/// <param name="resolve">The web group for a pipeline, a group number and the bind group set there.</param>
internal sealed class WebWords(Func<int, int> groupsOf, Func<int, int, int, int> resolve)
{
    private const int MaxGroups = 4;

    private readonly int[] _set = new int[MaxGroups];
    private readonly int[] _sent = new int[MaxGroups];
    private readonly CommandWords _words = new();
    private int _pipeline;

    // Whether the pass, the pipeline or a group set changed since the last draw. Most draws change none of them, and
    // then the groups sent for the last draw still hold.
    private bool _changed;

    /// <summary>The words to play: <paramref name="words"/> with their bind groups set at the draws.</summary>
    public ReadOnlySpan<int> Rewrite(ReadOnlySpan<int> words)
    {
        _words.Clear();
        _pipeline = 0;
        _changed = true;
        Array.Clear(_set);
        Array.Clear(_sent);
        int at = 0;
        while (at < words.Length)
        {
            var step = words[at..];
            int length = CommandListExtensions.LengthOf(step);
            Step(step[..length]);
            at += length;
        }

        return _words.All;
    }

    private void Step(ReadOnlySpan<int> step)
    {
        switch ((Command)step[0])
        {
            case Command.SetBindGroup:
                if (_set[step[1]] != step[2])
                {
                    _set[step[1]] = step[2];
                    _changed = true;
                }

                return;
            case Command.BeginRenderPass or Command.BeginComputePass:
                // A pass starts with nothing set.
                Array.Clear(_sent);
                _changed = true;
                break;
            case Command.SetPipeline:
                if (_pipeline != step[1])
                {
                    _pipeline = step[1];
                    _changed = true;
                }

                break;
            case Command.Draw or Command.DrawIndexed or Command.DrawIndirect or Command.DrawIndexedIndirect or Command.Dispatch:
                if (_changed)
                {
                    SendGroups();
                    _changed = false;
                }

                break;
        }

        step.CopyTo(_words.Take(step.Length));
    }

    private void SendGroups()
    {
        if (_pipeline == 0)
        {
            throw new InvalidOperationException("A draw came before any SetPipeline.");
        }

        int groups = groupsOf(_pipeline);
        for (int group = 0; group < MaxGroups; group++)
        {
            if ((groups & (1 << group)) == 0)
            {
                continue;
            }

            if (_set[group] == 0)
            {
                throw new InvalidOperationException(
                    $"Pipeline {_pipeline} reads group {group}, but no bind group was set there before it drew.");
            }

            int web = resolve(_pipeline, group, _set[group]);
            if (_sent[group] != web)
            {
                var words = _words.Take(3);
                (words[0], words[1], words[2]) = ((int)Command.SetBindGroup, group, web);
                _sent[group] = web;
            }
        }
    }
}
