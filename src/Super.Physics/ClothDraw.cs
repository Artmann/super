using System.Numerics;
using Rendition;

namespace Super.Physics;

/// <summary>
/// Draws each entity's <see cref="Cloth"/> that has a <see cref="ClothLook"/> through a <see cref="DynamicMesh"/> it
/// keeps per entity and writes every frame, blending the points of the last two steps by the frame's blend. Each point
/// is written twice, facing either way, so the sheet shows on both sides and lights the right way on each. With
/// <see cref="GraphicsSurfaces.Cloth"/> off it holds the cloth still and draws it at rest.
/// </summary>
internal sealed class ClothDraw(World world, Physics physics, Content content, Graphics graphics) : IDrawHook, IDisposable
{
    private readonly Dictionary<Entity, ClothMesh> _meshes = [];
    private readonly HashSet<Entity> _met = [];
    private readonly List<Entity> _gone = [];

    void IDrawHook.AfterDraw(View view)
    {
        // Once physics is disposed the set is empty, so this draws nothing and lets every mesh go.
        var set = physics.Cloth.Set;
        set.Still = !graphics.Surfaces.Cloth;
        _met.Clear();
        foreach (var row in world.Query<Cloth, ClothLook>())
        {
            var entity = row.Entity;
            var points = set.Points(entity);
            if (points.IsEmpty)
            {
                continue;
            }

            _met.Add(entity);
            var mesh = Mesh(entity, row.First, row.Second);
            if (set.Still)
            {
                mesh.Rest(WorldFrame.WorldMatrix(world, entity, view.Blend, view.Clock.PoseAhead));
            }
            else
            {
                mesh.Blend(set.PreviousPoints(entity), points, view.Blend);
            }

            mesh.Write();
            view.Model(HashCode.Combine(entity.Id, nameof(ClothDraw)), mesh.Dynamic.Model, Matrix4x4.Identity);
        }

        DropGone();
    }

    public void Dispose()
    {
        foreach (var (_, mesh) in _meshes)
        {
            mesh.Dynamic.Dispose();
        }

        _meshes.Clear();
    }

    private ClothMesh Mesh(Entity entity, in Cloth cloth, in ClothLook look)
    {
        if (_meshes.TryGetValue(entity, out var mesh))
        {
            if (mesh.Cloth == cloth && mesh.Dynamic.Surface == look.Surface)
            {
                return mesh;
            }

            mesh.Dynamic.Dispose();
        }

        mesh = new ClothMesh(cloth, content.Models.DynamicMesh(look.Surface));
        _meshes[entity] = mesh;
        return mesh;
    }

    private void DropGone()
    {
        _gone.Clear();
        foreach (var (entity, _) in _meshes)
        {
            if (!_met.Contains(entity))
            {
                _gone.Add(entity);
            }
        }

        foreach (var entity in _gone)
        {
            _meshes[entity].Dynamic.Dispose();
            _meshes.Remove(entity);
        }
    }
}
