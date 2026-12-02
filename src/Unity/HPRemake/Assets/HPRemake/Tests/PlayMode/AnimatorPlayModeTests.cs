using System.Collections;
using HPRemake.Content;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace HPRemake.Tests
{
    /// <summary>Play-mode checks of presentation components on the real data (skipped without HP1\).</summary>
    public sealed class AnimatorPlayModeTests
    {
        [UnityTest]
        public IEnumerator Harry_Animates_In_Play_Mode()
        {
            var src = GameContentSource.Shared;
            if (src == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var asset = src.Meshes.Get("HarryPotter.skharryMesh");
            var root = new GameObject("harry");
            var mats = LevelBuilder.BuildMeshMaterials(src, asset, null, null, 0);
            var anim = MeshFactory.Instantiate(asset, mats, root.transform, 1f);
            Assert.That(anim.Play("run"), "skharryAnims has 'run'");
            var hand = System.Array.Find(anim.Bones, b => b.name.ToLowerInvariant().Contains("hand"));
            Assert.That(hand, Is.Not.Null);
            var p0 = hand.position;
            float t0 = anim.Time;
            for (int i = 0; i < 10; i++) yield return null;
            Assert.That(anim.Time, Is.Not.EqualTo(t0), "time advances in Update");
            Assert.That((hand.position - p0).magnitude, Is.GreaterThan(1e-4f), "bones move");
            Assert.That(anim.Time, Is.LessThanOrEqualTo(anim.Length));
            Object.Destroy(root);
            src.ClearUnityObjects();
        }

        sealed class OnePose : HPRemake.Game.IPoseSource
        {
            public HPRemake.Simulation.SimActorState S;
            public bool TryGetPose(int id, out HPRemake.Simulation.SimActorState s) { s = S; return id == S.Id; }
            public void CollectIds(System.Collections.Generic.List<int> into) => into.Add(S.Id);
            public int CurrentTick => 0;
        }

        /// <summary>M3 unity2 item 3: an actor whose AnimSequence becomes None (NPC pausing at a patrol point) keeps its last pose.</summary>
        [UnityTest]
        public IEnumerator Actor_WithoutAnimSequence_KeepsTheLastPose()
        {
            var src = GameContentSource.Shared;
            if (src == null) { Assert.Ignore("HP1 data not present"); yield break; }
            var go = new GameObject("presenter");
            var p = go.AddComponent<HPRemake.Game.ActorPresenter>();
            p.Content = src;
            var poses = new OnePose
            {
                S = new HPRemake.Simulation.SimActorState
                {
                    Id = 5, PlayerSlot = -1, ClassName = "Tut1Student", Mesh = "HarryPotter.skharryMesh", DrawType = 2, DrawScale = 1,
                    AnimSequence = "run", AnimFrame = 0.4f, AnimRate = 1,
                },
            };
            p.Poses = poses;
            yield return null;
            yield return null;
            Assert.That(p.AnimSource(5), Is.EqualTo("sim"));
            var anim = p.AnimatorOf(5);
            Assert.That(anim, Is.Not.Null);
            int seq = anim.Sequence;
            var before = System.Array.ConvertAll(anim.Bones, b => b.localRotation);

            poses.S.AnimSequence = null;
            poses.S.AnimFrame = 0f;
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(p.AnimSource(5), Is.EqualTo("held"));
            Assert.That(anim.Sequence, Is.EqualTo(seq), "the last sequence stays");
            Assert.That(anim.Playing, Is.False);
            for (int b = 0; b < before.Length; b++)
                Assert.That(Quaternion.Angle(before[b], anim.Bones[b].localRotation), Is.LessThan(0.01f), $"bone {anim.Bones[b].name} kept its pose");

            // A new sequence poses it again.
            poses.S.AnimSequence = "run";
            poses.S.AnimFrame = 0.9f;
            yield return null;
            Assert.That(p.AnimSource(5), Is.EqualTo("sim"));
            Object.Destroy(go);
            src.ClearUnityObjects();
        }
    }
}
