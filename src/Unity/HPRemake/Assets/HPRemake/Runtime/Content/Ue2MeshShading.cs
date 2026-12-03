using System.Collections.Generic;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// HP3 (UE2) mesh lighting in the faithful lighting mode (H3.4; before: characters drawn unlit): the level's
    /// <see cref="Ue2ActorLighting"/> at the actor's location, evaluated per vertex of the posed mesh (BakeMesh) and
    /// written as vertex colours with alpha 0.5 — the UE1Surface shader's "lit mesh" path (texture × vertex light, the
    /// same path HP1's FaithfulLighting.ShadeActor feeds). A skinned renderer gets its own mesh copy. The caller relights
    /// a few times a second (**Not the original:** UE2 lights meshes every frame in hardware).
    /// </summary>
    public static class Ue2MeshShading
    {
        static readonly Dictionary<Renderer, (Mesh original, Mesh copy)> _copies = new Dictionary<Renderer, (Mesh, Mesh)>();
        static readonly List<Ue2Light> _lights = new List<Ue2Light>();

        /// <summary>Lights <paramref name="r"/> at <paramref name="position"/> (Unity space). False without UE2 lighting.</summary>
        public static bool Shade(LevelInstance level, Renderer r, Vector3 position)
        {
            if (level == null || level.Ue2ActorLights == null || r == null) return false;
            var smr = r as SkinnedMeshRenderer;
            if (smr == null || smr.sharedMesh == null) return false;
            var at = UnrealSpace.ToUnreal(position);
            level.Ue2ActorLights.Setup(new Vec3(at.X, at.Y, at.Z), _lights, out float ar, out float ag, out float ab);
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            var pos = baked.vertices;
            var nrm = baked.normals;
            Object.Destroy(baked);
            if (!_copies.TryGetValue(r, out var c) || c.copy == null)
            {
                var original = smr.sharedMesh;
                var copy = Object.Instantiate(original);
                copy.name = original.name + " (ue2 lit)";
                c = (original, copy);
                _copies[r] = c;
                smr.sharedMesh = copy;
            }
            var tr = r.transform;
            var col = new Color[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                var wp = UnrealSpace.ToUnreal(tr.TransformPoint(pos[i]));
                var wn = (nrm != null && i < nrm.Length ? tr.TransformDirection(nrm[i]) : Vector3.up).normalized;
                Ue2ActorLighting.Shade(_lights, ar, ag, ab, new Vec3(wp.X, wp.Y, wp.Z), new Vec3(wn.z, wn.x, wn.y), out float cr, out float cg, out float cb);
                col[i] = new Color(cr, cg, cb, 0.5f);
            }
            c.copy.colors = col;
            return true;
        }

        /// <summary>Drops the lit copy of a renderer that is going away.</summary>
        public static void Forget(Renderer r)
        {
            if (r == null || !_copies.TryGetValue(r, out var c)) return;
            // PERF round 3: a renderer that outlives this (a hidden level actor) gets its original mesh back, not a destroyed copy.
            if (r is SkinnedMeshRenderer smr && c.original != null && smr.sharedMesh == c.copy) smr.sharedMesh = c.original;
            if (c.copy != null) Object.Destroy(c.copy);
            _copies.Remove(r);
        }

        /// <summary>Gives every renderer its original mesh back and drops the copies (lighting mode change, level change).</summary>
        public static void Clear()
        {
            foreach (var kv in _copies)
            {
                if (kv.Key is SkinnedMeshRenderer smr && smr != null && kv.Value.original != null) smr.sharedMesh = kv.Value.original;
                if (kv.Value.copy != null) Object.Destroy(kv.Value.copy);
            }
            _copies.Clear();
        }
    }
}
