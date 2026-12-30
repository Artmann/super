using System.Numerics;

namespace Rendition.Passes;

/// <summary>One view of a light into the shadow atlas: a spot's cone, or one face of a point light's cube.</summary>
internal readonly record struct ShadowView(Matrix4x4 Matrix, Vector3 Eye, float PixelsAtOneUnit, int X, int Y, int Size)
{
    /// <summary>How far from <see cref="Eye"/> anything in the view can be, in metres: its far corners. Endless when nobody has said.</summary>
    public float Reach { get; init; } = float.PositiveInfinity;
}

/// <summary>
/// Gets a frame's point and spot lights ready for the GPU. Lights whose reach misses the
/// view are dropped. Those that cast a shadow are given tiles of the shadow atlas, sized by
/// how big they look, and the nearest and biggest go first: when they don't all fit every
/// light's tiles get smaller, and then the rest get none. No Vulkan here, so it can be tested on its own.
/// </summary>
internal sealed class LocalLights
{
    /// <summary>Must match CLUSTER_X, CLUSTER_Y, CLUSTER_Z and CLUSTER_LIGHTS in Shaders/light_data.glsl.</summary>
    public const int ClusterX = 16;
    public const int ClusterY = 9;
    public const int ClusterZ = 24;
    public const int ClusterCount = ClusterX * ClusterY * ClusterZ;
    public const int ClusterLights = 256;

    /// <summary>
    /// Bytes of one frame's cluster lists: a count per cluster, then two words of reflection probe bits per
    /// cluster, then two light indices to a word.
    /// </summary>
    public const int ClusterBytes = ClusterCount * sizeof(uint) * (1 + 2 + ClusterLights / 2);

    public const int MinTile = ShadowTileAtlas.MinTile;
    public const int MaxTile = ShadowTileAtlas.MaxTile;
    public const int MaxTiles = ShadowTileAtlas.MaxTiles;

    /// <summary>How close to a light its shadow starts, in metres.</summary>
    public const float ShadowNear = ShadowTileAtlas.ShadowNear;

    // Under perspective the slices start no nearer than this, as they grow from the nearest.
    private const float NearestSlice = 0.05f;

    private readonly int[] _kept = new int[LocalLight.MaxPerFrame];
    private readonly int[] _shadowed = new int[LocalLight.MaxPerFrame];
    private readonly float[] _priority = new float[LocalLight.MaxPerFrame];
    private readonly float[] _pixels = new float[LocalLight.MaxPerFrame];
    private readonly ShadowTileAtlas _atlas = new();
    private readonly List<LightCookie> _cookies = new(LightCookie.MaxPerFrame);

    /// <summary>The cookies the lights <see cref="Prepare"/> wrote use, in the order of their slots.</summary>
    public IReadOnlyList<LightCookie> Cookies => _cookies;

    /// <summary>How many lights reach the view, written to the front of the GPU list.</summary>
    public int LightCount { get; private set; }

    /// <summary>How many texels across the atlas the tiles were placed in is, at most <see cref="ShadowTileAtlas.AtlasSize"/>.</summary>
    public int AtlasSize => _atlas.Size;

    /// <summary>
    /// The nearest and furthest depth from the camera any kept light reaches, widened to the depths
    /// <see cref="Prepare"/> was asked to cover as well.
    /// </summary>
    public float NearDepth { get; private set; }
    public float FarDepth { get; private set; }

    /// <summary>Whether the view is parallel, so the clusters' slices are even.</summary>
    public bool Parallel { get; private set; }

    public ReadOnlySpan<ShadowView> Tiles => _atlas.Views;

