using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// A target a pass draws to whose layouts its caller moves, such as the window's image, adopted into the layer as
/// <see cref="AdoptedView.Held"/>. A target the layer made draws through its own view instead. It is adopted again
/// only when the target is remade: a new view, a new image or a new size. The image is checked as well as the view
/// because a driver can give a remade view the old handle.
/// </summary>
internal sealed class AdoptedTarget(VulkanGpu gpu) : IDisposable
{
    private (ImageView View, Image Image, Extent2D Extent, ViewId Id) _adopted;

    /// <summary>The id to draw to <paramref name="view"/> of <paramref name="image"/>, which is <paramref name="extent"/> big.</summary>
    public ViewId ForHeld(ImageView view, Image image, Extent2D extent)
    {
        // Silk's Extent2D.Equals boxes, so the sides are compared one by one.
        if (_adopted.View.Handle != view.Handle || _adopted.Image.Handle != image.Handle
            || _adopted.Extent.Width != extent.Width || _adopted.Extent.Height != extent.Height)
        {
            Dispose();
            var id = gpu.Bridge.Adopt(new AdoptedView(view, image, extent, Held: true));
            _adopted = (view, image, extent, id);
        }

        return _adopted.Id;
    }

    public void Dispose()
    {
        if (_adopted.Id.Value != 0)
        {
            gpu.Bridge.Release(_adopted.Id);
            _adopted = default;
        }
    }
}
