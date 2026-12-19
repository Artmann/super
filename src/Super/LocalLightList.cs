using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>A frame's point and spot lights, each checked as it's added, with the different cookies they use.</summary>
internal sealed class LocalLightList
{
    private readonly List<LocalLight> _lights = [];
    private readonly HashSet<LightCookie> _cookies = [];

    public ReadOnlySpan<LocalLight> Items => CollectionsMarshal.AsSpan(_lights);

    /// <summary>Adds a light. Throws, naming <paramref name="name"/>, for one that can't be or is one too many.</summary>
    public void Add(in LocalLight light, string name)
    {
        LightChecks.Local(light, _lights.Count, name);
        LightChecks.Cookie(light, _cookies, name);
        _lights.Add(light);
    }

    public void Clear()
    {
        _lights.Clear();
        _cookies.Clear();
    }
}
