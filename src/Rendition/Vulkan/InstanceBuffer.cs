using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// Where one copy reads its baked light, as gbuffer.vert reads it from set 0, binding 10: its lightmap rectangle, which
/// moves the second uv onto the page, and the bindless indices of the page's irradiance, direction and shadow mask
/// textures. Must match LightmapRect in Shaders/instances.glsl.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuLightmapRect
{
    /// <summary>xy scale and zw offset from the second uv to 0 to 1 on the page.</summary>
    public Vector4 ScaleOffset;
    public int Irradiance;
    public int Direction;

    /// <summary>The shadow mask's texture, or -1 when the bake has none, which reads as fully lit.</summary>
    public int Mask;

    /// <summary>The page's number in the bake, or -1 for a copy with no lightmap.</summary>
    public int Page;

    /// <summary>
    /// The placed chunk this copy belongs to, its index in the frame's chunk buffer (set 0, binding 11), so its bake is
    /// relit by the frame's sky and suns turned into that chunk's space; or -1 for none. Set per copy by
    /// <see cref="InstanceBuffer.AddCopies"/>, since every copy of a chunk shares one rectangle.
    /// </summary>
    public int Chunk;
    private int _pad0;
    private int _pad1;
    private int _pad2;

    /// <summary>A copy with no lightmap: it is lit live, as if no bake were loaded.</summary>
    public static GpuLightmapRect None => new() { Irradiance = -1, Direction = -1, Mask = -1, Page = -1, Chunk = -1 };
}

/// <summary>
/// What one copy has of its own, as the scene's vertex shaders read it from set 0, binding 2: where it stands and how
/// it swims. Laid out as std430 has it: 80 bytes. Must match Instance in Shaders/instances.glsl.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuInstance
{
    public Matrix4x4 Model;

    /// <summary>
    /// The swim's amplitude, body length and phase, as <see cref="SwimMotion"/> has them, and in w how much of the copy is
    /// drawn: see <see cref="DrawItem.Dither"/>. For a non-swimming skin, z holds the first bone instead.
    /// </summary>
    public Vector4 Swim;
}

/// <summary>
/// One frame's model matrices and swims, one for each copy drawn, which the scene's vertex shaders
/// read by <c>gl_InstanceIndex</c> (set 0, binding 2, in Shaders/instances.glsl), and beside
/// them where each copy stood last frame, for motion vectors (binding 9), and where it reads its
/// baked light (binding 10). It grows to fit, but only before a frame is recorded, since the
/// frame's descriptor set points at it.
/// </summary>
internal sealed unsafe class InstanceBuffer : IDisposable
{
    private const int StartingCapacity = 4096;

    private readonly GpuDevice _gpu;
    private CpuBuffer _buffer;
    private CpuBuffer _previous;
    private CpuBuffer _lightmaps;

    public InstanceBuffer(GpuDevice gpu)
    {
        _gpu = gpu;
        (_buffer, _previous, _lightmaps) = Create(gpu, StartingCapacity);
        Capacity = StartingCapacity;
    }

    /// <summary>The whole buffer of each copy's <see cref="GpuInstance"/>, for the frame group.</summary>
    public BufferId Models => _buffer.Id;

    /// <summary>Where each copy stood last frame, as <see cref="PreviousInstance"/>s.</summary>
    public BufferId Previous => _previous.Id;

    /// <summary>Where each copy reads its baked light, as <see cref="GpuLightmapRect"/>s.</summary>
    public BufferId LightmapRects => _lightmaps.Id;

    public int Capacity { get; private set; }

    /// <summary>How many matrices this frame has written so far.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Where the draws added now stood last frame. Set while the G-buffer pass records the frame's own draws; null
    /// otherwise, which gives every copy no last frame.
    /// </summary>
    public MotionHistory? History { get; set; }

    /// <summary>
    /// The loaded space bake's lightmap rectangles, by <see cref="DrawItem.BakeId"/>, read by every copy not in a
    /// relit chunk. Set while the G-buffer pass records, a reflection capture's included; null otherwise, and a copy it
    /// doesn't hold gets <see cref="GpuLightmapRect.None"/>.
    /// </summary>
    public IReadOnlyDictionary<ulong, GpuLightmapRect>? Lightmaps { get; set; }

    /// <summary>
    /// The chunk each of the draws being recorded belongs to, by its index among them, or -1 for none. Set while the
    /// G-buffer pass records the camera's draws; null otherwise, so a reflection capture's copies of a chunk are lit live.
    /// </summary>
    public int[]? Chunks { get; set; }

    /// <summary>
    /// Each relit chunk's lightmap rectangles, by chunk, or null for a chunk not relit. A copy in a chunk reads only its
    /// own chunk's, never the space's or another chunk's: copies of one chunk name may hold different bakes whose ids
    /// match. Set along with <see cref="Chunks"/>.
    /// </summary>
    public IReadOnlyDictionary<ulong, GpuLightmapRect>?[]? ChunkLightmaps { get; set; }

