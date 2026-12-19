namespace Rendition.Gpu;

/// <summary>
/// The rules every backend's bind groups keep the same: what a lent group layout must hold for a pipeline's shaders,
/// how a bind's name is found, and what fills a buffer or an image binding, with the errors that name what's wrong.
/// </summary>
internal static class GroupRules
{
    /// <summary>
    /// Throws unless <paramref name="entries"/> holds every binding <paramref name="shaders"/> declare in
    /// <paramref name="group"/>, of the same kind and at least as many, naming the shader, the binding and the group.
    /// Null entries, a layout adopted from outside the layer, aren't checked. Which stages see an entry isn't checked: a
    /// shader declares every binding its includes do, used or not, and the backends' validation already reports one it
    /// uses from a stage that can't see it.
    /// </summary>
    public static void CheckLent(GroupEntry[]? entries, IEnumerable<(string Name, ShaderLayout Layout)> shaders, int group)
    {
        if (entries is null)
        {
            return;
        }

        foreach (var (shader, layout) in shaders)
        {
            foreach (var (name, binding) in layout.Bindings.Where(named => named.Binding.Group == group))
            {
                var entry = entries.FirstOrDefault(entry => entry.Binding == binding.Binding);
                string? lack = Lack(entry, binding);
                if (lack is not null)
                {
                    throw new ArgumentException(
                        $"Shader '{shader}' needs '{name}' at binding {binding.Binding} of group {group}, which the group layout {lack}.");
                }
            }
        }
    }

    /// <summary>
    /// The binding named <paramref name="name"/> in the first of <paramref name="layouts"/> that declares it, or false
    /// when none does. One in another group than <paramref name="group"/> throws, naming <paramref name="pipeline"/>.
    /// </summary>
    public static bool TryFind(string pipeline, IEnumerable<ShaderLayout> layouts, string name, int group, out ShaderBinding binding)
    {
        foreach (var layout in layouts)
        {
            if (!layout.TryFind(name, out binding))
            {
                continue;
            }

            if (binding.Group != group)
            {
                throw new ArgumentException($"Shader '{pipeline}' has '{name}' in group {binding.Group}, not group {group}.");
            }

            return true;
        }

        binding = default;
        return false;
    }

    /// <summary>The entry of a group layout named <paramref name="name"/>; one the layout lacks throws.</summary>
    public static GroupEntry EntryNamed(GroupEntry[] entries, string name)
    {
        var entry = entries.FirstOrDefault(entry => entry.Name == name);
        return entry.Name is not null
            ? entry
            : throw new ArgumentException($"The group layout has no entry named '{name}'.", "binds");
    }

    public static BufferId BufferOf(in Bind bind, string maker) => bind.BufferId.Value != 0
        ? bind.BufferId
        : throw new ArgumentException($"'{bind.Name}' in '{maker}' is a buffer; bind it with Bind.Buffer.");

    public static ViewId ViewOf(in Bind bind, string maker) => bind.View.Value != 0
        ? bind.View
        : throw new ArgumentException($"'{bind.Name}' in '{maker}' is an image; bind it with Bind.Image or Bind.StorageImage.");

    /// <summary>What the entry lacks for the binding, or null when it has all of it. A missing entry has no name.</summary>
    internal static string? Lack(GroupEntry entry, ShaderBinding binding)
    {
        if (entry.Name is null)
        {
            return "lacks";
        }

        if (entry.Kind != binding.Kind)
        {
            return $"holds as {entry.Kind}, not {binding.Kind}";
        }

        // An entry of 0 is an array without a size, as Direct3D 12's material table lends. It fills a shader's array
        // without a size, or one sized 1, which a shader that never reads the array declares; a sized array of more
        // would read past the slots the table hands out.
        if (entry.Count == 0)
        {
            return binding.Count > 1 ? $"holds as an array without a size, not {binding.Count}" : null;
        }

        return entry.Count < binding.Count ? $"holds {entry.Count} of, not {binding.Count}" : null;
    }
}
