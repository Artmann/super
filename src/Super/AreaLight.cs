using System.Numerics;

namespace Super;

/// <summary>
/// A one-sided rectangle, or its inscribed disk. Right and Up run from the centre to the edges in metres.
/// Their cross product points towards the lit side. An entity transform moves and scales both axes.
/// </summary>
[SceneComponent]
public readonly record struct AreaLight(Vector3 Position, Vector3 Right, Vector3 Up, Vector3 Color, float Range)
{
    /// <summary>Light the inscribed ellipse instead of the full rectangle.</summary>
    public bool Disk { get; init; }
}
