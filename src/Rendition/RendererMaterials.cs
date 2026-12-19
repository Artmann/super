namespace Rendition;

/// <summary>Reads back the renderer's materials, such as to make another like one with a texture swapped.</summary>
public static class RendererMaterials
{
    /// <summary>What a live material was made or last changed with. Throws for a destroyed material.</summary>
    public static Material MaterialOf(this Renderer renderer, MaterialHandle material)
    {
        var materials = renderer.FrameParts.SceneStores.Resources.Materials;
        if (!materials.IsLive(material))
        {
            throw new ArgumentException("The material does not exist.", nameof(material));
        }

        return materials.Slots.MaterialOf(material);
    }

    /// <summary>
    /// How many times a material's slot has been written, by making a material in it or changing one. It only grows, so
    /// something made from a material can tell when the slot holds another material, or a changed one, and make it again.
    /// </summary>
    public static int WritesOf(this Renderer renderer, MaterialHandle material) =>
        renderer.FrameParts.SceneStores.Resources.Materials.Slots.WritesOf(material);
}