    /// <summary>
    /// Picks the lights the view needs and their shadow tiles, and writes them out for the
    /// shaders, for a <paramref name="camera"/> at a view and projection drawing a picture of a height in pixels.
    /// <paramref name="gpuLights"/> needs room for every light and
    /// <paramref name="gpuTiles"/> for <see cref="MaxTiles"/>. With <paramref name="shadows"/>
    /// false no light gets a tile, as if none cast a shadow. <paramref name="maskChannels"/> gives,
    /// by <see cref="LocalLight.Key"/>, the baked shadow mask's channel of each light that has one;
    /// the rest get -1, so the lighting never reads the mask for them. The clusters' slices also
    /// reach over <paramref name="cover"/>, the depths the reflection probes' boxes span, so the
    /// clusters can mark the probes too.
    /// </summary>
    public void Prepare(
        ReadOnlySpan<LocalLight> lights,
        in (Matrix4x4 View, Matrix4x4 Projection, int ScreenHeight) camera,
        Span<GpuLocalLight> gpuLights,
        Span<GpuShadowTile> gpuTiles,
        bool shadows = true,
        IReadOnlyDictionary<int, int>? maskChannels = null,
        (float Near, float Far)? cover = null)
    {
        if (lights.Length > LocalLight.MaxPerFrame)
        {
            throw new ArgumentException(
                $"A frame can have at most {LocalLight.MaxPerFrame} point and spot lights, not {lights.Length}.", nameof(lights));
        }

        var (view, projection, screenHeight) = camera;
        var viewProjection = view * projection;
        var frustum = new DetailView(viewProjection, Vector3.Zero, 0f, 0f, 0f);
        var (pixelsAtOneUnit, pixelsPerUnit) = Projection.PixelScale(projection, screenHeight);
        Parallel = projection.M34 == 0f;

        var lightCamera = new LightCamera(view, frustum, pixelsAtOneUnit, pixelsPerUnit);
        var (shadowed, nearest, furthest) = KeepSeen(lights, lightCamera, shadows, cover);
        if (Parallel)
        {
            (NearDepth, FarDepth) = (nearest, MathF.Max(furthest, nearest + 0.01f));
        }
        else
        {
            float near = MathF.Max(MathF.Max(nearest, projection.M43), NearestSlice);
            (NearDepth, FarDepth) = (near, MathF.Max(furthest, near * 1.01f));
        }

        var seen = new SeenLights(
            _kept.AsSpan(0, LightCount), _pixels.AsSpan(0, LightCount), _shadowed.AsSpan(0, shadowed), _priority.AsSpan(0, shadowed));
        _atlas.Place(lights, seen, gpuTiles);
        WriteLights(lights, frustum, gpuLights, shadows, maskChannels);
    }

    /// <summary>What <see cref="KeepSeen"/> needs to know of the camera.</summary>
    private readonly record struct LightCamera(Matrix4x4 View, DetailView Frustum, float PixelsAtOneUnit, float PixelsPerUnit);

    /// <summary>
    /// Keeps the lights whose reach the camera sees, with how big each looks, and lists those that cast a shadow. Sets
    /// <see cref="LightCount"/>, and returns how many cast a shadow and the depths the kept lights reach, widened to
    /// <paramref name="cover"/>.
    /// </summary>
    private (int Shadowed, float Nearest, float Furthest) KeepSeen(
        ReadOnlySpan<LocalLight> lights, in LightCamera camera, bool shadows, (float Near, float Far)? cover)
    {
        int kept = 0;
        int shadowed = 0;
        float nearest = cover?.Near ?? float.MaxValue;
        float furthest = cover?.Far ?? float.MinValue;
        for (int i = 0; i < lights.Length; i++)
        {
            ref readonly var light = ref lights[i];
            if (light.Range <= 0f || !camera.Frustum.CanSee(new Vector4(light.Position, light.Range)))
            {
                continue;
            }

            var seen = Vector3.Transform(light.Position, camera.View);
            float depth = -seen.Z;
            nearest = MathF.Min(nearest, depth - light.Range);
            furthest = MathF.Max(furthest, depth + light.Range);

            // How many pixels the light's reach spans on screen, from its middle to its edge.
            float pixels = light.Range
                * (camera.PixelsPerUnit + camera.PixelsAtOneUnit / MathF.Max(seen.Length(), light.Range));
            _pixels[kept] = pixels;
            if (shadows && light.CastsShadow)
            {
                _shadowed[shadowed] = kept;
                _priority[shadowed] = -pixels; // Biggest first.
                shadowed++;
            }

            _kept[kept++] = i;
        }

        LightCount = kept;
        return (shadowed, nearest, furthest);
    }

