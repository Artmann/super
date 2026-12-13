using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// The frame's picture cameras: every entity with a <see cref="Camera"/> and a <see cref="DrawsTo"/> that isn't
/// hidden, placed and blended as the window's camera is, with its picture as the renderer numbers it.
/// </summary>
internal sealed class PictureShots
{
    private (CameraPicture Picture, Camera Shot)[] _shots = new (CameraPicture, Camera)[4];
    private PictureCamera[] _cameras = new PictureCamera[4];

    /// <summary>The picture cameras of the view's world, as <see cref="Collect"/> chose them, for the renderer.</summary>
    public ReadOnlySpan<PictureCamera> Resolve(View view, UploadedItems items, Content content)
    {
        if (view.Sources.World is not { } world)
        {
            return default;
        }

        int count = Collect(world, content, (view.Blend, view.Clock.PoseAhead), ref _shots);
        if (_cameras.Length < count)
        {
            Array.Resize(ref _cameras, _shots.Length);
        }

        for (int i = 0; i < count; i++)
        {
            var (picture, shot) = _shots[i];
            _cameras[i] = new PictureCamera(
                items.Require<TextureOnGpu>(picture.Texture.Index, picture.Texture.Generation, content).Handle,
                Matrix4x4.CreateLookAt(shot.Position, shot.Target, shot.Up),
                shot.Matrix(picture.Image.Width / (float)picture.Image.Height),
                shot.Eye);
        }

        return _cameras.AsSpan(0, count);
    }

    /// <summary>
    /// Writes each picture and the camera that draws it this frame into <paramref name="into"/>, growing it when it's
    /// full, and gives how many. A picture several cameras draw into goes to the one given its <see cref="DrawsTo"/>
    /// last. A hidden camera, and one whose picture was unloaded, is left out.
    /// </summary>
    internal static int Collect(World world, Content content, (float Blend, float PoseAhead) time, ref (CameraPicture Picture, Camera Shot)[] into)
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

            var picture = world.Get<DrawsTo>(entity).Picture;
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

            into[count++] = (picture, WorldCameras.Placed(world, entity, time.Blend, time.PoseAhead));
        }

        return count;
    }

    private static bool Holds(ReadOnlySpan<(CameraPicture Picture, Camera Shot)> shots, CameraPicture picture)
    {
        foreach (var shot in shots)
        {
            if (shot.Picture.Texture == picture.Texture)
            {
                return true;
            }
        }

        return false;
    }
}
