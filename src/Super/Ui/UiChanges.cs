using System.Runtime.InteropServices;
using Rendition;

namespace Super.Ui;

/// <summary>
/// Whether the interface looks different, for a window that draws only when something changed. It compares what reaches
/// the screen, not what was described, so a view described anew that looks the same is no change.
/// </summary>
internal sealed class UiChanges
{
    private readonly Func<GameImage, int> _note;
    private readonly List<OverlayQuad> _seenQuads = [];
    private readonly List<GameImage> _seenImages = [];
    private readonly List<GameImage> _images = [];
    private float _seenBlur;
    private bool _changed;

    public UiChanges()
    {
        _note = image =>
        {
            _images.Add(image);
            return _images.Count;
        };
    }

    /// <summary>Whether <see cref="Look"/> compares at all. Off, it costs nothing.</summary>
    public bool Watching { get; set; }

    /// <summary>
    /// Compares the interface with the last look. Call it once the overlays are placed, and before the debug labels are
    /// drawn, which belong to the frame.
    /// </summary>
    public void Look(UiTree ui)
    {
        if (!Watching)
        {
            return;
        }

        // The renderer writes each picture's texture into its quad before every frame, so the last frame's are still
        // there. Which picture it is counts, so the quads get its place among them, and the pictures are compared.
        _images.Clear();
        ui.BindImages(_note);
        var quads = MemoryMarshal.AsBytes(ui.Quads);
        bool same = ui.World.Blur == _seenBlur
            && CollectionsMarshal.AsSpan(_images).SequenceEqual(CollectionsMarshal.AsSpan(_seenImages))
            && quads.SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_seenQuads)));
        if (same)
        {
            return;
        }

        _changed = true;
        _seenBlur = ui.World.Blur;
        _seenQuads.Clear();
        _seenQuads.AddRange(ui.Quads);
        _seenImages.Clear();
        _seenImages.AddRange(_images);
    }

    /// <summary>Whether a look found a change since the last take.</summary>
    public bool Take()
    {
        bool changed = _changed;
        _changed = false;
        return changed;
    }
}
