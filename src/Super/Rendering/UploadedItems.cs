using Rendition;

namespace Super;

/// <summary>
/// The content's items as the GPU holds them, by the index each ref carries, and the built-in shapes other than the
/// cube, which sit below zero, outside the content. Items are read on background threads by <see cref="ItemReads"/>
/// and handed to the GPU by the upload given to the constructor.
/// </summary>
/// <remarks>
/// In a browser, an item whose content hasn't arrived can't be waited for. A model that hasn't arrived, or failed to,
/// draws nothing until it does. A texture, sky, colour table or texture array the frame needs that hasn't arrived
/// throws <see cref="ObjectNotHereException"/>, and <see cref="SceneRenderer"/> keeps the last frame instead; a texture
/// that failed draws clear, so the game can still show what went wrong.
/// </remarks>
internal sealed class UploadedItems
{
    private readonly ContentLoader<ItemOnGpu> _loader;
    private readonly Renderer _renderer;

    /// <summary>The built-in shapes other than the cube, made once and kept for the renderer's life.</summary>
    private readonly ModelOnGpu[] _shapes;

    /// <summary>What a model that hasn't arrived draws: nothing.</summary>
    private readonly ModelOnGpu _noModel = new([], null, null);

    private IContentFiles? _files;
    private TextureOnGpu? _clear;

    /// <summary>Whether finishes keep the dirt on their lens, or false for a clean one. See <see cref="GraphicsPicture.LensDirt"/>.</summary>
    public bool LensDirt { get; set; } = true;

    /// <summary>Whether fog scatters what's seen through it. See <see cref="GraphicsAtmosphere.FogScattering"/>.</summary>
    public bool FogScattering { get; set; } = true;

    /// <summary>
    /// The surface shaders <see cref="ItemUploads"/> has made, by name: those named through <see cref="Content.Shader"/>
    /// and those cooked models name. The two are apart, so a shader used both ways has one of each. Both are kept for
    /// the renderer's life.
    /// </summary>
    public (Dictionary<string, SurfaceShaderHandle> Named, Dictionary<string, SurfaceShaderHandle> OnModels) Shaders { get; } = ([], []);

    /// <summary>Makes the built-in shapes, drawn with <paramref name="material"/>, and the cube, item 0.</summary>
    public UploadedItems(Renderer renderer, MaterialHandle material, Func<object, Content, ItemOnGpu> upload)
    {
        _renderer = renderer;
        _loader = new ContentLoader<ItemOnGpu>(
            new ModelOnGpu([renderer.Assets.CreateDrawItem(Cube.Vertices, Cube.Indices, material)], null, null),
            item => ItemReads.Prepare(item, _files!),
            upload,
            Describe);
        _shapes = Array.ConvertAll(
            Shapes.BuiltIn(),
            mesh => new ModelOnGpu([renderer.Assets.CreateDrawItem(mesh.Vertices, mesh.Indices, material)], null, null));
    }

    /// <summary>Starts reading anything newly named, then uploads what this frame should.</summary>
    public void Update(Content content)
    {
        // Set before anything new starts preparing, since models are read through it on background threads.
        _files = content.Store.Files;
        _loader.Update(content);
    }

    /// <summary>Takes what an item made, leaving a marker that fails clearly if it's used again.</summary>
    public ItemOnGpu? Take(int index, Content content) => _loader.Take(index, ItemLetGo.Instance, content);

    /// <summary>
    /// The item at <paramref name="index"/>, waiting for it if it isn't ready. Throws when it was unloaded. Content that
    /// hasn't arrived in a browser is as the remarks on this class say.
    /// </summary>
    public T Require<T>(int index, Content content)
        where T : ItemOnGpu
    {
        var item = _loader.Get(index, content) ?? NotHere<T>(index, content);
        return item as T ?? throw new InvalidOperationException($"Item {index} was unloaded, so nothing can use it.");
    }

    /// <summary>
    /// The item a ref names, by its index and generation. Throws when it was unloaded, even when a later item has
    /// taken its index since.
    /// </summary>
    public T Require<T>(int index, int generation, Content content)
        where T : ItemOnGpu =>
        content.Store.Slots.IsGone(index, generation)
            ? throw new InvalidOperationException($"Item {index} was unloaded, so nothing can use it.")
            : Require<T>(index, content);

    /// <summary>The texture a ref names, or null for none.</summary>
    public TextureHandle? TextureFor(TextureRef? texture, Content content) =>
        texture is { } named ? Require<TextureOnGpu>(named.Index, named.Generation, content).Handle : null;

    /// <summary>
    /// The finish with its colour table, its paper and the dirt on its lens, which the game names by their content index, as the renderer
    /// numbers them.
    /// </summary>
    public PostSettings WithPostTextures(in PostSettings post, Content content)
    {
        var graded = post;
        if (post.Tonemapper == Tonemapper.None)
        {
            graded.Grade.Lut = null;
        }
        else if (post.Grade.Lut is { } named)
        {
            graded.Grade.Lut = Require<LutOnGpu>(named.Index, content).Handle;
        }

        if (post.Screen.Canvas is { } paper)
        {
            graded.Screen.Canvas = Require<TextureOnGpu>(paper.Index, content).Handle;
        }

        if (!LensDirt)
        {
            graded.Lens.Dirt = default;
        }
        else if (post.Lens.Dirt.Texture is { } dirt)
        {
            graded.Lens.Dirt = post.Lens.Dirt with { Texture = Require<TextureOnGpu>(dirt.Index, content).Handle };
        }

        return graded;
    }

    /// <summary>A model by its ref's index. The built-in shapes other than the cube sit below zero.</summary>
    public ModelOnGpu ModelFor(int index, Content content) =>
        index < 0 ? _shapes[-index - 1] : Require<ModelOnGpu>(index, content);

    /// <summary>What a model is called in reports: its path, the built-in shape's name, or what it is.</summary>
    public static string NameOf(int index, Content content, string generated) => index switch
    {
        0 => "cube",
        < 0 => Shapes.BuiltInNames[-index - 1],
        _ => content.Store.Items[index - 1] is string path ? path : generated,
    };

    /// <summary>What stands in for an item whose content hasn't arrived, or failed to.</summary>
    private ItemOnGpu NotHere<T>(int index, Content content)
        where T : ItemOnGpu
    {
        var arrival = _loader.ArrivalOf(index)!;
        if (typeof(T) == typeof(ModelOnGpu))
        {
            return _noModel;
        }

        if (typeof(T) == typeof(TextureOnGpu) && arrival.IsCompleted)
        {
            return _clear ??= new TextureOnGpu(_renderer.Assets.CreateTexture(TextureData.FromPixels(1, 1, TextureKind.Color, new byte[4])));
        }

        throw new ObjectNotHereException(Describe(content.Store.Items[index - 1]), arrival);
    }

    /// <summary>What an item is called when it fails to load.</summary>
    private static string Describe(object item) => item switch
    {
        string path => path,
        TextureItem { Name: { } name } => name,
        SkyItem sky => sky.Name,
        LutItem lut => lut.Name,
        _ => item.GetType().Name,
    };
}
