namespace Rendition;

/// <summary>
/// Picks the draws of the sun's cascades and of the point and spot lights' shadow tiles on other cores, while the render
/// thread picks the camera's. Each writes only lists of its own, so the result is the same as on one thread.
/// </summary>
internal sealed unsafe class ShadowPicker
{
    /// <summary>
    /// How many draws must be gone through before another core is worth waking for them. The shadows go through each once a
    /// cascade or tile.
    /// </summary>
    public const int WorthSharing = 2048;

    private readonly SceneLighting _lighting;
    private readonly SideWork _sun;
    private readonly SideWork _tiles;

    // The draws picked from, which the caller holds still until the picking is done.
    private DrawItem* _draws;
    private int _count;

    /// <summary>Picks for the shadows of <paramref name="parts"/>, going by what <paramref name="measured"/> holds of the draws.</summary>
    public ShadowPicker(FrameParts parts, DrawBalls measured)
    {
        _lighting = parts.SceneLighting;
        _sun = new SideWork(() => _lighting.SunShadows.Select(new ReadOnlySpan<DrawItem>(_draws, _count), measured));
        _tiles = new SideWork(() => _lighting.LocalLightShadows.Select(
            new ReadOnlySpan<DrawItem>(_draws, _count), measured, parts.SceneStores.Settings.MeshDetailScale));
    }

    /// <summary>
    /// Starts picking from the <paramref name="count"/> measured <paramref name="draws"/>, which must stay where they are
    /// until what this returns is disposed. Disposing it makes sure the picking is done.
    /// </summary>
    public Picking Start(in FrameView view, DrawItem* draws, int count, float meshDetailScale)
    {
        var (sun, lights) = (_lighting.SunShadows, _lighting.LocalLightShadows);
        sun.Aim(view, meshDetailScale);
        lights.Tiles.Hold(view.Extras.ShaderInputs.Still);
        _draws = draws;
        _count = count;
        return new Picking(
            _sun.Start(count * sun.Views.Length >= WorthSharing),
            _tiles.Start(count * lights.TileCount >= WorthSharing));
    }

    /// <summary>The shadows' picking under way.</summary>
    public readonly ref struct Picking(SideWork.Started sun, SideWork.Started tiles)
    {
        private readonly SideWork.Started _sun = sun;
        private readonly SideWork.Started _tiles = tiles;

        public void Dispose()
        {
            // Both, even when one throws, as neither may go on reading the draws.
            try
            {
                _sun.Dispose();
            }
            finally
            {
                _tiles.Dispose();
            }
        }
    }
}
