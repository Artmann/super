using System.Security.Cryptography;
using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// The part of loading a content item that needs no GPU: reading and decoding its files. It runs on a background
/// thread, and <see cref="ItemUploads"/> hands the result to the GPU on the main thread.
/// </summary>
internal static class ItemReads
{
    /// <summary>Reads what <paramref name="item"/> names, with cooked models read from <paramref name="files"/>.</summary>
    public static object Prepare(object item, IContentFiles files) => item switch
    {
        string name => PrepareModel(name, files),
        ShaderItem shader => new PreparedShader(shader.Name, LoadShader(shader.Name), LoadVertexPart(shader.Name))
        {
            Mirror = LoadMirrorPart(shader.Name),
            Shadow = LoadShadowPart(shader.Name),
        },
        GameImage image => LoadImage(image),
        ModelData model => model,
        GeneratedMesh mesh => PrepareMesh(mesh),
        MergedItem merged => PrepareMesh(MeshMerge.Merge(merged, files)),
        DynamicMesh mesh => mesh, // Nothing to read: its triangles come with its writes.
        UnloadedItem unloaded => unloaded, // Let go before the window saw it.
        _ => ReadPicture(item),
    };

    /// <summary>Reads a texture, a texture array, a sky's picture or a colour table.</summary>
    private static object ReadPicture(object item) => item switch
    {
        TextureItem { Picture: { } size } => new PreparedPicture(size.Width, size.Height), // Nothing to read: a camera draws it.
        TextureItem { Inner: { } game } => new PreparedInner(game), // Nothing to read: the inner game draws it.
        TextureItem texture => LoadTexture(texture),
        TextureArrayItem array => Array.ConvertAll(array.Layers, LoadTexture),
        SkyItem sky => LoadSky(sky),
        LutItem lut => LoadLut(lut),
        _ => throw new InvalidOperationException($"Content can't load a {item.GetType().Name}."),
    };

    /// <summary>
    /// Reads a named texture and builds its mips, or takes the ones it was cooked with when it's
    /// compressed. A cooked texture's kind, normal-map flag and format come from its header, as its
    /// cook settings set them.
    /// </summary>
    internal static TextureData LoadTexture(TextureItem item)
    {
        if (item.Generated is { } generated)
        {
            return Generated(generated, item.Kind, item.NormalMap);
        }

        return CookedTexture.Read(item.Files.Read(item.Name!), item.Name!).ToTextureData();
    }

    private static TextureData Generated(GeneratedTexture texture, TextureKind kind, bool normalMap)
    {
        if (texture.Filter == TextureFilter.Linear)
        {
            return TextureData.FromPixels(texture.Width, texture.Height, kind, texture.Pixels, normalMap);
        }

        return new TextureData
        {
            Width = texture.Width, Height = texture.Height, Kind = kind, Filter = texture.Filter, Mips = [texture.Pixels],
        };
    }

    /// <summary>
    /// Reads an interface image and builds its mips. A compressed one is decoded first, because an
    /// image's mips weigh each pixel by its alpha, so a clear pixel lends no colour to its neighbours,
    /// which the cooked mips don't.
    /// </summary>
    internal static TextureData LoadImage(GameImage image)
    {
        if (image.Pixels is { } pixels)
        {
            return new TextureData
            {
                Width = image.Width,
                Height = image.Height,
                Kind = TextureKind.Color,
                Filter = image.Filter,
                Mips = image.Filter == TextureFilter.Nearest ? [pixels] : ImageMips.Build(image.Width, image.Height, pixels),
            };
        }

        var cooked = CookedTexture.Read(image.Cooked!, image.Path);
        return new TextureData
        {
            Width = cooked.SourceWidth,
            Height = cooked.SourceHeight,
            Kind = TextureKind.Color,
            Filter = cooked.Filter,
            Mips = cooked.Filter == TextureFilter.Nearest
                ? [cooked.DecodePixels()]
                : ImageMips.Build(cooked.SourceWidth, cooked.SourceHeight, cooked.DecodePixels()),
        };
    }

    /// <summary>Reads a cooked model as a stream, so it's never held whole beside what it builds.</summary>
    internal static ModelData LoadModel(string name, IContentFiles files)
    {
        using var stream = files.Open(name);
        return ModelFile.Read(stream, name, hash =>
        {
            using var texture = files.OpenObject(hash);
            return TextureData.Read(texture, $"{name}: texture {hash}");
        }, files.OpenObject);
    }

