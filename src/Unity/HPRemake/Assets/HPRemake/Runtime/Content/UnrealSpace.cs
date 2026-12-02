using UnityEngine;
using LVec3 = Unreal.Formats.Levels.Vec3;
using MVec3 = Unreal.Formats.Meshes.Vec3;
using MQuat = Unreal.Formats.Meshes.Quat;

namespace HPRemake.Content
{
    /// <summary>
    /// The one place where Unreal coordinates become Unity coordinates (docs/milestones/M1.md §1 "Coordinates").
    ///
    /// Unreal world: X forward, Y right, Z up, left-handed. Unity: X right, Y up, Z forward, left-handed.
    /// Unity (x, y, z) = Unreal (Y, Z, X) — a cyclic permutation (det +1), so nothing is mirrored, winding is kept
    /// and Unreal's front faces (FPoly::CalcNormal sense, Engine.dll!0x961f0) stay front faces in Unity.
    /// Presentation scale: 1 UU = 0.02 m. The simulation (M2) keeps Unreal units.
    ///
    /// Rotators (65536 = 360°): Yaw turns +X toward +Y about Z, Pitch raises +X toward +Z, Roll lowers +Y toward −Z
    /// (rotation matrix of <see cref="Unreal.Formats.Levels.BrushTransform.Rotate"/>, applied roll → pitch → yaw).
    /// Unity: yaw about +Y with the same sign; pitch about +X and roll about +Z with the opposite sign, and
    /// Quaternion.Euler applies Z, X, Y in that order = Unreal's roll, pitch, yaw order. Verified against
    /// BrushTransform.Rotate by UnrealSpaceTests.
    ///
    /// Skeletal-mesh RAW space (Z up, +X forward, +Y = the model's left, right-handed; Meshes/MeshSpace.cs):
    /// the engine negates Y to get Unreal actor space (USkeletalMesh::GetMeshCoords, fchs at Engine.dll!0x11ac3b),
    /// so raw → Unity is (x, y, z) → (−y, z, x) (det −1). Quaternions under that mirror map as q' = (−M·q.xyz, q.w).
    /// </summary>
    public static class UnrealSpace
    {
        /// <summary>Metres per Unreal unit in presentation (M1.md design decision).</summary>
        public const float UnitScale = 0.02f;
        public const float RotatorToDegrees = 360f / 65536f;

        public static Vector3 ToUnity(float x, float y, float z) => new Vector3(y * UnitScale, z * UnitScale, x * UnitScale);
        public static Vector3 ToUnity(LVec3 v) => ToUnity(v.X, v.Y, v.Z);
        public static Vector3 ToUnity(MVec3 v) => ToUnity(v.X, v.Y, v.Z);

        /// <summary>Direction / unscaled vector (normals, axes): Unreal (X, Y, Z) → Unity (Y, Z, X).</summary>
        public static Vector3 DirToUnity(float x, float y, float z) => new Vector3(y, z, x);
        public static Vector3 DirToUnity(LVec3 v) => new Vector3(v.Y, v.Z, v.X);
        public static Vector3 DirToUnity(MVec3 v) => new Vector3(v.Y, v.Z, v.X);

        /// <summary>Unity position (metres) → Unreal units.</summary>
        public static LVec3 ToUnreal(Vector3 u) => new LVec3(u.z / UnitScale, u.x / UnitScale, u.y / UnitScale);

        /// <summary>Unreal rotator → Unity rotation.</summary>
        public static Quaternion ToUnity(int pitch, int yaw, int roll) =>
            Quaternion.Euler(-pitch * RotatorToDegrees, yaw * RotatorToDegrees, -roll * RotatorToDegrees);

        public static Quaternion ToUnity(Unreal.Formats.Levels.Rotator r) => ToUnity(r.Pitch, r.Yaw, r.Roll);
        public static Quaternion ToUnity(Unreal.Formats.Meshes.Rotator r) => ToUnity(r.Pitch, r.Yaw, r.Roll);

        /// <summary>Unity rotation → Unreal rotator (pitch, yaw, roll), for the camera readout.</summary>
        public static (int pitch, int yaw, int roll) ToRotator(Quaternion q)
        {
            var e = q.eulerAngles;
            int Wrap(float deg) { int v = Mathf.RoundToInt(deg / RotatorToDegrees) & 0xFFFF; return v >= 32768 ? v - 65536 : v; }
            return (Wrap(-e.x), Wrap(e.y), Wrap(-e.z));
        }

        /// <summary>Skeletal raw point/vector → Unity mesh space (unscaled, mirrored Y as the engine does).</summary>
        public static Vector3 SkeletalRawToUnity(MVec3 p) => new Vector3(-p.Y, p.Z, p.X);

        /// <summary>Rotation in skeletal raw space → the same rotation in Unity mesh space (improper basis change).</summary>
        public static Quaternion SkeletalRawToUnity(MQuat q) => new Quaternion(q.Y, -q.Z, -q.X, q.W);

        /// <summary>
        /// Skeletal mesh space → Unity for a mesh of either engine: KW-UE1 (HP1/HP2) raw space is mirrored
        /// (<see cref="SkeletalRawToUnity(MVec3)"/>); UE2 (HP3, H3.3) mesh space is Unreal space (left-handed), mapped by the
        /// proper axis rotation (Y, Z, X) — checked on HPCharacters_32.harry (upright with RotOrigin (0, −16384, 16384)).
        /// </summary>
        public static Vector3 SkeletalToUnity(MVec3 p, bool ue2) => ue2 ? new Vector3(p.Y, p.Z, p.X) : SkeletalRawToUnity(p);

        /// <summary>Rotation counterpart of <see cref="SkeletalToUnity(MVec3, bool)"/> (UE2: the same rotation in the permuted axes).</summary>
        public static Quaternion SkeletalToUnity(MQuat q, bool ue2) => ue2 ? new Quaternion(q.Y, q.Z, q.X, q.W) : SkeletalRawToUnity(q);

        /// <summary>Unreal-space (LodMesh vertex data, already Unreal space per MeshSpace.cs) → Unity, unscaled.</summary>
        public static Vector3 UnrealToUnityUnscaled(MVec3 p) => new Vector3(p.Y, p.Z, p.X);

        /// <summary>Per-axis Unreal scale vector (DrawScale3D, MainScale, …) → Unity localScale components.</summary>
        public static Vector3 ScaleToUnity(LVec3 s) => new Vector3(s.Y, s.Z, s.X);
    }
}
