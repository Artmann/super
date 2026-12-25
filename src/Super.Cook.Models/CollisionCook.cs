using System.Numerics;
using System.Runtime.InteropServices;
using Rendition;

namespace Super.Cook.Models;

/// <summary>
/// Cooks a model's <c>collision</c> setting into an asset of its own beside the model, <c>stairs.glb#collision</c>, so
/// the model's file and its version have nothing to do with it.
/// </summary>
internal static class CollisionCook
{
    /// <summary>
    /// Adds the collision the settings ask for, if any, of the model as read or of its <paramref name="part"/>. False
    /// when it can't be made, which was reported.
    /// </summary>
    public static bool Add(ModelCook cook, ReadModel read, string? part)
    {
        if (cook.Settings.Collision is not { } settings)
        {
            return true;
        }

        if (Problem(settings) is { } problem)
        {
            cook.Error(problem);
            return false;
        }

        ModelCollision collision;
        try
        {
            collision = Make(settings, read);
        }
        catch (ArgumentException exception)
        {
            cook.Error($"collision: {exception.Message}");
            return false;
        }

        cook.Output.AddPart(part is null ? CookedBytes.CollisionPart : CookedBytes.CollisionName(part), ContentKind.Data, collision.ToBytes());
        return true;
    }

    private static string? Problem(CollisionSource settings)
    {
        if (settings.Shape is not ("mesh" or "hull"))
        {
            return $"collision has an unknown shape '{settings.Shape}'. Use mesh or hull.";
        }

        if (!float.IsFinite(settings.Simplify) || settings.Simplify < 0f)
        {
            return FormattableString.Invariant($"collision's simplify is {settings.Simplify}; it must be 0 or more metres.");
        }

        return settings.Shape == "hull" && settings.Simplify > 0f ? "collision's simplify is for a mesh; a hull is always simple." : null;
    }

    private static ModelCollision Make(CollisionSource settings, ReadModel read)
    {
        var points = Array.ConvertAll(read.Vertices, vertex => vertex.Position);
        if (settings.Shape == "hull")
        {
            return ModelCollision.Hull(points);
        }

        var mesh = ModelCollision.Mesh(points, CollectionsMarshal.AsSpan(read.Meshes.Indices));
        return settings.Simplify > 0f ? Simplify(mesh, settings.Simplify) : mesh;
    }

    /// <summary>
    /// The mesh with the points in each cell of a grid merged. They all face the same way here, as a mesh thinned for
    /// drawing splits a cell by its normals, which would leave gaps along the edges.
    /// </summary>
    private static ModelCollision Simplify(ModelCollision mesh, float cell)
    {
        var vertices = Array.ConvertAll(mesh.Points.ToArray(), point => new Vertex(point, Vector3.UnitY, Vector4.UnitX, Vector2.Zero));
        return ModelCollision.Mesh(mesh.Points, MeshThinning.OnGrid(vertices, mesh.Indices, cell));
    }
}
