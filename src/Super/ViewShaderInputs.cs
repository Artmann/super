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

    internal ReadOnlySpan<(string Shader, int Slot, ComputeGroups Groups, Vector4 Parameters)> Compute =>
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_compute);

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
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _textures.Length);
        _textures[slot] = (null, texture);
    }

    /// <summary>Queues a compute shader from the Shaders folder against a writable frame texture slot.</summary>
    public void Dispatch(string shader, int slot, ComputeGroups groups, Vector4 parameters = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(shader);
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _textures.Length);
        if (_compute.Count == FrameComputeDispatch.MaxPerFrame)
        {
            throw new InvalidOperationException($"At most {FrameComputeDispatch.MaxPerFrame} compute dispatches fit in a frame.");
        }

        _compute.Add((shader, slot, groups, parameters));
    }

    internal void Clear()
    {
        Array.Clear(_values);
        Array.Clear(_textures);
        _compute.Clear();
    }
}
