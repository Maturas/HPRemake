namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>
        /// Engine.Actor.BoneNumber, native 268 (AActor::execBoneNumber, Engine.dll!0x118070, HP2): the bone's index in
        /// the skeletal mesh (USkeletalMesh::BoneIndex, -1 for an unknown name); 0 when the mesh is not skeletal (or no
        /// skeletal data is loaded).
        /// </summary>
        [KwV79] public int BoneNumber(Name Bone)
        {
            if (Mesh.IsNone || !(XLevel?.Anims is IBoneCoordsData bd)) return 0;
            return bd.TryGetBoneIndex(Mesh, Bone, out int i) ? i : 0;
        }

        /// <summary>
        /// Engine.Actor.AttachToOwner (a script function in HP2's Engine.u): PHYS_Trailer, AnimBone = Owner.BoneNumber(
        /// OwnerBone) + 1 (an unknown bone gives 0: the trailer follows the owner's origin).
        /// </summary>
        [KwV79] public virtual void AttachToOwner(Name OwnerBone = default)
        {
            SetPhysics(EPhysics.PHYS_Trailer);
            AnimBone = (byte)(Owner == null ? 0 : Owner.BoneNumber(OwnerBone) + 1);
        }

        /// <summary>The aux anim channel combined over this actor's pose (sequence, frame, root bone), for bone queries;
        /// none by default (hgame.harry: its HarryAnimChannel while combining).</summary>
        public virtual void GetAnimOverlay(out Name sequence, out float frame, out Name rootBone)
        {
            sequence = default; frame = 0f; rootBone = default;
        }

        /// <summary>
        /// USkeletalMesh::GetBoneCoords(Owner=this, bone) (Engine.dll!0x12dd40) in world space: the bone of the current
        /// pose (<see cref="AnimSequence"/> at <see cref="AnimFrame"/>, <see cref="IBoneCoordsData"/>) placed like
        /// <see cref="BonePos"/> (Location + PrePivot + the bAlignBottom drop + the actor rotation), axes turned by the
        /// actor rotation. False without skeletal data.
        /// </summary>
        public bool GetBoneCoordsWorld(int bone, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis)
        {
            origin = xAxis = yAxis = zAxis = Vector.Zero;
            if (Mesh.IsNone || !(XLevel?.Anims is IBoneCoordsData bd)) return false;
            GetAnimOverlay(out var os, out float of, out var ob);
            if (!bd.TryGetBoneCoordsLocal(Mesh, AnimSequence, AnimFrame, os, of, ob, bone, DrawScale, out var o, out var x, out var y, out var z)) return false;
            var c = Coords.FromRotation(Rotation);
            Vector W(Vector v) => new Vector(
                (float)((double)v.X * c.XAxis.X + (double)v.Y * c.YAxis.X + (double)v.Z * c.ZAxis.X),
                (float)((double)v.X * c.XAxis.Y + (double)v.Y * c.YAxis.Y + (double)v.Z * c.ZAxis.Y),
                (float)((double)v.X * c.XAxis.Z + (double)v.Y * c.YAxis.Z + (double)v.Z * c.ZAxis.Z));
            origin = Location + PrePivot + new Vector(0f, 0f, MeshAlignOffsetZ()) + W(o);
            xAxis = W(x); yAxis = W(y); zAxis = W(z);
            return true;
        }

        /// <summary>
        /// AActor::physTrailer as HP2's Engine.dll has it (!0x102470), H2.8:
        /// * a sprite trailer (DrawType DT_Sprite): FarMoveActor to the owner (+ PrePivot with bTrailerPrePivot) — the
        ///   bTrailerSameRotation sprite case (owner location minus a scaled axis) is not ported (**uncertain**, unused);
        /// * AnimBone ≠ 0 and the owner has a mesh: the owner's bone AnimBone − 1 (GetBoneCoords): location = the
        ///   bone's origin, rotation = OrthoRotation of the bone's axes;
        /// * otherwise: the owner's location (+ PrePivot turned by the owner's rotation, with bTrailerPrePivot or
        ///   bTrailerSameRotation); rotation = the owner's with bTrailerSameRotation, else rotator(−Owner.Velocity)
        ///   (zero when the owner is still);
        /// then, without bFixedRotationDir/bRotateToDesired, MoveActor by the difference with the new rotation; with
        /// either, FarMoveActor to the spot and MoveActor (0.01, 0, 0) with the new rotation (touches at the spot).
        /// Not the original: a non-skeletal owner's mesh coords (UMesh::GetBoneCoords) are approximated by its
        /// placement (Location, Rotation).
        /// </summary>
        protected void physTrailerKwV79(float DeltaTime)
        {
            var o = Owner;
            if (o == null) return;
            if (DrawType == EDrawType.DT_Sprite)
            {
                var sp = o.Location;
                if (bTrailerPrePivot) sp = sp + PrePivot;
                XLevel.FarMoveActor(this, sp, false, true);
                return;
            }
            Vector loc; Rotator rot;
            if (AnimBone != 0 && !o.Mesh.IsNone)
            {
                if (o.GetBoneCoordsWorld(AnimBone - 1, out var bo, out var bx, out var by, out var bz))
                {
                    loc = bo;
                    rot = Pawn.OrthoRotationTrunc(bx, by, bz);
                }
                else { loc = o.Location; rot = o.Rotation; }
            }
            else
            {
                loc = o.Location;
                if (bTrailerPrePivot || bTrailerSameRotation)
                {
                    var c = Coords.FromRotation(o.Rotation);
                    loc = loc + new Vector(
                        PrePivot.X * c.XAxis.X + PrePivot.Y * c.YAxis.X + PrePivot.Z * c.ZAxis.X,
                        PrePivot.X * c.XAxis.Y + PrePivot.Y * c.YAxis.Y + PrePivot.Z * c.ZAxis.Y,
                        PrePivot.X * c.XAxis.Z + PrePivot.Y * c.YAxis.Z + PrePivot.Z * c.ZAxis.Z);
                }
                if (bTrailerSameRotation) rot = o.Rotation;
                else
                {
                    var v = o.Velocity;
                    bool still = System.Math.Abs(v.X) < 0.0001f && System.Math.Abs(v.Y) < 0.0001f && System.Math.Abs(v.Z) < 0.0001f;
                    rot = still ? new Rotator(0, 0, 0) : new Vector(-v.X, -v.Y, -v.Z).Rotation();
                }
            }
            if (!bFixedRotationDir && !bRotateToDesired)
                XLevel.MoveActor(this, loc - Location, rot, out _);
            else
            {
                XLevel.FarMoveActor(this, loc, false, true);
                XLevel.MoveActor(this, new Vector(0.01f, 0f, 0f), rot, out _);
            }
        }
    }
}
