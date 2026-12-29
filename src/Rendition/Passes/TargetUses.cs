namespace Rendition.Passes;

/// <summary>
/// Which of a view's screen-sized targets something reads, from the effects that are on. The rest are made one pixel
/// big: the passes still bind them, but nothing draws or reads them, so they take no memory.
/// </summary>
[Flags]
internal enum TargetUses
{
    None = 0,

    /// <summary>The picture after anti-aliasing, <see cref="PictureTargets.Resolved"/>.</summary>
    AntiAliased = 1 << 0,

    /// <summary>Last frame's picture, <see cref="PictureTargets.History"/>.</summary>
    History = 1 << 1,

    /// <summary>The screen-space reflections, <see cref="LightingTargets.Traced"/>.</summary>
    Reflections = 1 << 2,

    /// <summary>The ambient occlusion's and screen bounce's <see cref="OcclusionTargets"/>.</summary>
    Occlusion = 1 << 3,

    /// <summary>Bloom's chain, which the soft blur reads too.</summary>
    Bloom = 1 << 4,

    /// <summary>The lens flare's picture.</summary>
    LensFlare = 1 << 5,

    /// <summary>The normals the decals read while they write them, <see cref="GBuffer.NormalCopy"/>.</summary>
    Decals = 1 << 6,

    All = AntiAliased | History | Reflections | Occlusion | Bloom | LensFlare | Decals,
}

/// <summary>Works out the <see cref="TargetUses"/> of a frame.</summary>
internal static class TargetUse
{
    // The effects with targets no other reads. The bounce is traced with the occlusion, so without that neither is drawn.
    private static readonly (RenderEffects Effect, TargetUses Use)[] Own =
    [
        (RenderEffects.AmbientOcclusion, TargetUses.Occlusion),
        (RenderEffects.Bloom, TargetUses.Bloom),
        (RenderEffects.LensFlare, TargetUses.LensFlare),
        (RenderEffects.Decals, TargetUses.Decals),
    ];

    /// <summary>What a frame that leaves out <paramref name="off"/> needs.</summary>
    public static TargetUses Of(RenderEffects off)
    {
        var uses = TargetUses.None;
        if (!off.HasFlag(RenderEffects.AntiAliasing))
        {
            uses |= TargetUses.AntiAliased | TargetUses.History;
        }

        if (!off.HasFlag(RenderEffects.Reflections)
            || (off & (RenderEffects.AmbientOcclusion | RenderEffects.ScreenBounce)) == 0)
        {
            uses |= TargetUses.History;
        }

        if ((off & (RenderEffects.Reflections | RenderEffects.Specular)) == 0)
        {
            uses |= TargetUses.Reflections;
        }

        foreach (var (effect, use) in Own)
        {
            if (!off.HasFlag(effect))
            {
                uses |= use;
            }
        }

        return uses;
    }

    /// <summary>
    /// What the targets should be made with for a frame that leaves out <paramref name="off"/>, of which
    /// <paramref name="needless"/> is left out only for its empty scene. What <paramref name="made"/> holds for one of
    /// those is kept, as the next scene reads it again.
    /// </summary>
    public static TargetUses Keeping(TargetUses made, RenderEffects off, RenderEffects needless) =>
        Of(off) | (made & Of(off & ~needless));
}

/// <summary>Follows what a view's frames read, for its targets to be made with.</summary>
internal sealed class TargetUseHistory
{
    // Whether a frame has asked for the soft blur, which reads bloom's chain with the glow off. Menus switch it on and
    // off, so the chain it needs stays.
    private bool _softens;

    /// <summary>What the last frame taken needs.</summary>
    public TargetUses Value { get; private set; }

    /// <summary>Takes a frame; see <see cref="TargetUse.Keeping"/>.</summary>
    public void Take(in FrameView view, TargetUses made, RenderEffects off, RenderEffects needless)
    {
        _softens |= view.Picture.Post.Screen.Blur > 0f && !off.HasFlag(RenderEffects.ScreenEffects);
        Value = TargetUse.Keeping(made, off, needless) | (_softens ? TargetUses.Bloom : TargetUses.None);
    }
}
