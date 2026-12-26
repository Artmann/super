using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Rendition;
using Super.Cook;
using Super.Testing;

namespace Super.Tests.Data;

public sealed class ModelReadTests : TempFolders
{
    private static readonly Vertex[] Corners =
    [
        new(new Vector3(0f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 0f)),
        new(new Vector3(0f, 0f, 2f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 1f)),
        new(new Vector3(3f, 0f, 2f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 1f)),
        new(new Vector3(3f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 0f)),
    ];

    private static ModelData Floor(params TextureData[] textures) => new()
    {
        Vertices = Corners,
        Indices = [0, 1, 2, 0, 2, 3],
        Parts = [new ModelPart { IndexCount = 3 }, new ModelPart { FirstIndex = 3, IndexCount = 3 }],
        Materials = [new ModelMaterial()],
        Textures = textures,
    };

    private static byte[] Model() => Floor().ToBytes();

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Content with one model that keeps its geometry as an object, and no other object to open.</summary>
    private sealed class GeometryOnly(byte[] model, string hash, byte[] geometry) : IContentFiles
    {
        public ContentKind? KindOf(string name) => name == "floor.glb" ? ContentKind.Model : null;

        public IReadOnlyList<string>? List(string folder) => null;

        public byte[] Read(string name) => model;

        public Stream OpenObject(string asked) =>
            asked == hash ? new MemoryStream(geometry) : throw new FileNotFoundException($"{asked} was opened, and it isn't the geometry.");
    }

    /// <summary>A source whose one object arrives when a test gives it.</summary>
    private sealed class Gated : IContentSource
    {
        public TaskCompletionSource<byte[]> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<byte[]?> Read(string hash, CancellationToken cancellation) => await Gate.Task;
    }

    /// <summary>
    /// A cooked folder as a browser reads it, holding the model but not its geometry, which <paramref name="source"/> is
    /// asked for. Gives the geometry too.
    /// </summary>
    private (CookedFolder Folder, byte[] Geometry) WithoutGeometry(Gated source)
    {
        byte[] geometry = [];
        byte[] model = Floor().ToBytes(shareGeometry: packed =>
        {
            geometry = packed;
            return Hash(packed);
        });
        string root = Temp();
        var store = new FolderStore(root);
        store.Put(Hash(model), model);
        store.Commit(new ContentManifest(
            "web",
            new Dictionary<string, ManifestEntry> { ["floor.glb"] = new(ContentKind.Model, Hash(model), model.Length) },
            [Hash(geometry)]));
        return (new CookedFolder(root, [source]) { Objects = { WaitsForObjects = false } }, geometry);
    }

    private static Content Holding(byte[] model) => new(new MeshMaskContentTests.ModelFiles("floor.glb", model, streamOnly: true));

    [Fact]
    public void A_model_is_read_with_every_part_s_triangles_and_the_given_surface()
    {
        var content = Holding(Model());
        var surface = new Surface { Color = new Vector3(1f, 0.5f, 0f) };

        var mesh = content.Models.Read("floor.glb", surface);

        Assert.Equal(Corners.Select(corner => corner.Position), mesh.Vertices.Select(vertex => vertex.Position));
        Assert.Equal(Corners.Select(corner => corner.Uv), mesh.Vertices.Select(vertex => vertex.Uv));
        Assert.Equal([0u, 1, 2, 0, 2, 3], mesh.Indices);
        Assert.Same(surface, mesh.Surface);
    }

    [Fact]
    public void Reading_a_model_names_nothing_until_the_mesh_is_handed_over()
    {
        var content = Holding(Model());

        var mesh = content.Models.Read("floor.glb", new Surface());

        Assert.Empty(content.Store.Items);
        content.Mesh(mesh);
        Assert.Single(content.Store.Items);
    }

    [Fact]
    public void Each_read_gives_vertices_of_its_own()
    {
        var content = Holding(Model());
        content.Models.Read("floor.glb", new Surface()).Vertices[2].Position = Vector3.Zero;

        Assert.Equal(new Vector3(3f, 0f, 2f), content.Models.Read("floor.glb", new Surface()).Vertices[2].Position);
    }

