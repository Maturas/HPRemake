namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// Coordinate systems of HP1 mesh data and the conversions used by this library.
    ///
    /// 1. SkeletalMesh RAW space (Points, RefSkeleton, LocalPoints, animation keys): Z up, the character faces +X, its
    ///    LEFT hand is at +Y (Harry: 'Harry L Hand' y &gt; 0) — a right-handed system, as authored in 3ds Max
    ///    (FORMAT_SkeletalMesh.txt §5). Orientations are stored conjugated (see <see cref="SkeletalPose"/>).
    /// 2. Unreal world/actor space: X forward, Y right, Z up — left-handed. USkeletalMesh::GetMeshCoords
    ///    (Engine.dll!0x11aba0) builds the render frame as scale = DrawScale × Mesh.Scale, X and Y × Fatness/128
    ///    (actor byte +0x18f, 1/128 at .rdata 0x10472074 — field name uncertain), and NEGATES scale.Y
    ///    (fchs at Engine.dll!0x11ac3b): raw → Unreal mirrors Y. It also translates by −Origin (fchs on Origin.XYZ,
    ///    Engine.dll!0x11ad2f..0x11ad5a), applies RotOrigin and the actor rotation, and optionally drops the mesh so its
    ///    lowest point meets the collision cylinder ((Origin.Z − BoundingBox.Min.Z)·Scale.Z·DrawScale − (CollisionHeight+2.5),
    ///    actor flag bits 0x20/0x2 — semantics uncertain). The exact order of RotOrigin relative to the scale is
    ///    uncertain (the decompiled FCoords chain is ambiguous), so <see cref="SkeletalRawToUnreal"/> omits RotOrigin.
    ///    LodMesh (vertex animation) data: winding analysis (2 of the 4 HP1 LodMeshes are closed shells, both with
    ///    outward right-hand normals like skeletal data AFTER the Y mirror) indicates its raw space is already Unreal
    ///    space — inferred, uncertain.
    /// 3. glTF 2.0: Y up, +Z forward, +X = the model's LEFT, right-handed.
    ///    Skeletal raw → glTF: (x, y, z) → (y, z, x). This is a cyclic permutation (a proper rotation, det +1), so
    ///    quaternions map the same way, (qx, qy, qz, qw) → (qy, qz, qx, qw), and nothing is mirrored: forward +X → +Z,
    ///    left +Y → +X, up +Z → +Y. Equivalent to Unreal → glTF (x, y, z) → (−y, z, x) after the engine's Y mirror.
    /// Triangle winding: in 364 of 381 HP1 skeletal meshes the stored order (w0, w1, w2) gives INWARD right-hand
    /// normals in raw space (the rest are open/flat props), i.e. after the engine's Y mirror they are outward; glTF
    /// wants counter-clockwise front faces, so the exporter writes (w0, w2, w1).
    /// Root motion is not stored in the data (no RootTrack); see <see cref="MotionChunk"/>.
    /// </summary>
    public static class MeshSpace
    {
        /// <summary>Skeletal raw (Z up, +X forward, +Y left) → glTF (Y up, +Z forward, +X left).</summary>
        public static Vec3 SkeletalRawToGltf(Vec3 v) => new Vec3(v.Y, v.Z, v.X);

        /// <summary>Rotation in skeletal raw space → the same rotation in glTF space (proper basis change).</summary>
        public static Quat SkeletalRawToGltf(Quat q) => new Quat(q.Y, q.Z, q.X, q.W);

        /// <summary>Unreal (X forward, Y right, Z up; left-handed) → glTF. Mirrors (det −1): winding flips.</summary>
        public static Vec3 UnrealToGltf(Vec3 v) => new Vec3(-v.Y, v.Z, v.X);

        /// <summary>
        /// Raw skeletal point → Unreal actor-local space as GetMeshCoords does it without the actor parts:
        /// (p − Origin) × Scale × drawScale with Y negated. RotOrigin and the collision-cylinder drop are not applied
        /// (see the class remarks).
        /// </summary>
        public static Vec3 SkeletalRawToUnreal(Mesh mesh, Vec3 p, float drawScale = 1f)
        {
            var d = p - mesh.Origin;
            return new Vec3(d.X * mesh.Scale.X * drawScale, -d.Y * mesh.Scale.Y * drawScale, d.Z * mesh.Scale.Z * drawScale);
        }
    }
}
