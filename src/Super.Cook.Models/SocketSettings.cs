using System.Numerics;
using Rendition;

namespace Super.Cook.Models;

/// <summary>Puts the sockets a model's settings name on its skeleton.</summary>
internal static class SocketSettings
{
    /// <summary>
    /// The skeleton with the settings' sockets on it. Each must name a joint the model has, and have a name of its own
    /// that no joint has. The first that doesn't is returned as a problem, and the skeleton is left as it was.
    /// </summary>
    public static (Skeleton? Skeleton, IReadOnlyList<string> Problems) Attach(List<SocketSource> sources, Skeleton? skeleton)
    {
        if (sources.Count == 0)
        {
            return (skeleton, []);
        }

        if (skeleton is null)
        {
            return (null, ["The settings give sockets, but the model has no skeleton to put them on."]);
        }

        var sockets = new Socket[sources.Count];
        for (int i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            if (Problem(source, sources.Take(i), skeleton) is { } problem)
            {
                return (skeleton, [$"Socket \"{source.Name}\" {problem}"]);
            }

            sockets[i] = new Socket(source.Name, skeleton.IndexOf(source.Joint), Vector(source.Offset), Turn(source.Rotation));
        }

        return (skeleton.WithSockets(sockets), []);
    }

    private static string? Problem(SocketSource source, IEnumerable<SocketSource> before, Skeleton skeleton)
    {
        if (string.IsNullOrWhiteSpace(source.Name))
        {
            return "has no name. Name it, such as \"weapon_r\", to attach things to it by that name.";
        }

        if (skeleton.IndexOf(source.Name) >= 0)
        {
            return "has the name of a joint. Give it a name of its own, so a name finds one place.";
        }

        if (before.Any(other => other.Name == source.Name))
        {
            return "is named twice. Give each socket its own name.";
        }

        if (skeleton.IndexOf(source.Joint) < 0)
        {
            return $"names the joint \"{source.Joint}\", but the model has none called that. It has: {string.Join(", ", skeleton.Names)}.";
        }

        if (source.Offset is { Length: not 3 } || source.Rotation is { Length: not 3 })
        {
            return "needs three numbers for its offset and its rotation: x, y and z.";
        }

        return null;
    }

    private static Vector3 Vector(float[]? xyz) => xyz is null ? Vector3.Zero : new Vector3(xyz[0], xyz[1], xyz[2]);

    // Degrees about x, y and z, turned z first, then x, then y, as yaw, pitch and roll do.
    private static Quaternion Turn(float[]? degrees)
    {
        var angles = Vector(degrees) * (MathF.PI / 180f);
        return Quaternion.CreateFromYawPitchRoll(angles.Y, angles.X, angles.Z);
    }
}