    [Fact]
    public void A_name_that_is_no_model_says_so()
    {
        var content = new Content(new MemoryContent { ["items/axe.json"] = "{}" });

        var missing = Assert.Throws<ContentException>(() => content.Models.Read("gone.glb", new Surface()));
        var other = Assert.Throws<ContentException>(() => content.Models.Read("items/axe.json", new Surface()));

        Assert.Contains("gone.glb isn't in the cooked content.", missing.Message);
        Assert.Contains("items/axe.json is a", other.Message);
    }

    [Fact]
    public void A_damaged_model_is_named()
    {
        var content = Holding(Model()[..40]);

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.Contains("Could not read the model floor.glb: ", error.Message);
    }

    [Fact]
    public void A_model_with_a_skeleton_is_refused()
    {
        var content = Holding(CookedContentTests.RiggedModel());

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.Contains("floor.glb has a skeleton, and only a still model can be read as a mesh.", error.Message);
    }

    [Fact]
    public void A_model_is_read_without_opening_the_textures_it_keeps_by_hash()
    {
        string texture = new('a', 64);
        string shape = new('b', 64);
        byte[] geometry = [];
        byte[] model = Floor(TextureData.FromPixels(1, 1, TextureKind.Color, [255, 0, 0, 255])).ToBytes(_ => texture, packed =>
        {
            geometry = packed;
            return shape;
        });
        var content = new Content(new GeometryOnly(model, shape, geometry));

        var mesh = content.Models.Read("floor.glb", new Surface());

        Assert.Equal(Corners.Select(corner => corner.Position), mesh.Vertices.Select(vertex => vertex.Position));
        Assert.Equal([0u, 1, 2, 0, 2, 3], mesh.Indices);
    }

    [Fact]
    public void A_model_whose_geometry_has_not_arrived_says_how_to_wait_for_it()
    {
        var content = new Content(WithoutGeometry(new Gated()).Folder);

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.Equal(
            "floor.glb hasn't arrived yet, and a browser can't wait for it here. Name it with content.Model and wait for content.Ready() before reading it.",
            error.Message);
    }

    [Fact]
    public async Task A_read_that_came_too_early_works_once_the_geometry_has_arrived()
    {
        var source = new Gated();
        var (folder, geometry) = WithoutGeometry(source);
        var content = new Content(folder);
        Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        source.Gate.SetResult(geometry);
        await folder.Objects.Arrivals!.Fetch(Hash(geometry));

        Assert.Equal([0u, 1, 2, 0, 2, 3], content.Models.Read("floor.glb", new Surface()).Indices);
    }

    [Fact]
    public void A_model_in_content_that_cannot_open_objects_is_named()
    {
        var content = Holding(Floor().ToBytes(shareGeometry: Hash));

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.StartsWith("Could not read the model floor.glb: ModelFiles can't open objects by hash", error.Message);
    }

    [Fact]
    public void A_model_with_a_negative_array_length_is_named()
    {
        // The file starts with its magic number and its version, four bytes each, and then the length of the array of
        // mesh names. This model has no names, so that length is 0 until it's damaged.
        const int NamesLength = sizeof(uint) + sizeof(int);
        byte[] model = Model();
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(model.AsSpan(NamesLength)));
        BinaryPrimitives.WriteInt32LittleEndian(model.AsSpan(NamesLength), -1);
        var content = Holding(model);

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.StartsWith("Could not read the model floor.glb: ", error.Message);
    }

    [Fact]
    public void A_model_marked_with_morphs_but_no_skeleton_is_named()
    {
        // The rig's marks are the byte after the magic number, the version and the length of the empty array of mesh
        // names. This model has no rig, so they are 0 until the mark for morph targets is set.
        const int RigMarks = sizeof(uint) + sizeof(int) + sizeof(int);
        byte[] model = Model();
        Assert.Equal(0, model[RigMarks]);
        model[RigMarks] = 0x80;
        var content = Holding(model);

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.StartsWith("Could not read the model floor.glb: The model is damaged: it has morph targets", error.Message);
    }
}
