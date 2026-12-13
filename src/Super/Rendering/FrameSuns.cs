using Rendition;

namespace Super;

/// <summary>Turns a view's suns into a frame's lights. Its array is kept from frame to frame.</summary>
internal sealed class FrameSuns
{
    private const int MaxLights = 8;

    private readonly DirectionalLight[] _lights = new DirectionalLight[MaxLights];

    /// <summary>The view's suns as the frame's lights, at most <see cref="MaxLights"/>, with one casting the shadows.</summary>
    public ReadOnlySpan<DirectionalLight> Lights(ReadOnlySpan<Sun> suns, in LookLight look)
    {
        int count = Math.Min(suns.Length, MaxLights);
        int shadowSun = FrameMaker.ShadowSun(suns);
        for (int i = 0; i < count; i++)
        {
            _lights[i] = new DirectionalLight
            {
                Direction = suns[i].Direction,
                Radiance = LookLayer.Sun(suns[i].Color, look),
                CastsShadow = i == shadowSun,
                Mode = suns[i].Mode,
            };
        }

        return _lights.AsSpan(0, count);
    }
}
