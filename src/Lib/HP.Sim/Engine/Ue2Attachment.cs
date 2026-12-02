namespace HP.Sim.Engine
{
    // H3.4 (hp3dev4): UE2 bone attachments (Engine.Actor AttachToBone / DetachFromBone, the Actor.uc "Movement" group's
    // AttachmentBone / RelativeLocation / RelativeRotation). HP3's held wands (Inventory.AttachToPawn → Pawn.AttachToBone
    // of the AttachmentWand at HPCharacter.HandBone), prop wands and attached emitters use them.
    public partial class Actor
    {
        /// <summary>Engine.Actor.AttachmentBone: the bone of <see cref="Base"/> this actor is attached to (None: none).</summary>
        [Ue2] public Name AttachmentBone;
        /// <summary>Engine.Actor.RelativeLocation: the offset from the attachment bone, in the bone's axes (UU).</summary>
        [Ue2] public Vector RelativeLocation;
        /// <summary>Engine.Actor.RelativeRotation: the rotation relative to the attachment bone.</summary>
        [Ue2] public Rotator RelativeRotation;

        /// <summary>
        /// AActor::execAttachToBone (UE2 native): <paramref name="Attachment"/> is based on this actor at bone
        /// <paramref name="BoneName"/>. **Not the original (labelled):** the simulation does not evaluate bones — the
        /// attachment is based on the actor and follows its Location (SetBase); the presentation places it at the drawn
        /// bone with RelativeLocation/RelativeRotation (UE2's per-frame UpdateAttachment). False without an attachment,
        /// a bone name or a mesh.
        /// </summary>
        [Ue2]
        public virtual bool AttachToBone(Actor Attachment, Name BoneName)
        {
            if (Attachment == null || Attachment == this || BoneName.IsNone || Mesh.IsNone) return false;
            if (Attachment.Base != null && Attachment.Base != this) Attachment.Base.DetachFromBone(Attachment);
            Attachment.AttachmentBone = BoneName;
            Attachment.SetLocation(Location);
            Attachment.SetBase(this);
            return true;
        }

        /// <summary>AActor::execDetachFromBone: the attachment leaves its bone (and base).</summary>
        [Ue2]
        public virtual bool DetachFromBone(Actor Attachment)
        {
            if (Attachment == null || Attachment.Base != this || Attachment.AttachmentBone.IsNone) return false;
            Attachment.AttachmentBone = Name.None;
            Attachment.SetBase(null);
            return true;
        }

        // ------------------------------------------------------------------------------------------------
        // H3.10 (owner feedback T11): bones evaluated in the simulation (USkeletalMeshInstance::GetBoneCoords) and the
        // per-tick attachment update (AActor::UpdateAttachment), so a bone-attached actor (the heroes' wands, the charge
        // spell on the wand's 'tip' bone and its trailing emitters) is where the drawn bone is.

        /// <summary>
        /// The base pose the presentation draws for this actor (UE2 single-channel reduction): channel 1 (the KW jump) while
        /// its alpha is at least ½, else the movement channel while its alpha is at least ½, else the main channel
        /// (AnimSequence/AnimFrame). Pawns override; other actors draw the main channel.
        /// </summary>
        [Ue2]
        public virtual void Ue2DrawnBasePose(out Name sequence, out float frame) { sequence = AnimSequence; frame = AnimFrame; }

        /// <summary>The UE2 blend stages drawn over the base pose (HP3: HPCharacter's cast channels 12/14). None here.</summary>
        [Ue2] public virtual void Ue2DrawnBlendStages(System.Collections.Generic.List<Ue2BlendStage> into) { }

        /// <summary>
        /// The mesh's drop under KW's bAlignBottom (USkeletalMesh::GetMeshCoords' KW drop, as the HP3 presentation draws
        /// it: pawns with bAlignBottom, bCollideWorld, a physics and no CT_Shape, not bone-attached, drawn as meshes go
        /// CollisionHeight + 2.5 down). **Not the original (labelled):** the UE2 drop was not traced (H3.5, H3.3 N1).
        /// </summary>
        [Ue2]
        public float Ue2MeshDropZ()
            => this is Pawn && bAlignBottom && bCollideWorld && AttachmentBone.IsNone && CollideType != ECollideType.CT_Shape
               && DrawType == EDrawType.DT_Mesh ? -(CollisionHeight + 2.5f) : 0f;

        /// <summary>The actor's frame the mesh is drawn in: Location + PrePivot + the align drop, the actor's Rotation axes.</summary>
        [Ue2]
        public Coords Ue2ActorCoords()
        {
            var c = Coords.FromRotation(Rotation);
            c.Origin = Location + PrePivot + new Vector(0f, 0f, Ue2MeshDropZ());
            return c;
        }

        [System.ThreadStatic] static System.Collections.Generic.List<Ue2BlendStage> _stageScratch;

        /// <summary>
        /// USkeletalMeshInstance::GetBoneCoords (UE2) in world space: the drawn pose (<see cref="Ue2DrawnBasePose"/> +
        /// <see cref="Ue2DrawnBlendStages"/>) of the mesh's bone (<see cref="IUe2BoneCoordsData"/>), turned and placed by
        /// <see cref="Ue2ActorCoords"/>. False without a skeletal mesh or that bone. **Not the original (labelled):** the
        /// pose is the presentation's reduction of UE2's channels (one movement channel, no tweens).
        /// </summary>
        [Ue2]
        public bool Ue2GetBoneCoords(Name bone, out Coords result)
        {
            result = default;
            if (Mesh.IsNone || bone.IsNone || !(XLevel?.Anims is IUe2BoneCoordsData bd)) return false;
            Ue2DrawnBasePose(out var seq, out var frame);
            (_stageScratch ??= new System.Collections.Generic.List<Ue2BlendStage>()).Clear();
            Ue2DrawnBlendStages(_stageScratch);
            if (!bd.TryGetUe2BoneCoords(Mesh, seq, frame, _stageScratch, bone, DrawScale, out var o, out var x, out var y, out var z)) return false;
            var a = Ue2ActorCoords();
            Vector W(Vector v) => new Vector(
                v.X * a.XAxis.X + v.Y * a.YAxis.X + v.Z * a.ZAxis.X,
                v.X * a.XAxis.Y + v.Y * a.YAxis.Y + v.Z * a.ZAxis.Y,
                v.X * a.XAxis.Z + v.Y * a.YAxis.Z + v.Z * a.ZAxis.Z);
            result.Origin = a.Origin + W(o);
            result.XAxis = W(x); result.YAxis = W(y); result.ZAxis = W(z);
            return true;
        }

        /// <summary>
        /// AActor::UpdateAttachment (UE2) for a bone-attached actor, run once per tick after its base (the base ticks
        /// first: Owner/TickParent order): Location = the base bone's origin + RelativeLocation in the bone's axes,
        /// Rotation = the bone's orientation composed with RelativeRotation. Moved without collision (as the native).
        /// </summary>
        [Ue2]
        public void Ue2UpdateAttachment()
        {
            if (AttachmentBone.IsNone || Base == null || Base.bDeleteMe) return;
            if (!Base.Ue2GetBoneCoords(AttachmentBone, out var b)) return;
            var r = RelativeLocation;
            var loc = b.Origin + b.XAxis * r.X + b.YAxis * r.Y + b.ZAxis * r.Z;
            var rc = Coords.FromRotation(RelativeRotation);
            Vector B(Vector v) => b.XAxis * v.X + b.YAxis * v.Y + b.ZAxis * v.Z;
            var rot = Pawn.OrthoRotation(B(rc.XAxis), B(rc.YAxis), B(rc.ZAxis));
            Location = loc;
            OldLocation = loc;
            Rotation = rot;
            XLevel.NoteColliderMoved(this);
        }    }
}
