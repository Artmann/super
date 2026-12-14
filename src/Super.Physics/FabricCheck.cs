namespace Super.Physics;

/// <summary>Checks that each of a <see cref="Fabric"/>'s values is in its range.</summary>
internal static class FabricCheck
{
    /// <summary>Throws if a value is out of its range, naming it.</summary>
    internal static void Check(Fabric fabric)
    {
        Above(fabric.MassPerSquareMetre, nameof(Fabric.MassPerSquareMetre));
        AtLeast(fabric.Compliance, 0f, nameof(Fabric.Compliance));
        AtLeast(fabric.ShearCompliance, 0f, nameof(Fabric.ShearCompliance));
        AtLeast(fabric.BendCompliance, 0f, nameof(Fabric.BendCompliance));
        AtLeast(fabric.TetherSlack, 1f, nameof(Fabric.TetherSlack));
        Above(fabric.MaxSpeed, nameof(Fabric.MaxSpeed));
        AtLeast(fabric.LinearDamping, 0f, nameof(Fabric.LinearDamping));
        AtLeast(fabric.Friction, 0f, nameof(Fabric.Friction));
        AtLeast(fabric.Thickness, 0f, nameof(Fabric.Thickness));
        AtLeast(fabric.Drag, 0f, nameof(Fabric.Drag));
        AtLeast(fabric.Lift, 0f, nameof(Fabric.Lift));
        if (!(fabric.Restitution >= 0f && fabric.Restitution <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(Fabric.Restitution), fabric.Restitution, "A fabric's Restitution must be from 0 to 1.");
        }

        if (!float.IsFinite(fabric.GravityFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(Fabric.GravityFactor), fabric.GravityFactor, "A fabric's GravityFactor must be a finite number.");
        }

        if (fabric.Iterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(Fabric.Iterations), fabric.Iterations, "A fabric's Iterations must be 1 or more.");
        }

        if (!Enum.IsDefined(fabric.Bend))
        {
            throw new ArgumentOutOfRangeException(nameof(Fabric.Bend), fabric.Bend, "A fabric's Bend must be None, Distance or Angle.");
        }

        if (!Enum.IsDefined(fabric.Tethers))
        {
            throw new ArgumentOutOfRangeException(nameof(Fabric.Tethers), fabric.Tethers, "A fabric's Tethers must be None, Straight or AlongCloth.");
        }
    }

    private static void Above(float value, string name)
    {
        if (!Numbers.IsAboveZero(value))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A fabric's {name} must be a finite number above 0.");
        }
    }

    private static void AtLeast(float value, float least, string name)
    {
        if (!(float.IsFinite(value) && value >= least))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A fabric's {name} must be a finite number, {(least == 0f ? "0" : "1")} or more.");
        }
    }
}
