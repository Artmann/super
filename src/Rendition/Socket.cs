using System.Numerics;

namespace Rendition;

/// <summary>
/// A named place on a joint to attach things to, such as a sword's grip in a hand, set in the model's sidecar.
/// <see cref="Position"/> is in metres along the joint's own axes and <see cref="Rotation"/> turns from them. The
/// joint's scale is left out, including the scale the cook gives the whole model, so a thing attached here keeps its
/// own size.
/// </summary>
public readonly record struct Socket(string Name, int Joint, Vector3 Position, Quaternion Rotation)
{
    /// <summary>Where the socket is, given where its joint is.</summary>
    public Matrix4x4 On(Matrix4x4 joint)
    {
        var offset = Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
        return offset * Unscaled(joint);
    }

    // The joint's axes made one long each, so its turn and place stay and its scale goes.
    private static Matrix4x4 Unscaled(Matrix4x4 joint)
    {
        var x = Vector3.Normalize(new Vector3(joint.M11, joint.M12, joint.M13));
        var y = Vector3.Normalize(new Vector3(joint.M21, joint.M22, joint.M23));
        var z = Vector3.Normalize(new Vector3(joint.M31, joint.M32, joint.M33));
        return new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            joint.M41, joint.M42, joint.M43, 1f);
    }
}
