using System.Numerics;
using Rendition;

namespace Super.Cook.Models;

public sealed class LimitSource
{
    public float[] Axis { get; set; } = [1, 0, 0];
    public float Swing { get; set; } = MathF.PI;
    public float Min { get; set; } = -MathF.PI;
    public float Max { get; set; } = MathF.PI;

    internal static Skeleton? Attach(Skeleton? skeleton, Dictionary<string, LimitSource> settings)
    {
        if (skeleton is null)
        {
            return settings.Count == 0 ? null : throw new InvalidDataException("Joint limits require a skeleton.");
        }

        var limits = new Dictionary<int, JointLimit>();
        for (int i = 0; i < skeleton.Count; i++)
        {
            string name = skeleton.Names[i];
            if (name.StartsWith("mixamorig", StringComparison.OrdinalIgnoreCase) &&
                name["mixamorig".Length..].TrimStart(':') is "LeftLeg" or "RightLeg" or "LeftForeArm" or "RightForeArm")
            {
                limits[i] = new JointLimit(i, Vector3.UnitY, 2.8f, -1.6f, 1.6f);
            }
        }

        foreach (var (name, value) in settings)
        {
            int joint = skeleton.IndexOf(name);
            if (joint < 0 || value.Axis.Length != 3)
            {
                throw new InvalidDataException($"Expected an existing joint and a three-component axis for {name}.");
            }

            limits[joint] = new JointLimit(joint, new Vector3(value.Axis), value.Swing, value.Min, value.Max);
        }

        return limits.Count == 0 ? skeleton : skeleton.WithLimits([.. limits.Values]);
    }
}
