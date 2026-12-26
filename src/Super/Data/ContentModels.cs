using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// What a game can ask about a model it named: its meshes by name, its triangles, its shape for physics, whether it's ready to draw, and letting it go.
/// Reached through the content's <c>Models</c>.
/// </summary>
public sealed class ContentModels
{
    private readonly ContentItems _items;
    private readonly Dictionary<int, string[]> _meshNames = [];
    private readonly List<DynamicMesh> _dynamic = [];

    internal ContentModels(ContentItems items, AnimatorRunner animators)
    {
        _items = items;
        Animators = animators;
    }

    /// <summary>The dynamic meshes not yet let go, whose writes the window sends before each frame.</summary>
    internal IReadOnlyList<DynamicMesh> DynamicMeshes => _dynamic;

    /// <summary>The animators the game loop moves on each tick: every one started from a rig this content read.</summary>
    internal AnimatorRunner Animators { get; }

    /// <summary>
    /// Joins models into one mesh with one material, to draw in place of them from far away: a town or a wood as one
    /// draw. Each part is a cooked model or a mesh made in code, with where it stands. Its triangles are thinned as
    /// <paramref name="options"/> say, and it keeps only its colour: a textured cooked model takes its texture's
    /// average colour. Glass and cut-out surfaces are left out. The cooked models are read and the mesh is built
    /// while content loads, off the main thread. Draw the result with <see cref="VisibilityRange.StandsIn"/> and the
    /// parts with <see cref="VisibilityRange.GivesWay"/> over the same distances, so one fades into the other. It
    /// can't be drawn static.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// There are no parts, a part is a built-in shape, a dynamic mesh, unloaded or not a model, or
    /// <see cref="MergeOptions.Divisions"/> is negative.
    /// </exception>
    public ModelRef Merged(IReadOnlyList<MergedPart> parts, MergeOptions? options = null) =>
        MergedMeshes.Add(_items, parts, options ?? new MergeOptions());

    /// <summary>
    /// Makes a mesh the game writes again whenever it changes, with <see cref="Super.DynamicMesh.Write"/>, such as a batch
    /// of sprites rebuilt as they move. It draws with <paramref name="surface"/>, whose textures must have been named
    /// first. Made <paramref name="channels"/>, each write gives <see cref="GeneratedMesh.ChannelsPerVertex"/> channels per
    /// vertex. Unlike <see cref="Content.Mesh"/>, rewriting it doesn't make a new model each time, so it allocates nothing
    /// once it's big enough. Let go of it with <see cref="Super.DynamicMesh.Dispose"/>.
    /// </summary>
    public DynamicMesh DynamicMesh(Surface surface, bool channels = false)
    {
        ItemChecks.RequireSurface(_items, surface);
        var mesh = new DynamicMesh(this, surface, channels);
        mesh.Model = _items.AddReusable(mesh);
        _items.Identities.MarkDynamic(mesh.Model.Index);
        _dynamic.Add(mesh);
        return mesh;
    }

    /// <summary>
    /// Reads the collision cooked beside a model, by the model's name, such as <c>props/stairs.glb</c>, for
    /// <c>Super.Physics</c> to make a collider of. It's read on the calling thread, and draws nothing, so it needn't
    /// wait for the model to load. Asking again gives the same one. A model whose sidecar has no <c>collision</c>
    /// setting stops here with a <see cref="ContentException"/>.
    /// </summary>
    public ModelCollision Collision(string name)
    {
        if (!_items.TryNamed(name, out ModelCollision collision))
        {
            collision = CookedBytes.Collision(_items.Files, name);
            _items.Remember(name, collision);
        }

        return collision;
    }

    /// <summary>
    /// Reads a cooked model's shape as a mesh made in code, to give it a surface its file doesn't have, change its
    /// vertices or measure it: hand the result to <see cref="Content.Mesh"/> to draw it. It has every triangle of the
    /// model, all with <paramref name="surface"/>, and none of the model's own materials, clips or morph targets. The
    /// vertices are as they were cooked, so it stands where the model would. It's read on the calling thread, afresh on
    /// every call, and names nothing, so the window uploads nothing. Textures it shares with other models aren't read. In
    /// a browser the model must have loaded first: name it with <see cref="Content.Model"/> and wait for
    /// <c>content.Ready()</c>. A name that isn't a cooked model, a model that can't be read or hasn't arrived, or
    /// one with a skeleton stops here with a <see cref="ContentException"/>.
    /// </summary>
    public GeneratedMesh Read(string name, Surface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ContentNames.Require(_items.Files, name, ContentKind.Model);
        ModelData model;
        try
        {
            model = ItemReads.LoadModelUntextured(name, _items.Files);
        }
        catch (ObjectNotHereException)
        {
            throw new ContentException([$"{name} hasn't arrived yet, and a browser can't wait for it here. Name it with content.Model and wait for content.Ready() before reading it."]);
        }
        catch (Exception problem) when (IsUnreadable(problem))
        {
            throw new ContentException([$"Could not read the model {name}: {problem.Message}"]);
        }

        if (model.Skeleton is not null)
        {
            throw new ContentException([$"{name} has a skeleton, and only a still model can be read as a mesh."]);
        }

        return new GeneratedMesh(model.Vertices, model.Indices, surface);
    }

