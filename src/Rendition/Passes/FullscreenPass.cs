using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// Runs a fragment shader over the whole target, drawn through the GPU layer. The lighting, the tonemap and the
/// post-processing effects are each one of these.
/// </summary>
internal sealed class FullscreenPass : IDisposable
{
    private readonly GpuDevice _device;
    private readonly int _targetCount;

    /// <summary>
    /// A pass writing one output per format in <paramref name="targetFormats"/>. With <paramref name="blend"/> it adds
    /// premultiplied colour over what the targets hold. <paramref name="layouts"/> gives the shared group layouts, by
    /// group, for groups whose bind groups other pipelines bind too; see <see cref="RenderPipelineDescription.Groups"/>.
    /// <paramref name="overrides"/> are the fragment shader's specialization constants, value i for constant_id i.
    /// <paramref name="views"/> above 1 draws that many layers of the targets at once, with multiview; see
    /// <see cref="RenderPipelineDescription.Views"/>. Only the first <paramref name="written"/> targets are written: a
    /// shader's output past them needs its target bound all the same, and costs no memory traffic.
    /// </summary>
    public FullscreenPass(
        GpuDevice device,
        string fragmentShader,
        ReadOnlySpan<GpuFormat> targetFormats,
        bool blend = false,
        ReadOnlySpan<GroupLayoutId> layouts = default,
        ReadOnlySpan<uint> overrides = default,
        int views = 0,
        int written = int.MaxValue)
    {
        _device = device;
        _targetCount = targetFormats.Length;
        Span<ColorTargetState> targets = stackalloc ColorTargetState[targetFormats.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            targets[i] = new ColorTargetState(
                targetFormats[i], blend ? BlendState.Premultiplied : null, i < written ? ColorWrites.All : ColorWrites.None);
        }

        var description = new RenderPipelineDescription
        {
            VertexShader = device.CreateShader("fullscreen.vert"),
            FragmentShader = device.CreateShader(fragmentShader),
            Targets = targets,
            Groups = layouts,
            Overrides = overrides,
            Views = views,
        };
        Pipeline = device.CreateRenderPipeline(description);
    }

    /// <summary>The pass's pipeline, which its bind groups are made for.</summary>
    public PipelineId Pipeline { get; }

    /// <summary>
    /// Records the pass into <paramref name="commands"/>: one target per format given at creation, in the same order,
    /// with each of <paramref name="groups"/> set at its index, where an id of 0 leaves that group unset.
    /// </summary>
    public void Record(CommandList commands, ReadOnlySpan<ColorTarget> targets, ReadOnlySpan<BindGroupId> groups, ReadOnlySpan<byte> constants)
    {
        if (targets.Length != _targetCount)
        {
            throw new ArgumentException($"The pass writes {_targetCount} targets, not {targets.Length}.", nameof(targets));
        }

        commands.BeginRenderPass(targets, null);
        commands.SetPipeline(Pipeline);
        commands.SetBindGroups(groups);
        if (!constants.IsEmpty)
        {
            commands.SetConstants(constants);
        }

        commands.Draw(3, 1, 0, 0);
        commands.EndPass();
    }

    public void Dispose() => _device.Destroy(Pipeline);
}
