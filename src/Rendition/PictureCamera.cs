using System.Numerics;

namespace Rendition;

/// <summary>
/// A camera that draws the frame's scene into a picture instead of the window, for <see cref="FrameExtras.Pictures"/>:
/// a screen in the world, a portrait in the interface. The picture is drawn before the window's, so a surface showing
/// it shows this frame's. It is drawn light: lit surfaces, the sky and the sun's shadow, tonemapped, with no ambient
/// occlusion, reflections, volumetric fog or anti-aliasing.
/// </summary>
/// <param name="Picture">The picture drawn into, from <see cref="RendererPictures.CreatePicture"/>.</param>
/// <param name="View">World to the camera's own space, where it looks down -z.</param>
/// <param name="Projection">
/// The camera's projection, with reversed depth as <see cref="FrameView.Projection"/> has it, for the picture's shape.
/// </param>
/// <param name="CameraPosition">Where the camera is in the world.</param>
public readonly record struct PictureCamera(TextureHandle Picture, Matrix4x4 View, Matrix4x4 Projection, Vector3 CameraPosition);
