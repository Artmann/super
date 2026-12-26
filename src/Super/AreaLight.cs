using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A one-sided rectangle, its inscribed disk or a radial tube. Right and Up run from the centre to the edges in metres.
/// Their cross product points towards the lit side. An entity transform moves and scales both axes.
/// </summary>
[SceneComponent]
public readonly record struct AreaLight(Vector3 Position, Vector3 Right, Vector3 Up, Vector3 Color, float Range)
{
    /// <summary>Light the inscribed ellipse instead of the full rectangle.</summary>
    public bool Disk { get; init; }

    /// <summary>Emit around Right as a tube. Up sets its radius. Mutually exclusive with Disk.</summary>
    public bool Tube { get; init; }

    /// <summary>Optional grayscale emission mask, reduced to four regions. Set from code.</summary>
    public LightCookie? Emission { get; init; }
}
