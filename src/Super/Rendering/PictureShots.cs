using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// The frame's picture cameras: every entity with a <see cref="Camera"/> and a <see cref="DrawsTo"/> that isn't
/// hidden and whose turn it is, placed and blended as the window's camera is, with its picture as the renderer numbers
/// it.
/// </summary>
internal sealed class PictureShots
{
    private readonly PictureTurns _turns = new();
    private (Entity Camera, DrawsTo To, Camera Shot)[] _shots = new (Entity, DrawsTo, Camera)[4];
    private PictureCamera[] _cameras = new PictureCamera[4];

    /// <summary>
    /// The picture cameras of the view's world that draw this frame, at most <paramref name="most"/>, for the renderer.
    /// See <see cref="Collect"/> and <see cref="PictureTurns"/>.
    /// </summary>
    public ReadOnlySpan<PictureCamera> Resolve(View view, UploadedItems items, Content content, int most)
    {
        if (view.Sources.World is not { } world || most == 0)
        {
            return default;
        }

        int count = Collect(world, content, (view.Blend, view.Clock.PoseAhead), ref _shots);
        count = _turns.Choose(_shots.AsSpan(0, count), most, content);
        if (_cameras.Length < count)
        {
            Array.Resize(ref _cameras, _shots.Length);
        }

        for (int i = 0; i < count; i++)
        {
            var (_, to, shot) = _shots[i];
            var picture = to.Picture;
            var finish = Finish(view.Effects.Look, to.Look);
            finish.Post = items.WithPostTextures(finish.Post, content);
            _cameras[i] = new PictureCamera(
                items.Require<TextureOnGpu>(picture.Texture.Index, picture.Texture.Generation, content).Handle,
                Matrix4x4.CreateLookAt(shot.Position, shot.Target, shot.Up),
                shot.Matrix(picture.Image.Width / (float)picture.Image.Height),
                shot.Eye)
            {
                Off = Leaves(to),
                Finish = finish,
                Layers = shot.Layers.Mask,
            };
        }

        return _cameras.AsSpan(0, count);
    }

    /// <summary>
    /// The effects a picture camera leaves out, on top of what the window's graphics settings already turn off: those
    /// its quality leaves out, particles and decals when it asks for none, and anti-aliasing and the occlusion's history when it skips frames, as they lean on the
    /// frame before.
    /// </summary>
    internal static RenderEffects Leaves(in DrawsTo to) =>
        Leaves(to.Quality)
        | (to.NoParticles ? RenderEffects.Particles : RenderEffects.None)
        | (to.NoDecals ? RenderEffects.Decals : RenderEffects.None)
        | (to.EachFrame ? RenderEffects.None : RenderEffects.AntiAliasing | RenderEffects.OcclusionHistory);

    /// <summary>
    /// The effects a picture of this quality leaves out, on top of what the window's graphics settings already turn
    /// off.
    /// </summary>
    internal static RenderEffects Leaves(PictureQuality quality)
    {
        const RenderEffects medium = RenderEffects.ScreenBounce | RenderEffects.Reflections
            | RenderEffects.SoftShadows | RenderEffects.DetailedOcclusion;
        const RenderEffects low = medium | RenderEffects.AmbientOcclusion | RenderEffects.OcclusionHistory
            | RenderEffects.ContactShadows | RenderEffects.MultiscatterSpecular;
        const RenderEffects lowest = low | RenderEffects.AntiAliasing | RenderEffects.Bloom
            | RenderEffects.LightShadows | RenderEffects.Subsurface;
        return quality switch
        {
            PictureQuality.High => RenderEffects.None,
            PictureQuality.Medium => medium,
            PictureQuality.Low => low,
            PictureQuality.Lowest => lowest,
            _ => throw new ArgumentOutOfRangeException(nameof(quality), quality, "That isn't a picture quality."),
        };
    }

    /// <summary>
    /// A picture's finish: the game's grade and paint without the vignette, grain, lens dirt and screen effects that belong to
    /// the window, with the picture's own look laid over them. The window's look stays with the window.
    /// </summary>
    internal static PictureFinish Finish(ViewLook game, in ArtLook look) => new()
    {
        Post = LookLayer.Finish(game.Finish with { Vignette = 0f, Grain = 0f, Lens = game.Finish.Lens with { Dirt = default }, Screen = default }, look),
        Paint = LookLayer.Paint(game.Paint, look),
        Retro = look.Retro,
    };

    /// <summary>
    /// Writes each picture camera's <see cref="DrawsTo"/> and the camera that draws it this frame into
    /// <paramref name="into"/>, growing it when it's full, and gives how many. A picture several cameras draw into
    /// goes to the one given its <see cref="DrawsTo"/> last. A hidden camera, and one whose picture was unloaded, is
    /// left out.
    /// </summary>
    internal static int Collect(World world, Content content, (float Blend, float PoseAhead) time, ref (Entity Camera, DrawsTo To, Camera Shot)[] into)
    {
        var holders = Newest.Holders<DrawsTo>(world);
        int count = 0;
        for (int i = holders.Length - 1; i >= 0; i--)
        {
            var entity = holders[i];
            if (!world.Has<Camera>(entity) || WorldFrame.IsHidden(world, entity))
            {
                continue;
            }

            var to = world.Get<DrawsTo>(entity);
            var picture = to.Picture;
            if (picture.Image is null)
            {
                throw new InvalidOperationException($"Entity {entity.Id}'s DrawsTo has no picture. Make one with content.Picture.");
            }

            if (content.Store.Slots.IsGone(picture.Texture.Index, picture.Texture.Generation) || Holds(into.AsSpan(0, count), picture))
            {
                continue;
            }

            if (count == into.Length)
            {
                Array.Resize(ref into, count * 2);
            }

            into[count++] = (entity, to, WorldCameras.Placed(world, entity, time.Blend, time.PoseAhead));
        }

        return count;
    }

    private static bool Holds(ReadOnlySpan<(Entity Camera, DrawsTo To, Camera Shot)> shots, CameraPicture picture)
    {
        foreach (var shot in shots)
        {
            if (shot.To.Picture.Texture == picture.Texture)
            {
                return true;
            }
        }

        return false;
    }
}
