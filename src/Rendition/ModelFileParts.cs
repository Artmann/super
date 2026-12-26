using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>Writes and reads the pieces of a <c>.rmodel</c> file. <see cref="ModelFile"/> puts them in order.</summary>
internal static class ModelFileParts
{
    private const byte TextureInside = 0;
    private const byte TextureByHash = 1;

    private const byte GeometryInside = 0;
    private const byte GeometryByHash = 1;

    private const byte NoSkeleton = 0;
    private const byte PlainSkeleton = 1;
    private const byte SkeletonWithSockets = 2;
    private const byte LimitedSkeleton = 3;
    private const byte HumanoidSkeleton = 4;

    // Set beside the skeleton's kind when the model has morph targets: their names and the clips' weights follow the clips.
    private const byte MorphedRig = 0x80;

    public static void WriteArray<T>(BinaryWriter writer, T[] items) where T : unmanaged
    {
        writer.Write(items.Length);
        writer.Write(MemoryMarshal.AsBytes(items.AsSpan()));
    }

    public static T[] ReadArray<T>(BinaryReader reader) where T : unmanaged
    {
        var items = new T[reader.ReadInt32()];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(items.AsSpan()));
        return items;
    }

    public static void WriteNames(BinaryWriter writer, string[] names)
    {
        writer.Write(names.Length);
        foreach (string name in names)
        {
            writer.Write(name);
        }
    }

    public static string[] ReadNames(BinaryReader reader)
    {
        var names = new string[reader.ReadInt32()];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = reader.ReadString();
        }

        return names;
    }

    public static void WriteRig(BinaryWriter writer, Skeleton? skeleton, AnimationClip[] clips)
    {
        // A skeleton with sockets, limits or human bones is marked apart and writes them after its bounds, so one without
        // writes the same bytes as before they existed. Each kind writes what the ones before it do too.
        byte kind = Kind(skeleton);
        writer.Write((byte)(kind | (skeleton?.Morphs.Length > 0 ? MorphedRig : 0)));
        if (skeleton is not null)
        {
            WriteNames(writer, skeleton.Names);
            WriteArray(writer, skeleton.Parents);
            WriteArray(writer, skeleton.Rest);
            WriteArray(writer, skeleton.InverseBind);
            WriteArray(writer, new[] { skeleton.RootTransform });
            WriteArray(writer, skeleton.Bounds ?? []);
            if (kind == HumanoidSkeleton)
            {
                WriteArray(writer, skeleton.StoredHumanoid!.Joints.ToArray());
            }

            if (kind >= LimitedSkeleton)
            {
                WriteArray(writer, skeleton.Limits);
            }

            if (kind >= SkeletonWithSockets)
            {
                WriteSockets(writer, skeleton.Sockets);
            }
        }

        writer.Write(clips.Length);
        foreach (var clip in clips)
        {
            clip.Write(writer);
        }

        if (skeleton?.Morphs.Length > 0)
        {
            WriteMorphs(writer, skeleton, clips);
        }
    }

    private static void WriteMorphs(BinaryWriter writer, Skeleton skeleton, AnimationClip[] clips)
    {
        WriteNames(writer, skeleton.Morphs);
        foreach (var clip in clips)
        {
            WriteArray(writer, clip.MorphWeights);
        }
    }

    private static byte Kind(Skeleton? skeleton) => skeleton switch
    {
        null => NoSkeleton,
        { StoredHumanoid: not null } => HumanoidSkeleton,
        { Limits.Length: > 0 } => LimitedSkeleton,
        { Sockets.Length: > 0 } => SkeletonWithSockets,
        _ => PlainSkeleton,
    };

    public static (Skeleton? Skeleton, AnimationClip[] Clips) ReadRig(BinaryReader reader)
    {
        Skeleton? skeleton = null;
        byte marks = reader.ReadByte();
        int kind = marks & ~MorphedRig;
        if (kind != NoSkeleton)
        {
            var names = ReadNames(reader);
            var parents = ReadArray<int>(reader);
            var rest = ReadArray<JointPose>(reader);
            var inverseBind = ReadArray<Matrix4x4>(reader);
            var root = ReadArray<Matrix4x4>(reader)[0];
            var bounds = ReadArray<JointBounds>(reader);
            skeleton = new Skeleton(names, parents, rest, inverseBind, root, bounds.Length == names.Length ? bounds : null);
            if (kind == HumanoidSkeleton)
            {
                skeleton = skeleton.WithHumanoid(HumanoidBones.Of(ReadArray<int>(reader)));
            }

            if (kind >= LimitedSkeleton)
            {
                skeleton = skeleton.WithLimits(ReadArray<JointLimit>(reader));
            }

            if (kind >= SkeletonWithSockets)
            {
                skeleton = skeleton.WithSockets(ReadSockets(reader));
            }
        }

        var clips = new AnimationClip[reader.ReadInt32()];
        for (int i = 0; i < clips.Length; i++)
        {
            clips[i] = AnimationClip.Read(reader);
        }

        return (marks & MorphedRig) != 0 ? ReadMorphs(reader, skeleton, clips) : (skeleton, clips);
    }

    private static (Skeleton Skeleton, AnimationClip[] Clips) ReadMorphs(BinaryReader reader, Skeleton? skeleton, AnimationClip[] clips)
    {
        if (skeleton is null)
        {
            throw new InvalidDataException("The model is damaged: it has morph targets on a rig with no skeleton. Cook it again.");
        }

        skeleton = skeleton.WithMorphs(ReadNames(reader));
        return (skeleton, [.. clips.Select(clip => clip.WithMorphWeights(ReadArray<float>(reader)))]);
    }

    private static void WriteSockets(BinaryWriter writer, Socket[] sockets)
    {
        writer.Write(sockets.Length);
        foreach (var socket in sockets)
        {
            writer.Write(socket.Name);
            writer.Write(socket.Joint);
            WriteArray(writer, new[] { socket.Position });
            WriteArray(writer, new[] { socket.Rotation });
        }
    }

    private static Socket[] ReadSockets(BinaryReader reader)
    {
        var sockets = new Socket[reader.ReadInt32()];
        for (int i = 0; i < sockets.Length; i++)
        {
            string name = reader.ReadString();
            int joint = reader.ReadInt32();
            var position = ReadArray<Vector3>(reader)[0];
            var rotation = ReadArray<Quaternion>(reader)[0];
            sockets[i] = new Socket(name, joint, position, rotation);
        }

        return sockets;
    }

    public static void WriteShaders(BinaryWriter writer, ModelMaterialShader?[] shaders)
    {
        writer.Write(shaders.Length);
        foreach (var shader in shaders)
        {
            writer.Write(shader is not null);
            if (shader is not null)
            {
                writer.Write(shader.Name);
                WriteArray(writer, shader.Parameters);
                WriteNames(writer, shader.Textures);
            }
        }
    }

    public static ModelMaterialShader?[] ReadShaders(BinaryReader reader)
    {
        var shaders = new ModelMaterialShader?[reader.ReadInt32()];
        for (int i = 0; i < shaders.Length; i++)
        {
            if (reader.ReadBoolean())
            {
                string shaderName = reader.ReadString();
                var parameters = ReadArray<Vector4>(reader);
                shaders[i] = new ModelMaterialShader(shaderName, parameters, ReadNames(reader));
            }
        }

        return shaders;
    }

    public static void WriteMasks(BinaryWriter writer, ModelMaterialMasks?[] materialMasks)
    {
        writer.Write(materialMasks.Length);
        foreach (var masks in materialMasks)
        {
            writer.Write(masks is not null);
            if (masks is not null)
            {
                writer.Write(masks.Texture);
                WriteArray(writer, new[] { masks.Wear, masks.Dirt });
            }
        }
    }

    public static ModelMaterialMasks?[] ReadMasks(BinaryReader reader)
    {
        var masks = new ModelMaterialMasks?[reader.ReadInt32()];
        for (int i = 0; i < masks.Length; i++)
        {
            if (reader.ReadBoolean())
            {
                int maskTexture = reader.ReadInt32();
                var layers = ReadArray<MaterialLayer>(reader);
                masks[i] = new ModelMaterialMasks(maskTexture, layers[0], layers[1]);
            }
        }

        return masks;
    }

    /// <summary>Writes the packed vertices and indices inside the file, or, with <paramref name="share"/>, the name they are kept under.</summary>
    public static void WriteGeometry(BinaryWriter writer, byte[] geometry, Func<byte[], string>? share)
    {
        if (share is null)
        {
            writer.Write(GeometryInside);
            writer.Write(geometry);
        }
        else
        {
            writer.Write(GeometryByHash);
            writer.Write(share(geometry));
        }
    }

    /// <summary>Reads the vertices and indices, opening those kept elsewhere with <paramref name="shared"/>.</summary>
    public static (Vertex[] Vertices, uint[] Indices) ReadGeometry(BinaryReader reader, string name, Func<string, Stream>? shared)
    {
        byte form = reader.ReadByte();
        if (form == GeometryInside)
        {
            return ModelGeometry.Unpack(reader.BaseStream, name);
        }

        if (form != GeometryByHash)
        {
            throw new InvalidDataException($"{name} is damaged: its geometry has the unknown form {form}. Cook it again.");
        }

        string reference = reader.ReadString();
        if (shared is null)
        {
            throw new InvalidDataException(
                $"{name} keeps its geometry in the cooked content beside it, so read it through Content, or cook it with super-cook file.");
        }

        using var stream = shared(reference);
        return ModelGeometry.Unpack(stream, $"{name}: geometry {reference}");
    }

    /// <summary>Writes each texture inside the file, or, with <paramref name="share"/>, the name it is kept under.</summary>
    public static void WriteTextures(BinaryWriter writer, TextureData[] textures, Func<TextureData, string>? share)
    {
        writer.Write(textures.Length);
        foreach (var texture in textures)
        {
            if (share is null)
            {
                writer.Write(TextureInside);
                texture.WriteBody(writer);
            }
            else
            {
                writer.Write(TextureByHash);
                writer.Write(share(texture));
            }
        }
    }

    /// <summary>Reads the textures, finding those kept elsewhere with <paramref name="texture"/>.</summary>
    public static TextureData[] ReadTextures(BinaryReader reader, string name, Func<string, TextureData>? texture)
    {
        var textures = new TextureData[reader.ReadInt32()];
        for (int i = 0; i < textures.Length; i++)
        {
            byte form = reader.ReadByte();
            if (form == TextureInside)
            {
                textures[i] = TextureData.ReadBody(reader);
            }
            else if (form == TextureByHash)
            {
                string reference = reader.ReadString();
                textures[i] = texture?.Invoke(reference) ?? throw new InvalidDataException(
                    $"{name} keeps its textures in the cooked content beside it, so read it through Content, or cook it with super-cook file.");
            }
            else
            {
                throw new InvalidDataException($"{name} is damaged: texture {i} has the unknown form {form}. Cook it again.");
            }
        }

        return textures;
    }
}