    // Writes the kept lights for the GPU, then the rest that have a range, and sets ProbeLightCount.
    private void WriteLights(
        ReadOnlySpan<LocalLight> lights,
        in DetailView frustum,
        Span<GpuLocalLight> gpuLights,
        bool shadows,
        IReadOnlyDictionary<int, int>? maskChannels)
    {
        _cookies.Clear();
        for (int k = 0; k < LightCount; k++)
        {
            ref readonly var light = ref lights[_kept[k]];
            gpuLights[k] = ToGpu(light, (_atlas.TileOf(k), CookieSlot(light)), shadows && light.CastsShadow, maskChannels);
        }

        // Light probes behind the camera still see the lights the view misses, so those follow, with no shadow tile.
        // Traced probe updates still trace their shadows, so they are marked as casting one.
        int all = LightCount;
        for (int i = 0; i < lights.Length; i++)
        {
            ref readonly var light = ref lights[i];
            if (light.Range > 0f && !frustum.CanSee(new Vector4(light.Position, light.Range)))
            {
                gpuLights[all++] = ToGpu(light, (-1f, CookieSlot(light)), shadows && light.CastsShadow, maskChannels);
            }
        }

        ProbeLightCount = all;
    }

    /// <summary>
    /// How many lights the GPU list holds: the <see cref="LightCount"/> that reach the view, then every other light
    /// with a range, which only light probe updates read.
    /// </summary>
    public int ProbeLightCount { get; private set; }

    // The slot of a spot's cookie among the frame's, taking the next one for a cookie not seen yet; -1 for none.
    private int CookieSlot(in LocalLight light)
    {
        if (light.Cookie is not { } cookie || !light.IsSpot)
        {
            return -1;
        }

        int slot = _cookies.IndexOf(cookie);
        if (slot >= 0)
        {
            return slot;
        }

        if (_cookies.Count == LightCookie.MaxPerFrame)
        {
            throw new ArgumentException(
                $"A frame's lights can use at most {LightCookie.MaxPerFrame} different cookies. Share them between lights.");
        }

        _cookies.Add(cookie);
        return _cookies.Count - 1;
    }

    private static GpuLocalLight ToGpu(
        in LocalLight light, (float Tile, int Cookie) slots, bool castsShadow, IReadOnlyDictionary<int, int>? maskChannels)
    {
        float cosOuter = MathF.Cos(light.OuterAngle);
        float cosInner = MathF.Cos(MathF.Min(light.InnerAngle, light.OuterAngle));
        int maskChannel = -1;
        if (maskChannels is not null && maskChannels.TryGetValue(light.Key, out int channel))
        {
            maskChannel = channel;
        }

        var gpu = new GpuLocalLight
        {
            PositionRange = new Vector4(light.Position, light.Range),
            RadianceShadow = new Vector4(light.Radiance, slots.Tile),
            DirectionCone = light.IsSpot
                ? new Vector4(Vector3.Normalize(light.Direction), cosOuter)
                : new Vector4(light.AreaRight, light.AreaRight == Vector3.Zero ? -2f : light.Disk ? -4f : -3f),
            Fade = new Vector4(1f / MathF.Max(cosInner - cosOuter, 1e-4f), RadiusOf(light), light.Volumetric,
                GpuLocalLight.ShadowFlags(castsShadow, maskChannel)),
            Falloff = GpuLocalLight.FalloffOf(light),
            Cookie = light.AreaRight == Vector3.Zero
                ? GpuLocalLight.CookieOf(light, slots.Cookie)
                : new Vector4(light.AreaUp, 0f),
        };
        if (light.AreaRight != Vector3.Zero)
        {
            // Physical area lights have no cone fade, drawn falloff or spot cookie.
            gpu.ApplyEmission(light);
        }

        return gpu;
    }

    /// <summary>The radius the shaders use: the light's own, or the default when it's 0 or not a size.</summary>
    internal static float RadiusOf(in LocalLight light) =>
        light.Radius > 0f && float.IsFinite(light.Radius) ? light.Radius : LocalLight.DefaultRadius;

}
