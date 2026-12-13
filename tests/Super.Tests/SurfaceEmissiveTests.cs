using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

/// <summary>A generated surface's glow: it reaches the material, and it's part of the mesh's bake id.</summary>
public class SurfaceEmissiveTests
{
    private static readonly Vertex[] Triangle =
    [
        new(new Vector3(0f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero),
        new(new Vector3(1f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.UnitX),
        new(new Vector3(0f, 0f, 1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.UnitY),
    ];

    [Fact]
    public void A_surfaces_glow_is_the_materials_emissive()
    {
        var material = SurfaceMaterials.MaterialOf(new Surface { Emissive = new Vector3(6f, 5.5f, 5f) });

        Assert.Equal(new Vector3(6f, 5.5f, 5f), material.Emissive);
    }

    [Fact]
    public void A_glow_changes_a_meshs_identity_and_how_bright_it_is_counts()
    {
        var content = new Content(new MemoryContent());
        ulong Identity(Surface surface) => BakeIdentity.Model(
            content.Mesh(new GeneratedMesh(Triangle, [0, 1, 2], surface)), content.Store.Items, content.Store.Files, _ => "");

        ulong plain = Identity(new Surface());
        ulong dim = Identity(new Surface { Emissive = new Vector3(1f) });
        ulong bright = Identity(new Surface { Emissive = new Vector3(8f) });

        Assert.Equal(3, new[] { plain, dim, bright }.Distinct().Count());
    }
}
