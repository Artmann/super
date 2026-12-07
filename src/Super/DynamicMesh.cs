using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A mesh made in code that the game writes again whenever it changes, such as a batch of sprites rebuilt as they move.
/// Made with <see cref="ContentModels.DynamicMesh"/> and drawn through <see cref="Model"/> like any other model. Each
/// <see cref="Write"/> copies the triangles into arrays the mesh keeps, and the window sends them before the next frame
/// draws, into GPU buffers it keeps too, so writing it every frame allocates nothing once the arrays are big enough.
/// It has no detail, so it's never culled or simplified, rays leave it out, and it can't be drawn static. It draws
/// nothing until its first write.
/// </summary>
public sealed class DynamicMesh : IDisposable
{
    private readonly ContentModels _models;
    private Vertex[] _vertices = [];
    private uint[] _indices = [];
    private Vector4[] _channels = [];

    internal DynamicMesh(ContentModels models, Surface surface, bool channels)
    {
        _models = models;
        Surface = surface;
        HasChannels = channels;
    }

    /// <summary>What draws the mesh, with <c>view.Model</c>.</summary>
    public ModelRef Model { get; internal set; }

    /// <summary>How the mesh looks, as for <see cref="Content.Mesh"/>.</summary>
    public Surface Surface { get; }

    /// <summary>
    /// Whether each write gives <see cref="GeneratedMesh.ChannelsPerVertex"/> channels per vertex, for a surface shader
    /// that includes channels.glsl.
    /// </summary>
    public bool HasChannels { get; }

    /// <summary>How many vertices the last write gave.</summary>
    public int VertexCount { get; private set; }

    /// <summary>How many indices the last write gave.</summary>
    public int IndexCount { get; private set; }

    /// <summary>Whether <see cref="Dispose"/> has let go of the mesh.</summary>
    public bool IsDisposed { get; internal set; }

    /// <summary>Whether a write is waiting to be sent to the GPU.</summary>
    internal bool Unsent { get; set; }

    internal ReadOnlySpan<Vertex> Vertices => _vertices.AsSpan(0, VertexCount);

    internal ReadOnlySpan<uint> Indices => _indices.AsSpan(0, IndexCount);

    internal ReadOnlySpan<Vector4> Channels => HasChannels ? _channels.AsSpan(0, VertexCount * GeneratedMesh.ChannelsPerVertex) : default;

    /// <summary>
    /// Replaces the mesh's triangles: three indices each, into <paramref name="vertices"/>. A mesh made with channels
    /// takes <see cref="GeneratedMesh.ChannelsPerVertex"/> per vertex. The spans are copied at once, so the caller can
    /// reuse them; the arrays the mesh copies into grow only when a write is bigger than any before it.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The indices aren't whole triangles, an index is past the last vertex, or the channels don't match the vertices.
    /// </exception>
    public void Write(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<Vector4> channels = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (indices.Length % 3 != 0)
        {
            throw new ArgumentException($"A mesh's indices are whole triangles, three each, not {indices.Length}.", nameof(indices));
        }

        int channelCount = HasChannels ? vertices.Length * GeneratedMesh.ChannelsPerVertex : 0;
        if (channels.Length != channelCount)
        {
            throw new ArgumentException(HasChannels
                ? $"The mesh was made with channels, {GeneratedMesh.ChannelsPerVertex} per vertex: {channelCount} for its {vertices.Length} vertices, not {channels.Length}."
                : "The mesh was made without channels, so none can be written.", nameof(channels));
        }

        foreach (uint index in indices)
        {
            if (index >= (uint)vertices.Length)
            {
                throw new ArgumentException($"Index {index} is past the last of the {vertices.Length} vertices.", nameof(indices));
            }
        }

        Fit(ref _vertices, vertices.Length);
        Fit(ref _indices, indices.Length);
        Fit(ref _channels, channels.Length);
        vertices.CopyTo(_vertices);
        indices.CopyTo(_indices);
        channels.CopyTo(_channels);
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        Unsent = true;
    }

    /// <summary>Lets go of the mesh. The window frees its buffers, and drawing <see cref="Model"/> afterwards fails.</summary>
    public void Dispose()
    {
        if (!IsDisposed)
        {
            _models.Unload(Model);
        }
    }

    // Grows an array to hold at least `length`, to twice its size or more, so a mesh that grows a little each frame
    // doesn't make a new array each time.
    private static void Fit<T>(ref T[] array, int length)
    {
        if (array.Length < length)
        {
            array = new T[Math.Max(length, array.Length * 2)];
        }
    }
}
