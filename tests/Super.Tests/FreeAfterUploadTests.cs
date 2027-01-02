using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

/// <summary>Meshes and textures made in code whose data the content forgets once the window has uploaded them.</summary>
public sealed class FreeAfterUploadTests
{
    private readonly Content _content = new(new MemoryContent());

    // Reads items as the window does, and keeps what it would upload.
    private readonly ContentLoader<object> _window;

    public FreeAfterUploadTests()
    {
        _window = new ContentLoader<object>("cube", item => ItemReads.Prepare(item, _content.Store.Files), (prepared, _) => prepared)
        {
            Start = ContentLoader<object>.OnMainThread,
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mesh_is_uploaded_whole_and_its_data_is_kept_only_without_the_option(bool free)
    {
        var mesh = Shapes.Box(Vector3.One) with { FreeAfterUpload = free };
        mesh = mesh with { Channels = new Vector4[mesh.Vertices.Length * GeneratedMesh.ChannelsPerVertex] };
        var model = _content.Mesh(mesh);
        Assert.Same(mesh, _content.Store.Items[model.Index - 1]);

        _window.Update(_content);

        var uploaded = Assert.IsType<PreparedMesh>(_window.Get(model.Index, _content)).Mesh;
        Assert.Same(mesh.Vertices, uploaded.Vertices);
        Assert.Same(mesh.Channels, uploaded.Channels);
        var kept = Assert.IsType<GeneratedMesh>(_content.Store.Items[model.Index - 1]);
        Assert.Equal(free ? 0 : mesh.Vertices.Length, kept.Vertices.Length);
        Assert.Equal(free ? 0 : mesh.Indices.Length, kept.Indices.Length);
        Assert.Equal(free, kept.Channels is null);
    }

    [Fact]
    public void A_texture_a_freed_mesh_uses_still_cannot_be_unloaded_before_the_mesh()
    {
        var texture = _content.Texture(Picture(free: true));
        var model = _content.Mesh(Shapes.Box(Vector3.One, new Surface { ColorTexture = texture }) with { FreeAfterUpload = true });
        _window.Update(_content);

        Assert.ThrowsAny<Exception>(() => _content.Unload(texture));

        _content.Models.Unload(model);
        _content.Unload(texture);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_textures_pixels_are_kept_only_without_the_option(bool free)
    {
        var picture = Picture(free);
        var texture = _content.Texture(picture);
        var array = _content.TextureArray([picture, picture]);

        _window.Update(_content);

        Assert.Same(picture.Pixels, Assert.Single(Assert.IsType<TextureData>(_window.Get(texture.Index, _content)).Mips));
        Assert.Equal(free, ((TextureItem)_content.Store.Items[texture.Index - 1]).Generated is null);
        Assert.All(((TextureArrayItem)_content.Store.Items[array.Index - 1]).Layers, layer => Assert.Equal(free, layer.Generated is null));
    }

    [Fact]
    public void A_freed_texture_cannot_become_a_layer()
    {
        var texture = _content.Texture(Picture(free: true));
        _content.TextureArray(texture);

        _window.Update(_content);

        var problem = Assert.Throws<ArgumentException>(() => _content.TextureArray(texture));
        Assert.Contains("layers[0] was made with FreeAfterUpload", problem.Message);
    }

    [Fact]
    public void A_freed_mesh_cannot_be_merged()
    {
        var box = _content.Mesh(Shapes.Box(Vector3.One) with { FreeAfterUpload = true });
        var parts = new[] { new MergedPart(box, Transform.Identity) };
        _content.Models.Merged(parts);

        _window.Update(_content);

        var problem = Assert.Throws<ArgumentException>(() => _content.Models.Merged(parts));
        Assert.Contains("parts[0] was made with FreeAfterUpload", problem.Message);
    }

    [Fact]
    public void A_static_mesh_cannot_be_freed()
    {
        var problem = Assert.Throws<ArgumentException>(
            () => _content.Mesh(Shapes.Box(Vector3.One) with { FreeAfterUpload = true }, isStatic: true));

        Assert.Contains("FreeAfterUpload", problem.Message);
    }

    [Fact]
    public void A_static_draw_cannot_use_a_freed_texture()
    {
        var texture = _content.Texture(Picture(free: true));
        var model = _content.Mesh(Shapes.Box(Vector3.One, new Surface { ColorTexture = texture }), isStatic: true);
        _window.Update(_content);

        var problem = Assert.Throws<InvalidOperationException>(() => _content.Store.IdentityOf(model));
        Assert.Contains("FreeAfterUpload", problem.Message);
    }

    private static GeneratedTexture Picture(bool free) =>
        new(2, new byte[16]) { Filter = TextureFilter.Nearest, FreeAfterUpload = free };
}
