using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// The renderers of the inner games whose pictures a window draws. Each is made with its picture on the window
/// renderer's device, draws before the window's frame, and is disposed before its picture and before the window's
/// renderer. See "Inner games" in docs/design/engine.md.
/// </summary>
internal sealed class InnerScenes(Renderer renderer) : IDisposable
{
    private readonly List<SceneRenderer> _scenes = [];

    /// <summary>The last image a line said was too large, so it is said once and not with each frame.</summary>
    private GameImage? _tooLarge;

    /// <summary>
    /// Makes an inner game's picture and the renderer that draws it, and hands the game the renderer. Waits for the
    /// GPU. On a backend that has no inner renderer, and for a picture larger than the GPU can hold, the picture stays
    /// black, and a line says so.
    /// </summary>
    public TextureOnGpu Upload(InnerGame game)
    {
        var (width, height) = (game.Image.Width, game.Image.Height);
        Renderer inner;
        TextureHandle picture;
        try
        {
            inner = InnerRenderers.Create(renderer, new InnerRendererOptions(width, height), out picture);
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException)
        {
            Console.Error.WriteLine($"An inner game's picture stays black: {e.Message}");
            // One pixel, since a picture of the size asked for may be past what the GPU holds.
            return new TextureOnGpu(renderer.Assets.CreatePicture(1, 1));
        }

        var scene = new SceneRenderer(inner);
        _scenes.Add(scene);
        game.Drawn(scene, inner.Gpu);
        return new TextureOnGpu(picture) { Drawer = scene };
    }

    /// <summary>
    /// Draws the picture of each inner game that isn't hidden, before the window's frame, whose interface and surfaces
    /// sample them. The first frame an inner game is drawn makes its renderer.
    /// </summary>
    public void Draw(Content content, UploadedItems items, float time)
    {
        // A copy, as drawing one may end another.
        foreach (var game in content.Store.Inner.ToArray())
        {
            if (game.Hidden)
            {
                continue;
            }

            // One without a renderer stays black, and Upload has said why.
            var picture = items.Require<TextureOnGpu>(game.Texture.Index, game.Texture.Generation, content);
            if (picture?.Drawer is not null && Fits(game.Image))
            {
                game.Render(time);
            }
        }
    }

    // Whether the GPU can hold a picture as large as an inner game has been resized to. If not, it keeps what it showed.
    private bool Fits(GameImage image)
    {
        if (InnerRenderers.Holds(renderer, image.Width, image.Height))
        {
            return true;
        }

        if (!ReferenceEquals(_tooLarge, image))
        {
            _tooLarge = image;
            Console.Error.WriteLine(
                $"An inner game's picture keeps what it showed: {image.Width}x{image.Height} pixels are more than the GPU can hold.");
        }

        return false;
    }

    /// <summary>Disposes the renderer of a picture that is going. It draws into the picture, so it goes first.</summary>
    public void Remove(SceneRenderer scene)
    {
        _scenes.Remove(scene);
        scene.Dispose();
    }

    /// <summary>Disposes every inner game's renderer, before the renderer whose device they draw on goes.</summary>
    public void Dispose()
    {
        foreach (var scene in _scenes)
        {
            scene.Dispose();
        }

        _scenes.Clear();
    }
}
