namespace Rendition.Gpu.Web;

/// <summary>What fills one binding of a WebGPU bind group.</summary>
internal enum WebResource
{
    Buffer = 1,
    View,
    Sampler,
}

/// <summary>One entry of a WebGPU bind group: the binding's number, what fills it and that thing's id.</summary>
internal readonly record struct WebEntry(int Binding, WebResource Kind, int Id);

/// <summary>
/// Turns a bind group's names into the binding numbers of one pipeline's web shaders. The web pass splits every image
/// read through a sampler into <c>X_image</c> and <c>X_sampler</c> and numbers each shader's bindings again, so the
/// numbers belong to the shaders, not to a group layout, and a name the renderer binds as <c>X</c> fills both halves.
/// A web shader that reads several images with one sampler declares only <c>X_image</c>, and the sampler, such as
/// <c>nearestSampler</c>, is one of the device's shared ones, filled by name. A name the shaders don't declare in the
/// group is left out, as a group made for a layout names more than one pipeline reads. See "Bind groups on the web" in
/// docs/design/gpu-layer.md.
/// </summary>
internal sealed class WebBindings(IReadOnlyDictionary<string, SamplerId> shared)
{
    /// <summary>
    /// The entries of group <paramref name="group"/> for the pipeline made of <paramref name="stages"/>, in binding
    /// order. Throws naming a binding nothing fills, or two stages that give one number different names.
    /// </summary>
    public WebEntry[] Resolve(string pipeline, IReadOnlyList<ShaderLayout> stages, int group, ReadOnlySpan<Bind> binds)
    {
        var declared = Declared(pipeline, stages, group);
        var byName = new Dictionary<string, (int Binding, ResourceKind Kind)>();
        foreach (var (binding, (name, kind)) in declared)
        {
            byName[name] = (binding, kind);
        }

        var filled = new SortedDictionary<int, WebEntry>();
        foreach (var bind in binds)
        {
            Fill(filled, byName, bind);
        }

        foreach (var (binding, (name, kind)) in declared)
        {
            if (filled.ContainsKey(binding))
            {
                continue;
            }

            if (kind == ResourceKind.Sampler && shared.TryGetValue(name, out var sampler))
            {
                filled[binding] = new WebEntry(binding, WebResource.Sampler, sampler.Value);
                continue;
            }

            throw new InvalidOperationException($"Nothing fills '{name}' in group {group} of '{pipeline}'.");
        }

        return [.. filled.Values];
    }

    // Every binding the stages declare in the group, by number.
    private static SortedDictionary<int, (string Name, ResourceKind Kind)> Declared(string pipeline, IReadOnlyList<ShaderLayout> stages, int group)
    {
        var declared = new SortedDictionary<int, (string Name, ResourceKind Kind)>();
        foreach (var stage in stages)
        {
            foreach (var (name, binding) in stage.Bindings)
            {
                if (binding.Group != group)
                {
                    continue;
                }

                if (declared.TryGetValue(binding.Binding, out var other) && other.Name != name)
                {
                    throw new InvalidOperationException(
                        $"'{pipeline}' has '{other.Name}' and '{name}' at binding {binding.Binding} of group {group}, which WebGPU can't tell apart.");
                }

                declared[binding.Binding] = (name, binding.Kind);
            }
        }

        return declared;
    }

    // Fills what one bind names: a buffer, an image with or without its sampler, a storage image or a sampler alone.
    private static void Fill(SortedDictionary<int, WebEntry> filled, Dictionary<string, (int Binding, ResourceKind Kind)> byName, in Bind bind)
    {
        if (bind.BufferId.Value != 0)
        {
            if (byName.TryGetValue(bind.Name, out var buffer))
            {
                filled[buffer.Binding] = new WebEntry(buffer.Binding, WebResource.Buffer, bind.BufferId.Value);
            }

            return;
        }

        if (byName.TryGetValue(bind.Name, out var whole))
        {
            // A storage image, a texture the shader declares alone, or a sampler the renderer names itself.
            filled[whole.Binding] = whole.Kind == ResourceKind.Sampler
                ? new WebEntry(whole.Binding, WebResource.Sampler, bind.Sampler.Value)
                : new WebEntry(whole.Binding, WebResource.View, bind.View.Value);
            return;
        }

        if (byName.TryGetValue(bind.Name + "_image", out var image))
        {
            filled[image.Binding] = new WebEntry(image.Binding, WebResource.View, bind.View.Value);
        }

        if (byName.TryGetValue(bind.Name + "_sampler", out var sampler))
        {
            filled[sampler.Binding] = new WebEntry(sampler.Binding, WebResource.Sampler, bind.Sampler.Value);
        }
    }
}
