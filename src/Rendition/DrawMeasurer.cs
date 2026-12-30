namespace Rendition;

/// <summary>
/// Measures a frame's draws on another core, while the render thread plans the light probes.
/// Both only read the scene, and nothing reads the balls until the measuring is done.
/// </summary>
internal sealed unsafe class DrawMeasurer
{
    private readonly SideWork _work;

    // The draws to measure, which the caller holds still until that is done.
    private DrawItem* _draws;
    private int _count;

    /// <summary>Measures into <paramref name="balls"/>, by the wind and fades of the frame <paramref name="stores"/> holds.</summary>
    public DrawMeasurer(SceneStores stores, DrawBalls balls)
    {
        Func<MaterialHandle, bool> castsNoShadow = material => (stores.Resources.Materials[material].Flags & MaterialFlags.NoShadows) != 0;
        _work = new SideWork(() => balls.Measure(new ReadOnlySpan<DrawItem>(_draws, _count), stores.Meshes.DetailSlots,
            stores.Switches.WindReach, stores.Switches.FadeRules, castsNoShadow));
    }

    /// <summary>
    /// Starts measuring <paramref name="count"/> draws, which must stay where they are until what this returns is
    /// disposed. Disposing it makes sure they are measured. No other core is woken for few of them.
    /// </summary>
    public SideWork.Started Start(DrawItem* draws, int count)
    {
        _draws = draws;
        _count = count;
        return _work.Start(count >= ShadowPicker.WorthSharing);
    }
}
