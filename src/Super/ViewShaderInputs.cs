using System.Numerics;
using Rendition;

namespace Super;

/// <summary>Values and textures shared by the surface shaders drawn in one frame.</summary>
public sealed class ViewShaderInputs
{
    private readonly Vector4[] _values = new Vector4[FrameShaderInputs.MaxValues];
    private readonly (TextureRef? Texture, ShaderFrameTexture? Writable)[] _textures =
        new (TextureRef?, ShaderFrameTexture?)[FrameShaderInputs.MaxTextures];

    private readonly List<(string Shader, int Slot, ComputeGroups Groups, Vector4 Parameters)> _compute = [];

    private readonly List<ShaderBuffer> _readBacks = [];

    internal ReadOnlySpan<(string Shader, int Slot, ComputeGroups Groups, Vector4 Parameters)> Compute =>
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_compute);

    internal NamedBindings<ShaderBuffer> Buffers { get; } = new(FrameShaderBuffer.MaxPerFrame, "shader buffers");

    internal ReadOnlySpan<ShaderBuffer> ReadBacks => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_readBacks);

    internal NamedBindings<ShaderFrameTexture> Named { get; } = new(FrameShaderImage.MaxPerFrame, "named textures");

    internal ViewPlacedModels PlacedModels { get; } = new();

    internal ReadOnlySpan<Vector4> Values => _values;
    internal ReadOnlySpan<(TextureRef? Texture, ShaderFrameTexture? Writable)> Textures => _textures;

    /// <summary>Sets a value read by shaderFrameValue, from slot 0 to 7.</summary>
    public void Value(int slot, Vector4 value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _values.Length);
        _values[slot] = value;
    }

    /// <summary>Sets a texture read by shaderFrameTexture, from slot 0 to 3. Null reads as white.</summary>
    public void Texture(int slot, TextureRef? texture)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _textures.Length);
        _textures[slot] = (texture, null);
    }

    /// <summary>Sets a writable texture in a shared slot, from 0 to 3.</summary>
    public void WritableTexture(int slot, ShaderFrameTexture texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _textures.Length);
        _textures[slot] = (null, texture);
    }

    /// <summary>
    /// Binds a texture for this frame's compute shaders by the name their GLSL gives it: an <c>image2D</c> they read and
    /// write texel by texel, which needs a compute-writable texture, or a <c>sampler2D</c> they read smoothed and
    /// repeating. The texture needs no slot, and keeps what the shaders wrote until it is disposed. Binding a name
    /// again replaces it.
    /// </summary>
    public void Texture(string name, ShaderFrameTexture texture)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(texture);
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        Named.Bind(name, texture);
    }

    /// <summary>
    /// Queues a compute shader from the Shaders folder against a writable frame texture slot, which it writes as
    /// <c>outputImage</c>. It also binds the frame's <see cref="Buffer"/>s it declares.
    /// </summary>
    public void Dispatch(string shader, int slot, ComputeGroups groups, Vector4 parameters = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _textures.Length);
        Queue(shader, slot, groups, parameters);
    }

    /// <summary>
    /// Queues a compute shader from the Shaders folder that reads and writes only the frame's <see cref="Buffer"/>s it
    /// declares. Dispatches run in the order they are queued, each seeing what the ones before it wrote.
    /// </summary>
    public void Dispatch(string shader, ComputeGroups groups, Vector4 parameters = default) => Queue(shader, -1, groups, parameters);

    private void Queue(string shader, int slot, ComputeGroups groups, Vector4 parameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(shader);
        if (_compute.Count == FrameComputeDispatch.MaxPerFrame)
        {
            throw new InvalidOperationException($"At most {FrameComputeDispatch.MaxPerFrame} compute dispatches fit in a frame.");
        }

        _compute.Add((shader, slot, groups, parameters));
    }

    /// <summary>
    /// Binds a buffer for this frame's compute shaders by the instance name their GLSL gives it, such as <c>items</c>
    /// in <c>buffer Items { … } items;</c>, or by the block's name when it has none. Binding a name again replaces it.
    /// </summary>
    public void Buffer(string name, ShaderBuffer buffer)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(buffer);
        Buffers.Bind(name, buffer);
    }

    /// <summary>
    /// Copies a readable buffer back to the CPU after this frame's dispatches, for <see cref="ShaderBuffer.TryRead"/> a
    /// few frames later. While an earlier copy is still on its way, the frame doesn't copy it again.
    /// </summary>
    public void ReadBack(ShaderBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (!buffer.Readable)
        {
            throw new ArgumentException("Only a buffer made readable can be read back.", nameof(buffer));
        }

        if (!_readBacks.Contains(buffer))
        {
            _readBacks.Add(buffer);
        }
    }

    /// <summary>
    /// Draws <paramref name="count"/> copies of <paramref name="model"/> where this frame's compute shaders placed them in
    /// <paramref name="placings"/>, after they run, each copy a <c>Placing</c> from <c>placings.glsl</c>: a model matrix and
    /// a swim. The copies are lit and cast the sun's shadow like any model. <paramref name="center"/> and
    /// <paramref name="radius"/> are a ball that holds every copy, so the draw is skipped when the camera can't see it.
    /// <paramref name="color"/> tints every copy. <paramref name="first"/> is the first placing drawn, so several calls can
    /// each draw a range of one buffer, such as one colour each.
    /// </summary>
    public void Placed(ModelRef model, ShaderBuffer placings, int count, Vector3 center, float radius, Vector3? color = null, int first = 0) =>
        PlacedModels.Add(model, placings, (first, count), new Vector4(center, radius), color);

    internal void Clear()
    {
        Array.Clear(_values);
        Array.Clear(_textures);
        _compute.Clear();
        Buffers.Clear();
        _readBacks.Clear();
        Named.Clear();
        PlacedModels.Clear();
    }
}
