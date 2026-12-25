using System.Numerics;
using Rendition;
using Silk.NET.Assimp;
using Assimp = Silk.NET.Assimp.Assimp;
using Skeleton = Rendition.Skeleton;

namespace Super.Cook.Models;

using Scene = Silk.NET.Assimp.Scene;

/// <summary>
/// A model as read from its file: its meshes, with their vertices turned, scaled and centred, its materials, and for a
/// rig its skeleton and clips.
/// </summary>
internal sealed record ReadModel(
    ModelMeshes Meshes, Vertex[] Vertices, ImportedMaterials Materials, Skeleton? Skeleton, List<AnimationClip> Clips, ModelMorphs Morphs);

/// <summary>
/// Reads a model's file with Assimp. A rigged model keeps its node tree, since the joints live there. A static one is
/// flattened into a single mesh space, which merges the meshes that share a material. With keepMeshes it keeps its node
/// tree instead, and each mesh is placed by its node, so every mesh stays its own part with its name.
/// </summary>
internal static unsafe class ModelReader
{
    // FindDegenerates takes out triangles with no area before the tangents, as Assimp's tangent for one differed between
    // platforms: not a number on a Mac, a direction on Windows. Without it the cooked bytes, and so the bakes, differ.
    private const PostProcessSteps Steps = PostProcessSteps.Triangulate
        | PostProcessSteps.FindDegenerates
        | PostProcessSteps.JoinIdenticalVertices
        | PostProcessSteps.GenerateSmoothNormals
        | PostProcessSteps.CalculateTangentSpace
        | PostProcessSteps.FlipUVs;

    private static readonly Lazy<Assimp> Api = new(Load);

    /// <summary>
    /// Assimp 6 on every platform. Silk.NET loads Assimp64.dll, which is 6, on Windows, but libassimp.5 on a Mac and
    /// on Linux, although the package carries 6 there too. Assimp 5 reads some glTF animations differently, so a
    /// Mac cooked other frames than Windows did.
    /// </summary>
    private static Assimp Load()
    {
        string? library = OperatingSystem.IsMacOS() ? "libassimp.6.dylib" : OperatingSystem.IsLinux() ? "libassimp.so.6" : null;
        return library is null ? Assimp.GetApi() : new Assimp(Assimp.CreateDefaultContext([library]));
    }

    /// <returns>The model, or null when it failed and said why.</returns>
    public static ReadModel? Read(ModelCook cook)
    {
        // Assimp opens the animation files itself, so the pipeline can't see them.
        foreach (var source in cook.Settings.Animations)
        {
            cook.Input.Track(source.File);
        }

        var assimp = Api.Value;
        Scene* scene;
        using (cook.Input.Time("assimp import"))
        {
            scene = Import(assimp, cook.Input.FullPath!);
        }

        try
        {
            if (scene == null || scene->MRootNode == null)
            {
                cook.Error($"Could not read {cook.Input.Name}: {assimp.GetErrorStringS()}");
                return null;
            }

            RigImporter? rig = SceneNodes.HasBones(scene) ? RigImporter.Read(scene, cook.Warning, cook.Settings.Humanoid) : null;
            if (rig is null && !Flatten(cook, assimp, ref scene))
            {
                return null;
            }

            return ReadScene(cook, assimp, scene, rig);
        }
        finally
        {
            if (scene != null)
            {
                assimp.FreeScene(scene);
            }
        }
    }

    /// <summary>
    /// Leaves out the meshes of a static model outside the node its settings name, and flattens it unless it keeps its
    /// meshes. False when that failed, which was reported.
    /// </summary>
    private static bool Flatten(ModelCook cook, Assimp assimp, ref Scene* scene)
    {
        if (cook.Settings.Node is { } keep && KeepNodes(scene->MRootNode, keep, false) == 0)
        {
            cook.Error($"No node with meshes has \"{keep}\" in its name.");
            return false;
        }

        if (PlacesByNode(cook, scene))
        {
            return true;
        }

        // On failure Assimp has already freed the scene.
        using (cook.Input.Time("assimp flatten"))
        {
            scene = assimp.ApplyPostProcessing(scene, (uint)PostProcessSteps.PreTransformVertices);
        }

        if (scene == null)
        {
            cook.Error($"Could not flatten {cook.Input.Name}: {assimp.GetErrorStringS()}");
            return false;
        }

        return true;
    }

