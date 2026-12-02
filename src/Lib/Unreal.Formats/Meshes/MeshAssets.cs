using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Meshes
{
    /// <summary>How <see cref="MeshAssets.FindAnimation"/> found a mesh's animation.</summary>
    public enum AnimationLink
    {
        None = 0,
        /// <summary>USkeletalMesh.DefaultAnimation (written by #exec MESH DEFAULTANIM; 403 such directives in HP1).</summary>
        DefaultAnimation = 1,
        /// <summary>Fallback for a null DefaultAnimation: an Animation export named like the mesh (xxxMesh → xxxAnims) — not engine behaviour.</summary>
        NameGuess = 2,
    }

    /// <summary>Lookup helpers over a game's packages.</summary>
    public static class MeshAssets
    {
        /// <summary>
        /// The animation the game plays on this mesh by default. USkeletalMesh::ApplyAnim (Engine.dll!0x11b710) uses the
        /// actor's SkelAnim (AActor+0x68, set by LinkSkelAnim Engine.dll!0x10a3e0) and, when that is None, copies the
        /// mesh's DefaultAnimation into it. Actor.SkelAnim is declared 'transient' (Engine/Actor.uc:102), so class
        /// defaults never carry it; only script (e.g. HPBase.TriggerChangeActorMesh.NewSkelAnim) changes it at runtime.
        /// Hence DefaultAnimation is the static link; the name guess is only a fallback for meshes without one.
        /// </summary>
        public static Animation FindAnimation(PackageSet set, Package pkg, SkeletalMesh mesh, out AnimationLink how, out string path)
        {
            how = AnimationLink.None;
            path = null;
            if (mesh.DefaultAnimationRef != 0)
            {
                Package defPkg = null;
                ExportEntry ex = null;
                bool ok;
                if (set != null) ok = set.Resolve(pkg, mesh.DefaultAnimationRef, out defPkg, out ex);
                else
                {
                    defPkg = pkg;
                    ex = pkg.Export(mesh.DefaultAnimationRef); // null for imports when no PackageSet is given
                    ok = ex != null;
                }
                if (ok && string.Equals(ex.ClassName, "Animation", StringComparison.OrdinalIgnoreCase))
                {
                    how = AnimationLink.DefaultAnimation;
                    path = defPkg.Name + "." + ex.Path;
                    return Animation.Read(defPkg, ex);
                }
                // H3.3: UE2 (HP3) meshes link a MeshAnimation.
                if (ok && Ue2MeshAnimationReader.IsMeshAnimation(ex.ClassName))
                {
                    how = AnimationLink.DefaultAnimation;
                    path = defPkg.Name + "." + ex.Path;
                    return Ue2MeshAnimationReader.Read(defPkg, ex);
                }
            }
            string baseName = mesh.Name.EndsWith("Mesh", StringComparison.OrdinalIgnoreCase) ? mesh.Name.Substring(0, mesh.Name.Length - 4) : mesh.Name;
            foreach (var cand in new[] { baseName + "Anims", baseName + "Anim", baseName })
            {
                var e = pkg.FindExport(cand, "Animation");
                if (e != null && string.Equals(e.ClassName, "Animation", StringComparison.OrdinalIgnoreCase))
                {
                    how = AnimationLink.NameGuess;
                    path = pkg.Name + "." + e.Path;
                    return Animation.Read(pkg, e);
                }
            }
            return null;
        }

        /// <summary>Every export of a mesh class or Animation in a package.</summary>
        public static IEnumerable<ExportEntry> MeshAndAnimationExports(Package pkg)
        {
            foreach (var e in pkg.Exports)
                if (MeshReader.IsMeshClass(e.ClassName) || string.Equals(e.ClassName, "Animation", StringComparison.OrdinalIgnoreCase))
                    yield return e;
        }
    }
}
