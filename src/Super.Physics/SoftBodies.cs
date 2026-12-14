using System.Numerics;
using System.Runtime.InteropServices;

namespace Super.Physics;

/// <summary>
/// The joltc soft body functions JoltPhysicsSharp doesn't wrap, for <see cref="ClothSet"/>. The structs mirror joltc's
/// header field for field. Plain pointers only: the browser's interpreter can't call through function pointer types.
/// joltc is built with single precision, so its RMat4 is a Mat4, which has the same layout as a Matrix4x4.
/// </summary>
internal static unsafe class SoftBodies
{
    [StructLayout(LayoutKind.Sequential)]
    public struct VertexAttributes
    {
        public float Compliance;
        public float ShearCompliance;
        public float BendCompliance;
        public int LraType;
        public float LraMaxDistanceMultiplier;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InvBind
    {
        public uint JointIndex;
        public Matrix4x4 Matrix;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SkinWeight
    {
        public uint InvBindIndex;
        public float Weight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Skinned
    {
        public uint Vertex;
        public SkinWeight Weight0;
        public SkinWeight Weight1;
        public SkinWeight Weight2;
        public SkinWeight Weight3;
        public float MaxDistance;
        public float BackStopDistance;
        public float BackStopRadius;
        public uint NormalInfo;
    }

    [DllImport("joltc", EntryPoint = "JPH_SoftBodySharedSettings_CreateConstraints2", CallingConvention = CallingConvention.Cdecl)]
    public static extern void CreateConstraints(IntPtr settings, VertexAttributes* attributes, uint count, int bendType, float angleTolerance);

    [DllImport("joltc", EntryPoint = "JPH_SoftBodySharedSettings_AddInvBind", CallingConvention = CallingConvention.Cdecl)]
    public static extern void AddInvBind(IntPtr settings, InvBind* invBind);

    [DllImport("joltc", EntryPoint = "JPH_SoftBodySharedSettings_AddSkinnedConstraint", CallingConvention = CallingConvention.Cdecl)]
    public static extern void AddSkinned(IntPtr settings, Skinned* skinned);

    [DllImport("joltc", EntryPoint = "JPH_Body_GetSoftBodyMotionProperties", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr MotionProperties(IntPtr body);

    /// <summary>Skins the pinned vertices; a null allocator uses joltc's shared one, so hold <see cref="JoltSystem.Shared"/>.</summary>
    [DllImport("joltc", EntryPoint = "JPH_SoftBodyMotionProperties_SkinVertices", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SkinVertices(IntPtr properties, Matrix4x4* centerOfMass, Matrix4x4* joints, uint jointCount, byte hardSkinAll, IntPtr allocator);

    /// <summary>Where the body's vertices are, in the world.</summary>
    [DllImport("joltc", EntryPoint = "JPH_Body_GetSoftBodyVertexPositions", CallingConvention = CallingConvention.Cdecl)]
    public static extern void VertexPositions(IntPtr body, Vector3* positions, uint capacity, uint* count);

    /// <summary>How fast a vertex moves, in the world.</summary>
    [DllImport("joltc", EntryPoint = "JPH_SoftBodyMotionProperties_GetVertexVelocity", CallingConvention = CallingConvention.Cdecl)]
    public static extern byte GetVertexVelocity(IntPtr properties, uint index, Vector3* velocity);

    [DllImport("joltc", EntryPoint = "JPH_SoftBodyMotionProperties_SetVertexVelocity", CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SetVertexVelocity(IntPtr properties, uint index, Vector3* velocity);
}