    // Assimp's flattening moves the vertices but not their morph targets, so a static model with some is placed node by
    // node, as one that keeps its meshes is.
    private static bool PlacesByNode(ModelCook cook, Scene* scene) =>
        cook.Settings.KeepMeshes || new ModelMorphs(scene).Names.Length > 0;

    private static ReadModel? ReadScene(ModelCook cook, Assimp assimp, Scene* scene, RigImporter? rig)
    {
        AddEmbeddedTextures(scene, cook.Textures);
        var materials = ImportedMaterials.Read(cook, assimp, scene);
        var morphs = new ModelMorphs(scene);
        var meshes = AddMeshes(cook, scene, rig, materials, morphs);
        if ((rig is null ? [] : ReadClips(cook, assimp, scene, rig, morphs.Names)) is not { } clips)
        {
            return null;
        }

        // The turn, scale and centring go into the vertices, and for a rig into its skeleton
        // too, so skinning lands in the same space.
        var vertices = meshes.Vertices.ToArray();
        rig?.MoveToRest(vertices, morphs.Shapes);
        var settings = cook.Settings;
        var normalization = Normalization(vertices, settings.RotateY, settings.TargetLength, settings.KeepOrigin);
        ModelMeshes.Move(vertices, normalization, normalization);
        ModelMeshes.Move(morphs.Shapes, normalization, normalization);
        // Metre UVs are measured here, once the vertices are where the game draws them: a file's unit scale, a rig's
        // move to its rest pose and the settings' target length have all been applied, so a metre is an in-game metre.
        meshes.ToMetres(vertices);
        if (rig is null && morphs.Names.Length > 0)
        {
            morphs.Hold(cook, scene, vertices);
        }

        var skeleton = rig?.ToSkeleton(normalization, named: settings.Humanoid.Count > 0).WithBounds(vertices).WithMorphs(morphs.Names);
        morphs.ReadIndices = [.. meshes.Indices];
        return new ReadModel(meshes, vertices, materials, skeleton, clips, morphs);
    }

    // glTF materials refer to images stored inside the file as "*0", "*1" and so on, while
    // FBX materials use the image's original file name, so each is stored under both.
    private static void AddEmbeddedTextures(Scene* scene, ModelTextures textures)
    {
        for (uint i = 0; i < scene->MNumTextures; i++)
        {
            var embedded = scene->MTextures[i];
            if (embedded->MHeight != 0) // A height of 0 means the width is the size of an encoded image.
            {
                continue;
            }

            byte[] encoded = new ReadOnlySpan<byte>(embedded->PcData, (int)embedded->MWidth).ToArray();
            textures.AddEmbedded($"*{i}", encoded);
            string original = embedded->MFilename.AsString;
            if (original.Length > 0)
            {
                textures.AddEmbedded(Path.GetFileName(original.Replace('\\', '/')), encoded);
            }
        }
    }

    private static ModelMeshes AddMeshes(ModelCook cook, Scene* scene, RigImporter? rig, ImportedMaterials materials, ModelMorphs morphs)
    {
        // Only a placed mesh keeps its name. A merged part has no single mesh to name it after.
        bool named = rig is not null || cook.Settings.KeepMeshes;
        var meshes = new ModelMeshes();
        foreach (var (m, world, node) in Placements(scene, rig is null && PlacesByNode(cook, scene)))
        {
            var mesh = scene->MMeshes[m];
            int material = (int)mesh->MMaterialIndex;
            CheckUvs(cook, mesh, m, materials.Materials[material]);
            uint baseVertex = (uint)meshes.Vertices.Count;
            // Metre UVs are measured before a graph's width divides them, so ToMetres divides them itself.
            bool metres = cook.RuleFor(materials.Names[material])?.MetreUvs == true;
            var added = meshes.AddVertices(mesh, world, metres ? 0f : materials.GraphWidths[material], out int untangled);
            if (untangled > 0)
            {
                // Left as Assimp gave them, they light as not-a-number, and the screen effects spread it.
                cook.Warning($"mesh {m} ({mesh->MName.AsString}) has {untangled} vertices with no tangent, from triangles with no area; gave them one along the surface");
            }

            var shapes = morphs.Add(mesh, world, added, (int)baseVertex);
            rig?.Skin(mesh, (int)m, added, shapes);
            meshes.AddTriangles(mesh, baseVertex);
            if (metres)
            {
                meshes.MarkMetres(baseVertex, materials.GraphWidths[material]);
            }

            if (named)
            {
                meshes.MeshNames.Add(MeshName(rig?.NodeOfMeshName((int)m) ?? node, mesh));
            }
        }

        return meshes;
    }