    /// <summary>
    /// Reads a cooked model for its shape and names alone. A texture kept by hash is neither opened nor decoded: a
    /// single clear pixel stands in for it.
    /// </summary>
    internal static ModelData LoadModelUntextured(string name, IContentFiles files)
    {
        using var stream = files.Open(name);
        return ModelFile.Read(stream, name, _ => TextureData.FromPixels(1, 1, TextureKind.Color, new byte[4]), files.OpenObject);
    }

    /// <summary>
    /// Reads a cooked model and, when its materials name surface shaders, those shaders and the
    /// cooked textures they read, by name. <paramref name="readShader"/> reads a shader's SPIR-V by
    /// name, from the <c>shaders</c> folder beside the program unless a test gives another.
    /// </summary>
    internal static object PrepareModel(string name, IContentFiles files, Func<string, byte[]>? readShader = null)
    {
        var model = LoadModel(name, files);
        var shaders = model.MaterialShaders.OfType<ModelMaterialShader>().ToArray();
        if (shaders.Length == 0)
        {
            return model;
        }

        var spirv = new Dictionary<string, byte[]>();
        var textures = new Dictionary<string, TextureData>();
        foreach (var shader in shaders)
        {
            if (!spirv.ContainsKey(shader.Name))
            {
                spirv[shader.Name] = (readShader ?? LoadShader)(shader.Name);
            }

            foreach (string texture in shader.Textures)
            {
                if (!textures.ContainsKey(texture))
                {
                    ContentNames.Require(files, texture, ContentKind.Texture);
                    textures[texture] = LoadTexture(new TextureItem(texture, null, files, TextureKind.Color, false));
                }
            }
        }

        var parts = new Dictionary<string, SurfaceVertexCode>();
        foreach (string shader in spirv.Keys)
        {
            if (LoadVertexPart(shader) is { } part)
            {
                parts[shader] = part;
            }
        }

        return new PreparedModel(model, spirv, textures) { VertexParts = parts };
    }

    /// <summary>Reads a surface shader's SPIR-V by name, from the <c>shaders</c> folder beside the program.</summary>
    internal static byte[] LoadShader(string name) => LoadShader(name, AppContext.BaseDirectory, OperatingSystem.IsBrowser());

