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
[SceneComponent]
public record struct DrawsTo(CameraPicture Picture)
{
    /// <summary>
    /// What the picture draws, at most what the window does. The default, <see cref="PictureQuality.High"/>, draws
    /// everything the window's graphics settings draw that a picture can.
    /// </summary>
    public PictureQuality Quality { get; init; }

    /// <summary>
    /// The picture's own look: its grade, retro pixels and paint, laid over the game's grade without its vignette,
    /// grain and screen effects, which belong to the window. The window's own look doesn't reach the picture, and a
    /// look's light changes the scene's suns and sky, so a picture leaves that part out.
    /// <see cref="Looks.SecurityCamera"/> makes a monitor's picture. The default leaves the game's grade as it is.
    /// </summary>
    public ArtLook Look { get; init; }

    /// <summary>
    /// Leaves particles out of the picture, such as the level's smoke over a minimap. They are on no
    /// <see cref="Layers"/>, so the camera's layers don't leave them out.
    /// </summary>
    public bool NoParticles { get; init; }

    /// <summary>Leaves decals out of the picture. They are on no <see cref="Layers"/> either.</summary>
    public bool NoDecals { get; init; }

    /// <summary>
    /// Draws the picture once every this many frames, for a screen that can show a slower feed. Cameras with the same
    /// <see cref="Every"/> take turns, so four cameras drawn every fourth frame cost one a frame. 0 and 1 draw it each
    /// frame, the default. A picture drawn less often than each frame has no anti-aliasing, which needs the frame
    /// before.
    /// </summary>
    public int Every
    {
        get;
        init => field = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A picture can't be drawn every fewer than 0 frames.");
    }

    /// <summary>
    /// Draws the picture only when asked with <see cref="CameraPictures.Redraw"/>, and once when its camera first
    /// draws, for a portrait or an item that doesn't move. It costs nothing in between. It has no anti-aliasing, as
    /// <see cref="Every"/>.
    /// </summary>
    public bool OnDemand { get; init; }

    /// <summary>How many times the game asked for the picture with <see cref="CameraPictures.Redraw"/>.</summary>
    internal int Asks { get; set; }

    /// <summary>Whether the picture is drawn each frame, so its anti-aliasing can lean on the frame before.</summary>
    internal readonly bool EachFrame => !OnDemand && Every <= 1;
}

/// <summary>How much a picture camera draws, for <see cref="DrawsTo.Quality"/>, from everything the window does down.</summary>
public enum PictureQuality
{
    /// <summary>Everything the window's graphics settings draw that a picture can.</summary>
    High,

    /// <summary>High without bounced light, reflections, soft shadow edges or the finest ambient occlusion.</summary>
    Medium,

    /// <summary>Medium without ambient occlusion, contact shadows or light bounced inside rough metal.</summary>
    Low,

    /// <summary>
    /// Low without anti-aliasing, glow, lamp shadows or light through skin: lit surfaces, the sun's shadow and the
    /// sky, for a small picture or many of them.
    /// </summary>
    Lowest,
}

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

    /// <summary>
    /// Asks a camera that draws <see cref="DrawsTo.OnDemand"/>, or less often than each frame, to draw its picture in
    /// the next frame, such as when a portrait's character changes clothes. Asking several times before then draws it
    /// once.
    /// </summary>
    public static void Redraw(this World world, Entity camera)
    {
        if (!world.Has<DrawsTo>(camera))
        {
            throw new ArgumentException($"Entity {camera.Id} has no DrawsTo, so it has no picture to draw.", nameof(camera));
        }

        world.Get<DrawsTo>(camera).Asks++;
    }
}