    // Without UVs every texel read lands on one corner. A material with no textures doesn't care.
    private static void CheckUvs(ModelCook cook, Mesh* mesh, uint index, in ModelMaterial material)
    {
        if (mesh->MTextureCoords[0] == null && SamplesTexture(material))
        {
            cook.Warning($"mesh {index} ({mesh->MName.AsString}) has no UVs; using a flat tangent frame");
        }
    }

    /// <summary>Reads a rig's clips, its own and then its settings' animation files'. Null when a file can't be read, which was reported.</summary>
    private static List<AnimationClip>? ReadClips(ModelCook cook, Assimp assimp, Scene* scene, RigImporter rig, string[] morphs)
    {
        var clips = new List<AnimationClip>();
        for (uint a = 0; a < scene->MNumAnimations; a++)
        {
            var animation = scene->MAnimations[a];
            string name = animation->MName.AsString is { Length: > 0 } own ? own : $"clip{a}";
            AddClip(clips, rig.ReadClip(animation, name, morphs: MorphCurves.Read(scene, animation, morphs)));
        }

        foreach (var source in cook.Settings.Animations)
        {
            if (ReadClipFile(cook, assimp, source, rig, morphs) is not { } more)
            {
                return null;
            }

            more.ForEach(clip => AddClip(clips, clip));
        }

        return clips;
    }

    private static List<AnimationClip?>? ReadClipFile(ModelCook cook, Assimp assimp, AnimationSource source, RigImporter rig, string[] morphs)
    {
        if (source.Feet is not ("free" or "planted"))
        {
            cook.Error($"{source.File} has an unknown feet setting '{source.Feet}'. Use free or planted.");
            return null;
        }

        string path = Path.Combine(Path.GetDirectoryName(cook.Input.FullPath!)!, source.File);
        var extra = Import(assimp, path);
        if (extra == null)
        {
            cook.Error($"Could not read {source.File}: {assimp.GetErrorStringS()}");
            return null;
        }

        try
        {
            var file = ClipFile.Read(extra, source.File, source.Humanoid);
            var retarget = rig.Fit(file, source.Feet == "planted");
            var own = new string[extra->MNumAnimations];
            for (uint a = 0; a < own.Length; a++)
            {
                own[a] = extra->MAnimations[a]->MName.AsString;
            }

            var names = ClipNames(source, own);
            var clips = new List<AnimationClip?>();
            for (uint a = 0; a < own.Length; a++)
            {
                var animation = extra->MAnimations[a];
                clips.Add(rig.ReadClip(animation, names[a], source.InPlace, file, retarget, MorphCurves.Read(extra, animation, morphs)));
            }

            return clips;
        }
        finally
        {
            assimp.FreeScene(extra);
        }
    }

    /// <summary>
    /// The clips' names in the game, given their names in the file. A file with one clip names it after itself, or the
    /// settings' name. In a file of several, each clip keeps its own name, after the settings' name when there is one,
    /// such as <c>ual/Walk_Loop</c> for the name <c>ual/</c>. When some have no name, or share one, as Mixamo's takes
    /// all called <c>mixamo.com</c> do, they're numbered after the file or the settings' name instead.
    /// </summary>
    internal static string[] ClipNames(AnimationSource source, string[] own)
    {
        string name = source.Name ?? Path.GetFileNameWithoutExtension(source.File);
        if (own.Length == 1)
        {
            return [name];
        }

        bool named = own.All(clip => clip.Length > 0) && own.Distinct(StringComparer.Ordinal).Count() == own.Length;
        return named
            ? own.Select(clip => (source.Name ?? "") + clip).ToArray()
            : own.Select((_, index) => $"{name}{index + 1}").ToArray();
    }

    private static void AddClip(List<AnimationClip> clips, AnimationClip? clip)
    {
        if (clip is null)
        {
            return;
        }

        if (clips.Any(existing => existing.Name == clip.Name))
        {
            throw new InvalidDataException($"Two clips are called {clip.Name}. Give one a name in the settings file.");
        }

        clips.Add(clip);
    }

