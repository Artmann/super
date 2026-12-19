using Rendition;

namespace Super;

/// <summary>
/// Copies of model materials with another colour texture, for draws whose <see cref="ModelOptions.Texture"/> swaps it.
/// Each material and texture gets one copy, so copies of a model drawn with one texture still batch together. A copy is
/// made again when its material changes, since a slot's writes only grow. They're kept until content unloads, or until
/// there are more than <see cref="MaxKept"/>.
/// </summary>
internal sealed class RetexturedMaterials(RetexturedMaterials.Renderer renderer)
{
    /// <summary>
    /// How many copies are kept. Past this, the ones this frame didn't use are let go, so a game that cycles through many
    /// textures doesn't fill the material slots. A quarter of them, which leaves the rest for models.
    /// </summary>
    internal const int MaxKept = 256;

    private readonly Dictionary<(MaterialHandle Source, int Writes, TextureHandle Texture), (MaterialHandle? Copy, long Frame)> _copies = [];
    private readonly List<(MaterialHandle, int, TextureHandle)> _unused = [];
    private long _frame;

    /// <summary>What the cache asks of the renderer.</summary>
    /// <param name="WritesOf">How many times a material's slot has been written.</param>
    /// <param name="Copy">Makes a copy of a material with another colour texture, or gives null when it has no colour texture to swap.</param>
    /// <param name="Destroy">Lets go of a copy.</param>
    internal readonly record struct Renderer(
        Func<MaterialHandle, int> WritesOf, Func<MaterialHandle, TextureHandle, MaterialHandle?> Copy, Action<MaterialHandle> Destroy);

    /// <summary>The renderer's own materials: a copy is the material with the texture in its colour slot.</summary>
    public static Renderer Of(Rendition.Renderer renderer) => new(
        material => renderer.WritesOf(material),
        (source, texture) => renderer.MaterialOf(source) is { Textures.BaseColor: not null } material
            ? renderer.Assets.CreateMaterial(material with { Textures = material.Textures with { BaseColor = texture } })
            : null,
        renderer.Assets.DestroyMaterial);

    /// <summary>Starts a frame, which the copies it uses are marked with.</summary>
    public void BeginFrame() => _frame++;

    /// <summary>
    /// Gives each part whose material has a colour texture the copy of it with <paramref name="texture"/> instead. A part
    /// whose material is a plain colour keeps it.
    /// </summary>
    public void Swap(Span<DrawItem> parts, TextureHandle texture)
    {
        foreach (ref var part in parts)
        {
            part.Material = CopyOf(part.Material, texture) ?? part.Material;
        }
    }

    /// <summary>Destroys every copy, since they point at textures being freed. They're made again when next used.</summary>
    public void DestroyAll()
    {
        foreach (var (copy, _) in _copies.Values)
        {
            if (copy is { } made)
            {
                renderer.Destroy(made);
            }
        }

        _copies.Clear();
    }

    /// <summary>
    /// Past <see cref="MaxKept"/>, lets go of every copy this frame didn't use. The renderer destroys them once the frames
    /// still in flight are done with them.
    /// </summary>
    public void ForgetUnused()
    {
        if (_copies.Count <= MaxKept)
        {
            return;
        }

        _unused.Clear();
        foreach (var (key, copy) in _copies)
        {
            if (copy.Frame != _frame)
            {
                _unused.Add(key);
            }
        }

        foreach (var key in _unused)
        {
            if (_copies[key].Copy is { } made)
            {
                renderer.Destroy(made);
            }

            _copies.Remove(key);
        }
    }

    private MaterialHandle? CopyOf(MaterialHandle source, TextureHandle texture)
    {
        var key = (source, renderer.WritesOf(source), texture);
        if (_copies.TryGetValue(key, out var known))
        {
            _copies[key] = (known.Copy, _frame);
            return known.Copy;
        }

        var copy = renderer.Copy(source, texture);
        _copies.Add(key, (copy, _frame));
        return copy;
    }
}
