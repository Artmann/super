using System.Numerics;

namespace Rendition;

/// <summary>
/// A compute dispatch before the scene is rendered. <see cref="Texture"/> is the RGBA8 storage image the shader
/// writes as <c>outputImage</c>, or null for a shader that has none. Either kind also binds the frame's buffers and
/// <see cref="FrameShaderImage"/>s it declares.
/// </summary>
public readonly record struct FrameComputeDispatch(string Shader, TextureHandle? Texture, ComputeGroups Groups, Vector4 Parameters)
{
    /// <summary>How many dispatches fit in a frame, enough for a simulation of several kernels stepped several times.</summary>
    public const int MaxPerFrame = 128;
}

/// <summary>How many workgroups to dispatch along each axis.</summary>
public readonly record struct ComputeGroups(int X, int Y = 1, int Z = 1)
{
    internal bool Valid => X is >= 1 and <= 65535 && Y is >= 1 and <= 65535 && Z is >= 1 and <= 65535;
}

/// <summary>
/// A storage buffer the frame's compute shaders bind by <see cref="Name"/>: the instance name GLSL gives the block,
/// such as <c>fish</c> in <c>buffer Fish { … } fish;</c>, or the block's name when it has none.
/// </summary>
public readonly record struct FrameShaderBuffer(string Name, StorageBufferHandle Buffer)
{
    public const int MaxPerFrame = 32;
}

/// <summary>
/// A texture the frame's compute shaders bind by <see cref="Name"/>, the name GLSL gives it: an <c>image2D</c> to read
/// and write texel by texel, which needs a texture made for compute writes, or a <c>sampler2D</c> to read.
/// </summary>
public readonly record struct FrameShaderImage(string Name, TextureHandle Texture)
{
    public const int MaxPerFrame = 16;
}