    /// <summary>
    /// Empties the buffer for a frame that writes at most <paramref name="count"/> matrices, and keeps the first
    /// <paramref name="reserved"/> of them, with no lightmap, for copies a compute pass fills.
    /// Returns true when it had to grow, so the descriptor must point at the new buffer.
    /// Call it only once the GPU is done with this frame.
    /// </summary>
    public bool Reset(int count, int reserved = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reserved, count);
        bool grew = count > Capacity;
        if (grew)
        {
            int capacity = Math.Max(count, Capacity * 2);
            _buffer.Dispose();
            _previous.Dispose();
            _lightmaps.Dispose();
            (_buffer, _previous, _lightmaps) = Create(_gpu, capacity);
            Capacity = capacity;
        }

        if (reserved > 0)
        {
            _lightmaps.Items<GpuLightmapRect>(0, reserved).Fill(GpuLightmapRect.None);
            _lightmaps.Mark(0, reserved * (long)sizeof(GpuLightmapRect));
        }

        Count = reserved;
        return grew;
    }

    /// <summary>
    /// Writes the next copies' matrices and swims, where they stood last frame and their lightmaps, one for each of
    /// <paramref name="copies"/>, which index <paramref name="draws"/>, and returns where the first went. A copy's index
    /// also finds its chunk in <see cref="Chunks"/>. Each buffer is marked once for the whole run, so a frame of
    /// thousands of copies marks a few ranges rather than one per copy.
    /// </summary>
    public int AddCopies(ReadOnlySpan<DrawItem> draws, ReadOnlySpan<int> copies)
    {
        int first = AddPlacings(draws, copies);
        var previous = _previous.Items<PreviousInstance>(first * (long)sizeof(PreviousInstance), copies.Length);
        var lightmaps = _lightmaps.Items<GpuLightmapRect>(first * (long)sizeof(GpuLightmapRect), copies.Length);
        for (int i = 0; i < copies.Length; i++)
        {
            int index = copies[i];
            ref readonly var draw = ref draws[index];
            previous[i] = History is { } history ? history.Previous(draw) : PreviousInstance.None(draw);
            lightmaps[i] = LightmapOf(draw, index);
        }

        _previous.Mark(first * (long)sizeof(PreviousInstance), copies.Length * (long)sizeof(PreviousInstance));
        _lightmaps.Mark(first * (long)sizeof(GpuLightmapRect), copies.Length * (long)sizeof(GpuLightmapRect));
        return first;
    }

    /// <summary>
    /// Writes only the next copies' matrices and swims, and returns where the first went, for a pass whose shaders read
    /// nothing else of a copy, as a shadow's don't. Where they stood last frame and their lightmaps are left as they
    /// were, which is whatever an earlier frame wrote there.
    /// </summary>
    public int AddPlacings(ReadOnlySpan<DrawItem> draws, ReadOnlySpan<int> copies)
    {
        if (Count + copies.Length > Capacity)
        {
            throw new InvalidOperationException($"This frame draws more than the {Capacity} copies it made room for.");
        }

        int first = Count;
        var models = _buffer.Items<GpuInstance>(first * (long)sizeof(GpuInstance), copies.Length);
        for (int i = 0; i < copies.Length; i++)
        {
            ref readonly var draw = ref draws[copies[i]];
            models[i] = new GpuInstance
            {
                Model = draw.Transform,
                // Every bone index fits exactly in a float. Keep the 80-byte stride for rigid scenes.
                Swim = DrawOrder.SkinKey(draw) == DrawOrder.PerInstanceSkin
                    ? new Vector4(0, 0, draw.Bones.First, draw.Dither)
                    : new Vector4(draw.Swim.Amplitude, draw.Swim.BodyLength, draw.Swim.Phase, draw.Dither),
            };
        }

        _buffer.Mark(first * (long)sizeof(GpuInstance), copies.Length * (long)sizeof(GpuInstance));
        Count += copies.Length;
        return first;
    }

    // The lightmap a copy reads: its chunk's when it is in a relit chunk, otherwise the space's, or none.
    private GpuLightmapRect LightmapOf(in DrawItem draw, int index)
    {
        int chunk = Chunks is { } chunks ? chunks[index] : -1;
        var rects = chunk >= 0 ? ChunkLightmaps?[chunk] : Lightmaps;
        if (draw.BakeId == 0 || rects is null || !rects.TryGetValue(draw.BakeId, out var rect))
        {
            return GpuLightmapRect.None;
        }

        rect.Chunk = chunk;
        return rect;
    }

    public void Dispose()
    {
        _buffer.Dispose();
        _previous.Dispose();
        _lightmaps.Dispose();
    }

    // Each copy's buffers, written a run of copies at a time and marked once per run.
    private static (CpuBuffer Models, CpuBuffer Previous, CpuBuffer Lightmaps) Create(GpuDevice gpu, int capacity) => (
        CpuBuffer.Create(gpu, (long)capacity * sizeof(GpuInstance), BufferUsage.Storage),
        CpuBuffer.Create(gpu, (long)capacity * sizeof(PreviousInstance), BufferUsage.Storage),
        CpuBuffer.Create(gpu, (long)capacity * sizeof(GpuLightmapRect), BufferUsage.Storage));
}
