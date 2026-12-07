using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class DynamicMeshTests
{
    private static Vertex At(float x) => new(new Vector3(x, 0f, 0f), Vector3.UnitY, Vector4.One, Vector2.Zero);

    private static readonly Vertex[] Triangle = [At(0f), At(1f), At(2f)];

    [Fact]
    public void A_write_is_copied_so_the_callers_arrays_can_be_reused()
    {
        var mesh = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());
        Vertex[] vertices = [.. Triangle];
        uint[] indices = [0, 1, 2];

        mesh.Write(vertices, indices);
        vertices[0] = At(9f);
        indices[0] = 2;

        Assert.Equal(0f, mesh.Vertices[0].Position.X);
        Assert.Equal([0u, 1u, 2u], mesh.Indices.ToArray());
        Assert.Equal(3, mesh.VertexCount);
        Assert.True(mesh.Unsent);
    }

    [Fact]
    public void A_write_no_bigger_than_one_before_allocates_nothing()
    {
        var mesh = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());
        Vertex[] six = [.. Triangle, .. Triangle];
        uint[] two = [0, 1, 2, 3, 4, 5];
        mesh.Write(six, two);

        long before = GC.GetAllocatedBytesForCurrentThread();
        mesh.Write(Triangle, two.AsSpan(0, 3));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(3, mesh.IndexCount);
    }

    [Fact]
    public void Indices_that_are_not_whole_triangles_are_explained()
    {
        var mesh = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());

        var problem = Assert.Throws<ArgumentException>(() => mesh.Write(Triangle, [0, 1]));

        Assert.StartsWith("A mesh's indices are whole triangles, three each, not 2.", problem.Message);
    }

    [Fact]
    public void An_index_past_the_last_vertex_is_explained()
    {
        var mesh = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());

        var problem = Assert.Throws<ArgumentException>(() => mesh.Write(Triangle, [0, 1, 3]));

        Assert.StartsWith("Index 3 is past the last of the 3 vertices.", problem.Message);
    }

    [Fact]
    public void Channels_must_match_how_the_mesh_was_made()
    {
        var content = new Content(new MemoryContent());
        var plain = content.Models.DynamicMesh(new Surface());
        var channelled = content.Models.DynamicMesh(new Surface(), channels: true);

        var extra = Assert.Throws<ArgumentException>(() => plain.Write(Triangle, [0, 1, 2], new Vector4[12]));
        var missing = Assert.Throws<ArgumentException>(() => channelled.Write(Triangle, [0, 1, 2]));
        channelled.Write(Triangle, [0, 1, 2], new Vector4[12]);

        Assert.StartsWith("The mesh was made without channels, so none can be written.", extra.Message);
        Assert.StartsWith("The mesh was made with channels, 4 per vertex: 12 for its 3 vertices, not 0.", missing.Message);
        Assert.Equal(12, channelled.Channels.Length);
    }

    [Fact]
    public void Disposing_lets_the_model_go_and_stops_writes()
    {
        var content = new Content(new MemoryContent());
        var mesh = content.Models.DynamicMesh(new Surface());
        Assert.Contains(mesh, content.Models.DynamicMeshes);

        mesh.Dispose();

        Assert.True(mesh.IsDisposed);
        Assert.DoesNotContain(mesh, content.Models.DynamicMeshes);
        Assert.Throws<ObjectDisposedException>(() => mesh.Write(Triangle, [0, 1, 2]));
        mesh.Dispose();
    }

    [Fact]
    public void Unloading_its_model_disposes_the_mesh()
    {
        var content = new Content(new MemoryContent());
        var mesh = content.Models.DynamicMesh(new Surface());

        content.Models.Unload(mesh.Model);

        Assert.True(mesh.IsDisposed);
        Assert.DoesNotContain(mesh, content.Models.DynamicMeshes);
    }

    [Fact]
    public void A_texture_a_dynamic_mesh_names_cannot_be_unloaded_first()
    {
        var content = new Content(new MemoryContent());
        var texture = content.Texture(new GeneratedTexture(1, [255, 255, 255, 255]));
        var mesh = content.Models.DynamicMesh(new Surface { ColorTexture = texture });

        var problem = Assert.Throws<InvalidOperationException>(() => content.Unload(texture));

        Assert.Equal($"Texture {texture.Index} is still named by model {mesh.Model.Index}. Unload the model first.", problem.Message);
    }

    [Fact]
    public void A_surface_naming_a_texture_not_named_first_is_explained()
    {
        var content = new Content(new MemoryContent());

        var problem = Assert.Throws<ArgumentException>(() => content.Models.DynamicMesh(new Surface { ColorTexture = new TextureRef(7) }));

        Assert.Contains("ColorTexture", problem.Message);
    }
}

