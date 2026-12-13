using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// A picture a camera draws into, from <see cref="CameraPictures.Picture"/>. Give it to a camera entity with
/// <see cref="DrawsTo"/>, then show it in the world as a surface's <see cref="Surface.EmissiveTexture"/> or in the
/// interface as an image. It is black until a camera has drawn it, and keeps what was drawn last.
/// </summary>
public readonly record struct CameraPicture
{
    internal CameraPicture(TextureRef texture, GameImage image)
    {
        Texture = texture;
        Image = image;
    }

    /// <summary>The picture as a texture, for a surface, a particle or a shader.</summary>
    public TextureRef Texture { get; }

    /// <summary>The picture as an image for the interface. Its pixels live on the GPU, so they can't be read.</summary>
    public GameImage Image { get; }
}

/// <summary>
/// Makes an entity's <see cref="Camera"/> draw into a picture instead of the window. The camera follows its
/// <see cref="Transform"/> and <see cref="Parent"/> and blends between ticks like any other, and the picture's shape,
/// not the window's, sets how wide it sees. A <see cref="Hidden"/> camera stops drawing and its picture keeps what it
/// showed last. When several cameras draw into one picture, the newest entity's wins.
/// </summary>
public record struct DrawsTo(CameraPicture Picture);

/// <summary>Makes the pictures cameras draw into, and lets go of them.</summary>
public static class CameraPictures
{
    /// <summary>
    /// Names a picture of this many pixels for a camera to draw into. Each call makes a new one. Its size is its own:
    /// resizing the window leaves it alone. Every picture costs a full set of render targets at its size, so keep
    /// them as small as they show.
    /// </summary>
    public static CameraPicture Picture(this Content content, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var item = new TextureItem(null, null, content.Store.Files, TextureKind.Color, false) { Picture = (width, height) };
        var texture = TextureRef.Of(content.Store.AddReusable(item));
        return new CameraPicture(texture, new GameImage(width, height, texture.Index) { Generation = texture.Generation });
    }

    /// <summary>
    /// Lets go of a picture. The window frees it and what drew it, and a camera that still <see cref="DrawsTo"/> it
    /// stops drawing. A mesh whose surface names it must be unloaded first, as for any texture.
    /// </summary>
    public static void Unload(this Content content, CameraPicture picture) => content.Unload(picture.Texture);
}
