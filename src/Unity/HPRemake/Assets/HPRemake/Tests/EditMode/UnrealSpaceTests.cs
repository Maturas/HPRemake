using HPRemake.Content;
using NUnit.Framework;
using Unreal.Formats.Levels;
using UnityEngine;
using MQuat = Unreal.Formats.Meshes.Quat;
using MVec3 = Unreal.Formats.Meshes.Vec3;

namespace HPRemake.Tests
{
    /// <summary>The one coordinate conversion (M1.md §1): axes, scale, rotators, skeletal mirror.</summary>
    public sealed class UnrealSpaceTests
    {
        static void Near(Vector3 a, Vector3 b, float tol = 1e-4f) =>
            Assert.That((a - b).magnitude, Is.LessThan(tol), $"{a:F5} vs {b:F5}");

        [Test]
        public void Axes_And_Scale()
        {
            // Unreal X forward → Unity +Z, Y right → +X, Z up → +Y; 1 UU = 0.02 m.
            Near(UnrealSpace.ToUnity(1f, 0f, 0f), new Vector3(0, 0, 0.02f));
            Near(UnrealSpace.ToUnity(0f, 1f, 0f), new Vector3(0.02f, 0, 0));
            Near(UnrealSpace.ToUnity(0f, 0f, 1f), new Vector3(0, 0.02f, 0));
            var u = UnrealSpace.ToUnreal(UnrealSpace.ToUnity(-658.25f, -1185.75f, -291.5f));
            Assert.That(u.X, Is.EqualTo(-658.25f).Within(1e-3f));
            Assert.That(u.Y, Is.EqualTo(-1185.75f).Within(1e-3f));
            Assert.That(u.Z, Is.EqualTo(-291.5f).Within(1e-3f));
        }

        [Test]
        public void Handedness_Is_Kept()
        {
            // Both systems are left-handed: Unreal X × Y = Z must map to Unity's cross product of the images.
            var x = UnrealSpace.DirToUnity(1, 0, 0);
            var y = UnrealSpace.DirToUnity(0, 1, 0);
            var z = UnrealSpace.DirToUnity(0, 0, 1);
            Near(Vector3.Cross(x, y), z);
        }

        [Test]
        public void Rotator_Matches_The_Engine_Rotation_Matrix()
        {
            var rnd = new System.Random(76);
            for (int i = 0; i < 200; i++)
            {
                var r = new Rotator(rnd.Next(-65536, 65536), rnd.Next(-65536, 65536), rnd.Next(-65536, 65536));
                var v = new Vec3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1);
                // BrushTransform.Rotate is UE1's FRotator → matrix (roll, then pitch, then yaw).
                var expect = UnrealSpace.DirToUnity(new BrushTransform { Rotation = r }.Rotate(v));
                var got = UnrealSpace.ToUnity(r) * UnrealSpace.DirToUnity(v);
                Near(got, expect, 1e-3f);
            }
        }

        [Test]
        public void Yaw_Turns_Forward_To_Right_And_Pitch_Looks_Up()
        {
            Near(UnrealSpace.ToUnity(0, 16384, 0) * Vector3.forward, Vector3.right);
            Near(UnrealSpace.ToUnity(16384, 0, 0) * Vector3.forward, Vector3.up);
        }

        [Test]
        public void Rotator_Round_Trip()
        {
            foreach (var (p, y, r) in new[] { (0, 0, 0), (-3404, -7606, 0), (2000, 30000, -1000), (0, -21830, 0) })
            {
                var q = UnrealSpace.ToUnity(p, y, r);
                var (p2, y2, r2) = UnrealSpace.ToRotator(q);
                Assert.That(Quaternion.Angle(q, UnrealSpace.ToUnity(p2, y2, r2)), Is.LessThan(0.05f));
            }
        }

        [Test]
        public void Skeletal_Mirror_Maps_Rotations_Consistently()
        {
            var rnd = new System.Random(9);
            for (int i = 0; i < 100; i++)
            {
                var q = new MQuat((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f).Normalized();
                var v = new MVec3((float)rnd.NextDouble() * 10, (float)rnd.NextDouble() * 10, (float)rnd.NextDouble() * 10);
                // Rotating in raw space then mapping == mapping then rotating with the mapped quaternion.
                Near(UnrealSpace.SkeletalRawToUnity(q.Rotate(v)), UnrealSpace.SkeletalRawToUnity(q) * UnrealSpace.SkeletalRawToUnity(v), 1e-3f);
            }
            // The mirror is the engine's: raw +Y (model's left) becomes Unity −X (left of a +Z-facing model).
            Near(UnrealSpace.SkeletalRawToUnity(new MVec3(0, 1, 0)), Vector3.left);
        }

        [Test]
        public void Mesh_Slot_Rule_Follows_UMesh_GetTexture()
        {
            string[] own = { "P.T0", "P.T1", null };
            string[] multi = new string[8];
            Assert.That(LevelBuilder.SlotTexture(own, 0, multi, null), Is.EqualTo("P.T0"));
            Assert.That(LevelBuilder.SlotTexture(own, 0, multi, "P.Skin"), Is.EqualTo("P.Skin"), "Skin replaces slot 0");
            Assert.That(LevelBuilder.SlotTexture(own, 1, multi, "P.Skin"), Is.EqualTo("P.T1"), "Skin does not replace a set slot != 0");
            Assert.That(LevelBuilder.SlotTexture(own, 2, multi, "P.Skin"), Is.EqualTo("P.Skin"), "Skin fills an empty slot");
            multi[1] = "P.M1";
            Assert.That(LevelBuilder.SlotTexture(own, 1, multi, "P.Skin"), Is.EqualTo("P.M1"), "MultiSkins win");
        }
    }
}
