using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>One copy in a ShaderBuffer drawn by ViewShaderInputs.Placed, matching placings.glsl.</summary>
/// <param name="Model">The copy's world transform.</param>
/// <param name="Swim">Amplitude, body length, phase and an unused word. Leave zero for a rigid copy.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Placing(Matrix4x4 Model, Vector4 Swim = default)
{
    /// <summary>Stride in bytes for allocation and partial writes.</summary>
    public const int Size = PlacedDraw.PlacingSize;
}
