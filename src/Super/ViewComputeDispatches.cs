using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>The compute shaders a frame runs, in the order <see cref="ViewShaderInputs.Dispatch(string, ComputeGroups, Vector4)"/> queued them.</summary>
internal sealed class ViewComputeDispatches
{
    private readonly List<(string Shader, int Slot, ComputeGroups Groups, Vector4 Parameters)> _queued = [];

    public ReadOnlySpan<(string Shader, int Slot, ComputeGroups Groups, Vector4 Parameters)> Items => CollectionsMarshal.AsSpan(_queued);

    /// <summary>Queues a shader, writing the frame texture in <paramref name="slot"/>, or none when it is -1.</summary>
    public void Add(string shader, int slot, ComputeGroups groups, Vector4 parameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(shader);
        if (_queued.Count == FrameComputeDispatch.MaxPerFrame)
        {
            throw new InvalidOperationException($"At most {FrameComputeDispatch.MaxPerFrame} compute dispatches fit in a frame.");
        }

        _queued.Add((shader, slot, groups, parameters));
    }

    public void Clear() => _queued.Clear();
}
