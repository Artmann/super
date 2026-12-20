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

    All = AntiAliased | History | Reflections,
}

/// <summary>Works out the <see cref="TargetUses"/> of a frame.</summary>
internal static class TargetUse
{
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

        return uses;
    }
}