/// <summary>
/// Dynamic meshes drawn through a scene renderer in a hidden window. They run alone, since starting GLFW beside another
/// test that does can crash the test host.
/// </summary>
[Collection(DynamicMeshRenderTests.Name)]
public class DynamicMeshRenderTests
{
    public const string Name = "Dynamic mesh windows";

    private static Vertex At(float x) => new(new Vector3(x, 0f, 0f), Vector3.UnitY, Vector4.One, Vector2.Zero);

    private static readonly Vertex[] Triangle = [At(0f), At(1f), At(2f)];

    [Fact]
    [Trait("Needs", "GPU")]
    public void A_written_mesh_whose_texture_has_not_arrived_waits_without_failing_the_frame()
    {
        var content = new Content(new NeverArrives("late.png"));
        var mesh = content.Models.DynamicMesh(new Surface { ColorTexture = content.Texture("late.png") });
        mesh.Write(Triangle, [0, 1, 2]);

        int errors = RenderTwice(content, mesh);

        Assert.True(mesh.Unsent);
        Assert.Equal(0, errors);
    }

    [Fact]
    [Trait("Needs", "GPU")]
    public void An_empty_write_to_a_mesh_with_channels_draws_nothing_without_failing_the_frame()
    {
        var content = new Content(new MemoryContent());
        var mesh = content.Models.DynamicMesh(new Surface(), channels: true);
        mesh.Write(Triangle, [0, 1, 2], new Vector4[12]);
        RenderTwice(content, mesh);

        mesh.Write([], [], []);
        int errors = RenderTwice(content, mesh);

        Assert.False(mesh.Unsent);
        Assert.Equal(0, errors);
    }

    // Draws the mesh in two frames through a scene renderer, and gives back its validation errors.
    private static int RenderTwice(Content content, DynamicMesh mesh)
    {
        var view = new View();
        view.Camera(Vector3.UnitZ * 3f, Vector3.Zero);
        view.Model(1, mesh.Model, Matrix4x4.Identity);
        using var window = OperatingSystem.IsMacOS() ? null : new OsWindow(new WindowSetup("Dynamic mesh test", 64, 64) { Hidden = true });
        using var scene = new SceneRenderer(new RendererOptions
        {
            Surface = window is null ? RendererSurface.Headless : RendererSurface.Window(window.Handle),
            Width = 64,
            Height = 64,
            EnableValidation = true,
            DisableRayTracing = true,
        });

        scene.Render(view, content, 64, 64, time: 0f);
        scene.Render(view, content, 64, 64, time: 0f);
        return scene.Renderer.ValidationErrors;
    }

    /// <summary>Content with one texture, as a browser holds it before it's fetched: reading it says it hasn't arrived.</summary>
    private sealed class NeverArrives(string name) : IContentFiles
    {
        private readonly TaskCompletionSource _arrival = new();

        public ContentKind? KindOf(string asked) => asked == name ? ContentKind.Texture : null;

        public IReadOnlyList<string>? List(string folder) => null;

        public byte[] Read(string asked) => throw new ObjectNotHereException(asked, _arrival.Task);
    }
}

[CollectionDefinition(DynamicMeshRenderTests.Name, DisableParallelization = true)]
public sealed class DynamicMeshRenderCollection;
