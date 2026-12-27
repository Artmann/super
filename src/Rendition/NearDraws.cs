using System.Numerics;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The draws that cast into point and spot lights' shadows and stand near enough a light for any of its shadow tiles to
/// see. Those that cast are found once a frame, and those near a light once for its tiles, up to six one after another,
/// so each tile tries only a few of the frame's draws.
/// </summary>
internal sealed class NearDraws
{
    // A little more than the reach, so rounding never drops a draw that a tile's own planes would keep.
    private const float Slack = 1.001f;

    private int[] _casters = [];
    private int _casterCount;
    private int[] _indices = [];
    private int _count;
    private (Vector3 Eye, float Reach)? _light;

    /// <summary>Starts a frame of <paramref name="draws"/>, less those whose material <paramref name="castsNone"/>.</summary>
    public void Begin(ReadOnlySpan<DrawItem> draws, Func<MaterialHandle, bool> castsNone)
    {
        _light = null;
        ReusedArrays.Grow(ref _casters, draws.Length);
        _casterCount = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            if (!castsNone(draws[i].Material))
            {
                _casters[_casterCount++] = i;
            }
        }
    }

    /// <summary>
    /// The indices, in order, of the casters that <paramref name="tile"/> or another tile of its light could see, or of
    /// every caster when the frame doesn't <paramref name="cull"/>. <paramref name="measured"/> is of the frame's draws.
    /// Good until the next call.
    /// </summary>
    public ReadOnlySpan<int> Of(in ShadowView tile, DrawBalls measured, bool cull)
    {
        var light = (tile.Eye, cull ? tile.Reach : float.PositiveInfinity);
        if (_light != light)
        {
            _light = light;
            Find(light.Eye, light.Item2, measured.Balls);
        }

        return _indices.AsSpan(0, _count);
    }

    private void Find(Vector3 eye, float reach, ReadOnlySpan<Vector4> balls)
    {
        ReusedArrays.Grow(ref _indices, _casterCount);
        _count = 0;
        foreach (int i in _casters.AsSpan(0, _casterCount))
        {
            var ball = balls[i];
            float limit = (reach + ball.W) * Slack;

            // Kept unless it is surely too far, so a draw whose place isn't a number is left to the tile.
            if (!(Vector3.DistanceSquared(eye, new Vector3(ball.X, ball.Y, ball.Z)) > limit * limit))
            {
                _indices[_count++] = i;
            }
        }
    }
}