    /// <summary>
    /// Reads a surface shader's SPIR-V by name from <paramref name="folder"/>'s <c>shaders</c>. The browser has only
    /// the web build, in <c>shaders/web</c>, whose layout is SPIR-V too; its GPU layer finds the WGSL by the name.
    /// </summary>
    internal static byte[] LoadShader(string name, string folder, bool web)
    {
        // Shaders.targets keeps the source extension, so Shaders/terrain.frag becomes shaders/terrain.frag.spv.
        string path = web
            ? Path.Combine(folder, "shaders", "web", name + ".frag.layout.spv")
            : Path.Combine(folder, "shaders", name + ".frag.spv");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Could not find the shader {name}: expected {path}. The build compiles Shaders/{name}.frag to it, when the game uses the Super package or its project imports src/Shaders.targets.",
                path);
        }

        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// Reads the vertex part of the surface shader <paramref name="name"/>, built from <c>Shaders/name.surface.vert</c>,
    /// or null when it has none. The browser has none: its shaders aren't built there.
    /// </summary>
    internal static SurfaceVertexCode? LoadVertexPart(string name) =>
        LoadVertexPart(name, AppContext.BaseDirectory, OperatingSystem.IsBrowser());

    /// <summary>The same, from <paramref name="folder"/>'s <c>shaders</c>.</summary>
    internal static SurfaceVertexCode? LoadVertexPart(string name, string folder, bool web)
    {
        string shaders = Path.Combine(folder, "shaders");
        if (web || !File.Exists(Path.Combine(shaders, name + ".surface.vert.spv")))
        {
            return null;
        }

        return new SurfaceVertexCode(Read(".surface.vert"), Read(".surface.channels.vert"), Read(".surface.shadow.vert"));

        byte[] Read(string kind)
        {
            string path = Path.Combine(shaders, name + kind + ".spv");
            return File.Exists(path)
                ? File.ReadAllBytes(path)
                : throw new FileNotFoundException(
                    $"Could not find the vertex part of the shader {name}: expected {path}. The build writes it from Shaders/{name}.surface.vert.",
                    path);
        }
    }

    /// <summary>
    /// Reads the mirror part of the surface shader <paramref name="name"/>, built from <c>Shaders/name.frag</c> when the
    /// game lists it as a <c>SurfaceMirror</c>, or null when it has none. The browser has none: it isn't built there.
    /// </summary>
    internal static byte[]? LoadMirrorPart(string name) =>
        LoadBuiltPart(name + ".mirror.frag.spv", AppContext.BaseDirectory, OperatingSystem.IsBrowser());

    /// <summary>
    /// Reads the shadow part of the surface shader <paramref name="name"/>, built from <c>Shaders/name.frag</c> when the
    /// game lists it as a <c>SurfaceShadow</c>, or null when it has none. The browser has none: it isn't built there.
    /// </summary>
    internal static byte[]? LoadShadowPart(string name) =>
        LoadBuiltPart(name + ".shadow.frag.spv", AppContext.BaseDirectory, OperatingSystem.IsBrowser());

    // Another build of a surface shader, by its file in the shaders of a folder, or null when it isn't there.
    private static byte[]? LoadBuiltPart(string file, string folder, bool web)
    {
        string path = Path.Combine(folder, "shaders", file);
        return web || !File.Exists(path) ? null : File.ReadAllBytes(path);
    }

    /// <summary>
    /// The SHA-256, as lowercase hex, of a surface shader's desktop SPIR-V, for the bake ids of the draws that use it.
    /// </summary>
    internal static string ShaderHash(string name) => ShaderHash(name, AppContext.BaseDirectory, OperatingSystem.IsBrowser());

    /// <summary>
    /// The SHA-256 of a surface shader's desktop SPIR-V, from <paramref name="folder"/>'s <c>shaders</c>. The browser
    /// has no desktop build, so Shaders.targets writes its hash beside the web build, in
    /// <c>shaders/web/name.frag.spv.sha256</c>, and a bake made on the desktop has the same ids in the browser.
    /// </summary>
    internal static string ShaderHash(string name, string folder, bool web)
    {
        if (!web)
        {
            return Convert.ToHexStringLower(SHA256.HashData(LoadShader(name, folder, web: false)));
        }

        string path = Path.Combine(folder, "shaders", "web", name + ".frag.spv.sha256");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Could not find the hash of the shader {name}: expected {path}. The build writes it when it compiles Shaders/{name}.frag for the web.",
                path);
        }

        return File.ReadAllText(path).Trim().ToLowerInvariant();
    }

    /// <summary>Reads a photographed sky's faces.</summary>
    private static SkyImageData LoadSky(SkyItem item)
    {
        using var stream = item.Files.Open(item.Name);
        return SkyImageData.Read(stream, item.Name);
    }

    /// <summary>Reads an artist's colour table.</summary>
    private static ColorLutData LoadLut(LutItem item)
    {
        using var stream = item.Files.Open(item.Name);
        return ColorLutData.Read(stream, item.Name);
    }

    /// <summary>A generated mesh, with the pixels of the texture it owns made into one.</summary>
    private static PreparedMesh PrepareMesh(GeneratedMesh mesh) => new(
        mesh,
        mesh.OwnedTexture is { } owned ? Generated(owned, TextureKind.Color, false) : null);
}

/// <summary>A generated mesh, and the texture it owns when it has one.</summary>
internal sealed record PreparedMesh(GeneratedMesh Mesh, TextureData? OwnedTexture);

/// <summary>A picture a camera draws into, which the window makes at this size.</summary>
internal sealed record PreparedPicture(int Width, int Height);

/// <summary>The picture an inner game is drawn into, which the window makes with the renderer that draws it.</summary>
internal sealed record PreparedInner(InnerGame Game);

/// <summary>A surface shader's compiled code, and its name so live shader reload can read the file again.</summary>
internal sealed record PreparedShader(string Name, byte[] Spirv, SurfaceVertexCode? Vertex = null)
{
    /// <summary>The shader built for the planar reflection, or null when the game didn't list it as a SurfaceMirror.</summary>
    public byte[]? Mirror { get; init; }

    /// <summary>The shader built for the shadow maps, or null when the game didn't list it as a SurfaceShadow.</summary>
    public byte[]? Shadow { get; init; }
}

/// <summary>A model whose materials name surface shaders, with the shaders and textures they read.</summary>
internal sealed record PreparedModel(ModelData Model, Dictionary<string, byte[]> Shaders, Dictionary<string, TextureData> Textures)
{
    /// <summary>The vertex parts of the shaders that have one, by the shader's name.</summary>
    public Dictionary<string, SurfaceVertexCode> VertexParts { get; init; } = [];
}