    private static Scene* Import(Assimp assimp, string path)
    {
        // Mixamo FBX files otherwise sprout pivot nodes, which would break joint names
        // between a character and its animation files.
        var properties = assimp.CreatePropertyStore();
        assimp.SetImportPropertyInteger(properties, "IMPORT_FBX_PRESERVE_PIVOTS", 0);
        // Take a triangle with no area out, rather than keep its corners as a line or a point.
        assimp.SetImportPropertyInteger(properties, "PP_FD_REMOVE", 1);
        var scene = assimp.ImportFileExWithProperties(path, (uint)Steps, null, properties);
        assimp.ReleasePropertyStore(properties);
        return scene;
    }

    private static bool SamplesTexture(ModelMaterial material)
    {
        return material.BaseColorTexture >= 0 || material.NormalTexture >= 0
            || material.SurfaceTexture >= 0 || material.EmissiveTexture >= 0
            || material.HeightTexture >= 0 || material.DetailColorTexture >= 0 || material.DetailNormalTexture >= 0;
    }

    // The meshes to cook, each with the transform that puts it in the model's space. With byNode, they
    // come in the order the nodes hold them, and each is placed by its node. Otherwise every mesh is
    // already in the model's space: a rig's meshes stay in their own space, since the rig importer
    // places them and the joints move them, and a merged static scene was flattened by Assimp.
    // Node is the name of the node holding the mesh when placed by node, and null otherwise.
    private static List<(uint Mesh, Matrix4x4 World, string? Node)> Placements(Scene* scene, bool byNode)
    {
        var placed = new List<(uint Mesh, Matrix4x4 World, string? Node)>();
        if (byNode)
        {
            Place(scene->MRootNode, Matrix4x4.Identity, placed);
        }
        else
        {
            for (uint m = 0; m < scene->MNumMeshes; m++)
            {
                placed.Add((m, Matrix4x4.Identity, null));
            }
        }

        return placed;
    }

    private static void Place(Node* node, in Matrix4x4 parent, List<(uint Mesh, Matrix4x4 World, string? Node)> placed)
    {
        // Assimp stores matrices for column vectors; this engine multiplies row vectors.
        var world = Matrix4x4.Transpose(node->MTransformation) * parent;
        string name = node->MName.AsString;
        for (uint i = 0; i < node->MNumMeshes; i++)
        {
            placed.Add((node->MMeshes[i], world, name));
        }

        for (uint c = 0; c < node->MNumChildren; c++)
        {
            Place(node->MChildren[c], world, placed);
        }
    }

    // A part is named by the node that holds its mesh: that's the name an artist sees in the outliner,
    // and it stays whole where Assimp splits a mesh with several materials into several meshes or
    // suffixes their names. A node with no name falls back to the mesh's own name.
    private static string MeshName(string? node, Mesh* mesh) =>
        string.IsNullOrEmpty(node) ? mesh->MName.AsString : node;

    // Drops the meshes of every node outside the ones named, so flattening leaves them out.
    // Returns how many nodes with meshes were kept.
    private static int KeepNodes(Node* node, string keep, bool inside)
    {
        inside |= node->MName.AsString.Contains(keep, StringComparison.OrdinalIgnoreCase);
        int kept = 0;
        if (!inside)
        {
            node->MNumMeshes = 0;
        }
        else if (node->MNumMeshes > 0)
        {
            kept++;
        }

        for (uint i = 0; i < node->MNumChildren; i++)
        {
            kept += KeepNodes(node->MChildren[i], keep, inside);
        }

        return kept;
    }

    // The transform that turns the model by rotateY degrees around the vertical axis, scales
    // it to real-world metres, centres it, and stands it on y = 0. The bounds are taken after
    // the turn, so the model fits its target length the way it will face. With keepOrigin the
    // turn and scale are about the file's own origin, and nothing is moved.
    private static Matrix4x4 Normalization(Vertex[] vertices, float rotateY, float targetLength, bool keepOrigin)
    {
        var turn = Matrix4x4.CreateRotationY(rotateY * MathF.PI / 180f);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (ref readonly var vertex in vertices.AsSpan())
        {
            var turned = Vector3.Transform(vertex.Position, turn);
            min = Vector3.Min(min, turned);
            max = Vector3.Max(max, turned);
        }

        var size = max - min;
        float scale = targetLength > 0f ? targetLength / MathF.Max(size.X, MathF.Max(size.Y, size.Z)) : 1f;
        if (keepOrigin)
        {
            return turn * Matrix4x4.CreateScale(scale);
        }

        var center = (min + max) * 0.5f;
        var shift = new Vector3(-center.X, -center.Y + size.Y * 0.5f, -center.Z);
        return turn * Matrix4x4.CreateTranslation(shift) * Matrix4x4.CreateScale(scale);
    }
}