    /// <summary>
    /// Picks the meshes of a cooked model that have these names, for a draw to show only those. A
    /// mesh is named by the node that holds it in the source file, the name an artist sees in the
    /// outliner, such as <c>Head_05b</c>. A mesh with several materials is cooked as several pieces
    /// under one name, and a name picks all of them. Names must match exactly. They're read from the
    /// front of the cooked model, so the geometry is never read. A name the model has no mesh called,
    /// an empty list, a model that isn't cooked, or a static model cooked without <c>keepMeshes</c>
    /// stops here with an <see cref="ArgumentException"/> or an <see cref="InvalidOperationException"/>.
    /// Not the same as <c>file#part</c> in a model's name, which is a split made at cook time into
    /// separate models.
    /// </summary>
    public MeshMask Meshes(ModelRef model, params ReadOnlySpan<string> names)
    {
        if (names.IsEmpty)
        {
            throw new ArgumentException("A mesh mask needs at least one mesh name.", nameof(names));
        }

        string[] all = MeshNamesOf(model, nameof(model));
        var kept = new List<int>();
        foreach (string name in names)
        {
            int before = kept.Count;
            for (int part = 0; part < all.Length; part++)
            {
                if (all[part] == name)
                {
                    kept.Add(part);
                }
            }

            if (kept.Count == before)
            {
                throw new ArgumentException(MissingMesh(ModelName(model.Index), name, all), nameof(names));
            }
        }

        return new MeshMask(model.Index, all.Length, CollectionsMarshal.AsSpan(kept));
    }

    /// <summary>
    /// The mesh names of a cooked model, once each, in the order they were cooked, so a game can
    /// see what <see cref="Meshes"/> takes.
    /// </summary>
    public IReadOnlyList<string> MeshNames(ModelRef model) => MeshNamesOf(model, nameof(model)).Distinct().ToArray();

    /// <summary>
    /// Whether this one model is ready to draw. Always true without a window, and false
    /// once it's unloaded.
    /// </summary>
    public bool IsReady(ModelRef model)
    {
        if (model.IsBuiltIn)
        {
            return true;
        }

        ItemChecks.RequireNamed(_items, model.Index, nameof(model));
        return !_items.Slots.IsGone(model.Index, model.Generation) && _items.Loading.IsReady(model.Index);
    }

    /// <summary>
    /// Lets go of a mesh or model. The window frees it, and drawing it afterwards fails.
    /// Naming the same file again later makes a new one.
    /// </summary>
    public void Unload(ModelRef model)
    {
        if (model.IsBuiltIn)
        {
            throw new ArgumentException("The built-in shapes, such as the cube, can't be unloaded.", nameof(model));
        }

        ItemChecks.RequireNamed(_items, model.Index, nameof(model));
        ItemChecks.RequireLoaded(_items, model.Index, model.Generation, nameof(model));
        object item = _items.Items[model.Index - 1];
        if (item is not (string or GeneratedMesh or MergedItem or Super.DynamicMesh))
        {
            throw new ArgumentException($"{nameof(model)} names {model.Index}, which is not a model.", nameof(model));
        }

        _items.MarkUnloaded(model.Index);
        _meshNames.Remove(model.Index);
        if (item is DynamicMesh dynamic)
        {
            dynamic.IsDisposed = true;
            _dynamic.Remove(dynamic);
        }

        if (item is string name)
        {
            _items.ForgetName<ModelRef>(name);
        }
    }

    /// <summary>Keeps the mesh names read with a model's rig, so <see cref="Meshes"/> needn't open the file again.</summary>
    internal void RememberMeshNames(int index, string[] names) => _meshNames.TryAdd(index, names);

    // What reading a model throws when its file is damaged or can't be opened. The reader trusts the counts and marks in
    // the file, so a damaged one can ask for an array of a negative or impossible size.
    private static bool IsUnreadable(Exception problem) => problem
        is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException
        or ArgumentException or OverflowException or FormatException or IndexOutOfRangeException
        or OutOfMemoryException;

    // One name for each piece the model is drawn in, so a name repeats for a mesh with several materials.
    private string[] MeshNamesOf(ModelRef model, string field)
    {
        if (model.IsBuiltIn)
        {
            throw new ArgumentException("The built-in shapes, such as the cube, are not cooked, so they have no mesh names.", field);
        }

        if (model.Index < 1 || model.Index > _items.Items.Count)
        {
            throw new ArgumentException($"{field} names {model.Index}, which this content never named, so it has no mesh names.", field);
        }

        ItemChecks.RequireLoaded(_items, model.Index, model.Generation, field);
        if (_meshNames.TryGetValue(model.Index, out var known))
        {
            return known;
        }

        if (_items.Items[model.Index - 1] is not string name)
        {
            throw new ArgumentException($"{field} names {model.Index}, which was made in code, not cooked, so it has no mesh names.", field);
        }

        string[] names = ReadMeshNames(name);
        _meshNames.Add(model.Index, names);
        return names;
    }

    private string[] ReadMeshNames(string name)
    {
        string[] names;
        using (var stream = _items.Files.Open(name))
        {
            names = ModelFile.ReadMeshNames(stream, name);
        }

        if (names.Length == 0)
        {
            throw new InvalidOperationException(
                $"{name} has no mesh names, because its file was cooked without them. A rigged model always has them. " +
                $"A static model needs \"keepMeshes\": true in {name}.cook.json, and then to be cooked again.");
        }

        return names;
    }

    private string ModelName(int index) => _items.Items[index - 1] as string ?? $"model {index}";

    // The first 20 names are listed, so a model with hundreds of meshes still gives a short message.
    private static string MissingMesh(string model, string name, string[] all)
    {
        const int Shown = 20;
        string[] distinct = all.Distinct().ToArray();
        string list = string.Join(", ", distinct.Take(Shown));
        string more = distinct.Length > Shown ? $", and {distinct.Length - Shown} more" : "";
        return $"{model} has no mesh called {name}. It has {distinct.Length} {(distinct.Length == 1 ? "mesh" : "meshes")}: {list}{more}.";
    }
}
