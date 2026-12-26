using System.Numerics;
using Rendition;
using Super;

namespace Reef;

/// <summary>A point on a branch's spine and how thick the branch is there.</summary>
internal readonly record struct Joint(Vector3 Position, float Radius);

/// <summary>Reef's own pieces on top of Super's <see cref="MeshComposer"/>, which gathers one coral or plant into a single mesh, so it costs one draw.</summary>
internal static class MeshParts
{
    /// <summary>
    /// A round branch through <paramref name="spine"/>, thinning as its radii say, closed at the far end with a rounded
    /// tip. The near end is left open, since it starts inside the branch or ground it grows from.
    /// </summary>
    public static void Branch(this MeshComposer mesh, IReadOnlyList<Joint> spine, int sides) =>
        mesh.Tube([.. spine.Select(joint => joint.Position)], [.. spine.Select(joint => joint.Radius)], sides, roundEnd: true);

    /// <summary>A two-sided strip up a curve, such as a blade of grass: as wide as each joint's radius says, flat at the tip.</summary>
    public static void Strip(this MeshComposer mesh, IReadOnlyList<Joint> spine, Vector3 across, float uvPerMetre)
    {
        var vertices = new List<Vertex>(spine.Count * 2);
        var indices = new List<uint>();
        float along = 0f;
        for (int i = 0; i < spine.Count; i++)
        {
            if (i > 0)
            {
                along += Vector3.Distance(spine[i].Position, spine[i - 1].Position);
            }

            var forward = Vector3.Normalize(i + 1 < spine.Count ? spine[i + 1].Position - spine[i].Position : spine[i].Position - spine[i - 1].Position);
            var normal = Vector3.Normalize(Vector3.Cross(across, forward));
            var tangent = new Vector4(across, 1f);
            var offset = across * spine[i].Radius;
            float v = along * uvPerMetre;
            vertices.Add(new Vertex(spine[i].Position - offset, normal, tangent, new Vector2(0f, v)));
            vertices.Add(new Vertex(spine[i].Position + offset, normal, tangent, new Vector2(1f, v)));
        }

        for (int i = 0; i + 1 < spine.Count; i++)
        {
            uint a = (uint)(i * 2);
            indices.AddRange([a, a + 1, a + 2, a + 1, a + 3, a + 2]);
        }

        mesh.Add(new GeneratedMesh([.. vertices], [.. indices], new Surface()), Matrix4x4.Identity);
    }

    /// <summary>
    /// Smooth normals from the triangles round each corner, gathered by where the corners are rather than by index, so a
    /// mesh that repeats corners along a seam is smooth across it. Corners facing straight down keep their normal, so a
    /// flat base keeps its crisp edge. Tangents are bent to lie flat on the new normals.
    /// </summary>
    public static void Smooth(Vertex[] vertices, uint[] indices)
    {
        var sums = new Dictionary<Vector3, Vector3>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = vertices[indices[i]].Position;
            var b = vertices[indices[i + 1]].Position;
            var c = vertices[indices[i + 2]].Position;
            var face = Vector3.Cross(b - a, c - a);
            foreach (var corner in (ReadOnlySpan<Vector3>)[a, b, c])
            {
                sums[corner] = sums.GetValueOrDefault(corner) + face;
            }
        }

        foreach (ref var vertex in vertices.AsSpan())
        {
            if (vertex.Normal.Y > -0.99f && sums[vertex.Position] != Vector3.Zero)
            {
                vertex.Normal = Vector3.Normalize(sums[vertex.Position]);
            }

            var tangent = new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z);
            tangent = Vector3.Normalize(tangent - vertex.Normal * Vector3.Dot(tangent, vertex.Normal));
            vertex.Tangent = new Vector4(tangent, vertex.Tangent.W);
        }
    }
}
