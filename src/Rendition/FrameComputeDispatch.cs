using System.Numerics;

namespace Rendition;

/// <summary>A compute dispatch writing one RGBA8 storage image before the scene is rendered.</summary>
public readonly record struct FrameComputeDispatch(string Shader, TextureHandle Texture, ComputeGroups Groups, Vector4 Parameters)
{
    public const int MaxPerFrame = 16;
}

/// <summary>How many workgroups to dispatch along each axis.</summary>
public readonly record struct ComputeGroups(int X, int Y = 1, int Z = 1)
{
    internal bool Valid => X is >= 1 and <= 65535 && Y is >= 1 and <= 65535 && Z is >= 1 and <= 65535;
}
