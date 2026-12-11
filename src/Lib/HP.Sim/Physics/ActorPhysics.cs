using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    // Native AActor collision and physics (Engine.dll UnPhysic.cpp / UnActor.cpp ports, HP1 build).
    // Float operation order follows the decompile; see docs/specs/ue1-physics.md.
    public partial class Actor
    {
        // ------------------------------------------------------------------------------------------------
        // Collision helpers

        /// <summary>BSP of this actor's brush (movers/brushes), from the world's brush table (content, not state).</summary>
        public BspModel BrushModel
        {
            get
            {
                if (Brush.IsNone || XLevel == null || !(CollideType == ECollideType.CT_Shape || this is Mover)) return null;
                // H2.1 perf: the brush table is keyed by object path (case-insensitive string hash); remember the last
                // lookup per actor (same path string instance and world → same model). Misses are not cached.
                if (_brushModelCache != null && ReferenceEquals(_brushModelPath, Brush.Path) && ReferenceEquals(_brushModelWorld, XLevel))
                    return _brushModelCache;
                var m = XLevel.GetBrushModel(Brush);
                _brushModelCache = m; _brushModelPath = Brush.Path; _brushModelWorld = XLevel;
                return m;
            }
        }
        [NonSnapshot] BspModel _brushModelCache;
        [NonSnapshot] string _brushModelPath;
        [NonSnapshot] World _brushModelWorld;

        /// <summary>
        /// IMeshCollisionData.TryGetMeshCollisionBox for this actor's Mesh and DrawScale, remembered per actor (H2.1 perf:
        /// the content lookup takes a lock and two case-insensitive path hashes; collision asks for it per collider per
        /// line check). Recomputed when the data source, the Mesh path or DrawScale changes; same values as uncached.
        /// </summary>
        public bool CachedMeshCollisionBox(IMeshCollisionData md, out Vector min, out Vector max)
        {
            if (!ReferenceEquals(_meshBoxSrc, md) || !ReferenceEquals(_meshBoxPath, Mesh.Path) || _meshBoxScale != DrawScale)
            {
                _meshBoxOk = md.TryGetMeshCollisionBox(Mesh, DrawScale, out _meshBoxMin, out _meshBoxMax);
                _meshBoxSrc = md; _meshBoxPath = Mesh.Path; _meshBoxScale = DrawScale;
            }
            min = _meshBoxMin; max = _meshBoxMax;
            return _meshBoxOk;
        }
        [NonSnapshot] IMeshCollisionData _meshBoxSrc;
        [NonSnapshot] string _meshBoxPath;
        [NonSnapshot] float _meshBoxScale;
        [NonSnapshot] bool _meshBoxOk;
        [NonSnapshot] Vector _meshBoxMin, _meshBoxMax;
        /// <summary>Coords of the brush model in the world (ABrush::ToWorld) for brush primitives, else null.</summary>
        public Coords? BrushToWorld() => this is Brush b ? b.ToWorld() : (Coords?)null;

        /// <summary>AActor::GetCylinderExtent (Engine.dll!0x7a8c0): (R, R, H); CT_Box uses CollisionWidth for Y when non-zero.</summary>
        public Vector GetCylinderExtent()
        {
            if (CollideType == ECollideType.CT_Box)
                return new Vector(CollisionRadius, CollisionWidth == 0f ? CollisionRadius : CollisionWidth, CollisionHeight);
            return new Vector(CollisionRadius, CollisionRadius, CollisionHeight);
        }

        /// <summary>
        /// UPrimitive::GetCollisionBoundingBox (Engine.dll!0xf9fd0), world space: X/Y = Location ± Radius,
        /// Z = (CollisionWidth + Location.Z) ± CollisionHeight (KW vertical offset); a brush with a model: the model's
        /// box in the world (M4.1: before, brushes used the cylinder box too, so movers swept a 2·CollisionRadius
        /// square and stopped on pawns beside them — the Peeves doors in Lev_Tut3b).
        /// </summary>
        public void GetCollisionBoundingBox(out Vector min, out Vector max)
        {
            // A brush's primitive is its model: UModel inherits UBoxPrim::GetCollisionBoundingBox (Engine.dll!0xfe480;
            // ULevel::MoveActor !0xaa3fb passes 1): the model's BoundingBox corners through Owner->ToWorld(), their AABB.
            if (this is Brush br && BrushModel is BspModel bm && bm.HasBounds)
            {
                var c = br.ToWorld();
                min = max = default;
                for (int i = 0; i < 8; i++)
                {
                    var p = CoordsOps.TransformPointBy(new Vector((i & 1) == 0 ? bm.BoundsMin.X : bm.BoundsMax.X,
                        (i & 2) == 0 ? bm.BoundsMin.Y : bm.BoundsMax.Y, (i & 4) == 0 ? bm.BoundsMin.Z : bm.BoundsMax.Z), c);
                    if (i == 0) { min = max = p; continue; }
                    min = new Vector(System.Math.Min(min.X, p.X), System.Math.Min(min.Y, p.Y), System.Math.Min(min.Z, p.Z));
                    max = new Vector(System.Math.Max(max.X, p.X), System.Math.Max(max.Y, p.Y), System.Math.Max(max.Z, p.Z));
                }
                return;
            }
            // N7 (H3.3 owner feedback, the compartment door that never opened): a UE2 actor whose primitive is its static
            // mesh (AActor::GetPrimitive, HP3 Engine.dll!0xe27c0 — HP3's movers are static-mesh doors without a Brush)
            // takes UStaticMesh::GetCollisionBoundingBox: the mesh's BoundingBox through LocalToWorld (FBox::TransformBy,
            // the AABB of the eight corners). Before, the 160-UU CollisionRadius cylinder box was swept and the door
            // stopped on harry standing 118 UU away. **uncertain**: the HP3 function itself was not traced (stock UE2).
            if (XLevel != null && XLevel.IsUE2 && !bUseCylinderCollision && XLevel.StaticMeshPrimitive(this) is Collision.StaticMeshCollision sm && sm.HasBox)
            {
                var xf = LocalToWorldUe2();
                min = max = default;
                for (int i = 0; i < 8; i++)
                {
                    var p = xf.ToWorld(new Vector((i & 1) == 0 ? sm.BoxMin.X : sm.BoxMax.X,
                        (i & 2) == 0 ? sm.BoxMin.Y : sm.BoxMax.Y, (i & 4) == 0 ? sm.BoxMin.Z : sm.BoxMax.Z));
                    if (i == 0) { min = max = p; continue; }
                    min = new Vector(System.Math.Min(min.X, p.X), System.Math.Min(min.Y, p.Y), System.Math.Min(min.Z, p.Z));
                    max = new Vector(System.Math.Max(max.X, p.X), System.Math.Max(max.Y, p.Y), System.Math.Max(max.Z, p.Z));
                }
                return;
            }
            // A CT_Box actor's primitive is UBox (AActor::GetPrimitive !0x7a840): UBox::GetCollisionBoundingBox
            // (!0xfde10) takes the box ±(CollisionRadius, CollisionWidth or Radius, CollisionHeight) through the actor's
            // ToWorld coords (rotation, then Location) and returns the AABB of the eight corners — no KW vertical
            // CollisionWidth offset (that is the cylinder's). E.g. Lev2_Fire2's rolllog5 (R 40, W 115, H 80, yaw 16384)
            // swept a box 115 uu too high and fell through the floor.
            if (CollideType == ECollideType.CT_Box)
            {
                var e = GetCylinderExtent();
                var rc = Coords.FromRotation(Rotation);
                min = max = default;
                for (int i = 0; i < 8; i++)
                {
                    float lx = (i & 1) == 0 ? -e.X : e.X, ly = (i & 2) == 0 ? -e.Y : e.Y, lz = (i & 4) == 0 ? -e.Z : e.Z;
                    var p = rc.XAxis * lx + rc.YAxis * ly + rc.ZAxis * lz + Location;
                    if (i == 0) { min = max = p; continue; }
                    min = new Vector(System.Math.Min(min.X, p.X), System.Math.Min(min.Y, p.Y), System.Math.Min(min.Z, p.Z));
                    max = new Vector(System.Math.Max(max.X, p.X), System.Math.Max(max.Y, p.Y), System.Math.Max(max.Z, p.Z));
                }
                return;
            }
            // H2.13 (hp2story): a KW CT_Shape actor with a mesh: AActor::GetPrimitive (Engine.dll!0x7a840) is the mesh, whose
            // GetCollisionBoundingBox(Owner, 1) is the mesh box placed in the world (USkeletalMesh !0x11b560 / UMesh
            // !0xb81b0, MeshWorldBox) — not the cylinder with the KW CollisionWidth offset. Arena's Snake0 (CT_Shape, R/W
            // 126.7, H 6.4) swept a box 126.7 uu too high, dropped through the floor on its first walk, fell out of the
            // world and was destroyed, so 07070DuelSnake waited for "birthdone" forever.
            if (CollideType == ECollideType.CT_Shape && !Mesh.IsNone && MeshWorldBox(out var meshBox))
            {
                min = meshBox.Min;
                max = meshBox.Max;
                return;
            }
            if (CollideType > ECollideType.CT_Shape || (CollideType == ECollideType.CT_OrientedCylinder && XLevel != null && XLevel.IsKwV79))
            {
                World.KwBoundingBox(this, out min, out max);   // H2.1: HP2 oval / oriented cylinders
                return;
            }
            float z = KwCylinderZOffset + Location.Z;
            min = new Vector(Location.X - CollisionRadius, Location.Y - CollisionRadius, z - CollisionHeight);
            max = new Vector(Location.X + CollisionRadius, Location.Y + CollisionRadius, z + CollisionHeight);
        }

        /// <summary>
        /// The KW cylinder's vertical offset: HP1/HP2 (KW UE1) centre an actor's collision cylinder at Location.Z +
        /// CollisionWidth. FB1126 T17/T24 (hp3next): HP3's UE2 primitive does not (UPrimitive::LineCheck HP3
        /// Engine.dll!0x1048cbf0 and PointCheck !0x1048c8f0 use Location only), so 0 in UE2 worlds — the chests
        /// (CollisionWidth 32) had their cylinder 32 UU above them.
        /// </summary>
        public float KwCylinderZOffset => XLevel != null && XLevel.IsUE2 ? 0f : CollisionWidth;

        /// <summary>A brush actor that moves (IsA Brush with a Brush model and not bStatic).</summary>
        public bool IsMovingBrush() => this is Brush && !Brush.IsNone && !bStatic;
        public bool IsBrush() => this is Brush && !Brush.IsNone;

        /// <summary>
        /// H3.11, UE2 only: AActor::IsEncroacher (HP3 Engine.dll!0x1033b550) = bCollideActors && (IsMovingBrush() ||
        /// PHYS_KarmaRagDoll || PHYS_Karma and not a KConstraint); HP3's IsMovingBrush (!0x1033b4f0) = the field at 0x44
        /// set and IsAMover() — taken as a Mover with a static mesh or a brush (**uncertain**: the 0x44 field's name).
        /// HP.Sim has no Karma physics, so the Karma branches never hold.
        /// </summary>
        public bool IsEncroacherUe2() => bCollideActors && this is Mover && (!StaticMesh.IsNone || (this is Brush && !Brush.IsNone));

        /// <summary>A PlayerPawn controlled by a player (AActor::GetPlayerPawn / IsPlayer).</summary>
        public bool IsPlayer() => this is PlayerPawn p ? p.PlayerIndex >= 0 : (this is Pawn q && q.Controller != null && q.Controller.bIsPlayer);

        /// <summary>AActor::IsBasedOn (Engine.dll!0x523f0): this or one of its bases is Other.</summary>
        public bool IsBasedOn(Actor Other)
        {
            for (var t = this; t != null; t = t.Base) if (t == Other) return true;
            return false;
        }

        /// <summary>AActor::IsBlockedBy (Engine.dll!0x52100).</summary>
        public bool IsBlockedBy(Actor Other)
        {
            if (Other == Level) return bCollideWorld;
            if (CoopNoCollision(this, Other)) return false;   // co-op (not the original), see CoopIgnoresCollision
            // H3.1b, UE2 (HP3 Engine.dll AActor::IsBlockedBy !0xe2910): world geometry (static meshes, terrain, blocking
            // volumes) blocks whatever collides with the world. bWorldGeometry is never set in HP1/HP2 worlds.
            if (Other.bWorldGeometry) return bCollideWorld;
            // hp3content16 (H3.24), UE2 only: HP3's IsBlockedBy (!0xe2910) takes the brush branch for an Other that is a
            // brush *or an encroacher* (IsEncroacher: a colliding static-mesh mover) — such a mover blocks whatever collides
            // with the world (bCollideWorld) by its bBlockActors/bBlockPlayers, whatever this actor's own bBlockActors —
            // after letting an encroacher and an actor with bIgnoreEncroachers (pickups) pass (HP.Sim has no such field: no
            // non-blocking pawn sets it). Before, a static-mesh mover
            // blocked only blocking actors: the imps' wizard crackers (KWPawns, bBlockActors false) fell through FA3Harry's
            // tower floors (ElevatorMover0). **Deviation (labelled):** applied only to a non-player, non-blocking pawn that
            // collides with the world moving against such a mover (in the selected suite: only the imps' crackers); the
            // reverse branch (the mover encroaching on the actor), players, blocking pawns, projectiles and other actors keep
            // the earlier rule — the full rule cost the selected suite Hermione's Draconifors statue cast
            // (Herm_ByInput_WholeExam) and Ch2B's DLBS01 pickup; not yet investigated (docs/milestones/H3.24.md).
            if (XLevel != null && XLevel.IsUE2 && this is Pawn && !IsPlayer() && !bBlockActors && bCollideWorld && Other.IsEncroacherUe2() && !Other.IsBrush())
                return Other.bBlockActors;
            if (Other.IsBrush())
                return bCollideWorld && (IsPlayer() ? Other.bBlockPlayers : Other.bBlockActors);
            if (IsBrush())
                return Other.bCollideWorld && (Other.IsPlayer() ? bBlockPlayers : bBlockActors);
            bool mine = (IsPlayer() || this is Projectile) ? Other.bBlockPlayers : Other.bBlockActors;
            if (!mine) return false;
            return (Other.IsPlayer() || Other is Projectile) ? bBlockPlayers : bBlockActors;
        }

        /// <summary>AActor::IsOverlapping (Engine.dll!0x79d50): cylinder overlap; brushes never overlap.</summary>
        public bool IsOverlapping(Actor Other)
        {
            if (IsBrush() || Other.IsBrush()) return false;
            if (Other == Level) return false;
            float dx = Location.X - Other.Location.X, dy = Location.Y - Other.Location.Y;
            float r = Other.CollisionRadius + CollisionRadius;
            if (!(dx * dx + dy * dy < r * r)) return false;
            float dz = Location.Z - Other.Location.Z;
            float h = Other.CollisionHeight + CollisionHeight;
            return dz * dz < h * h;
        }

        /// <summary>
        /// H2.6: HP2's AActor::IsOverlapping(Other, Extra) (Engine.dll!0x103809c0): Other's primitive point check
        /// (cylinder, KW box, oval …) at this actor's Location with this actor's collision extent grown by Extra on every
        /// axis (MoveActor's untouch passes 0.1; CheckEncroachment's 0.5 is not used here, see there). HP1's version (!0x79d50) is the plain
        /// cylinder test above. **uncertain**: brushes and the level are kept out as in HP1 (the decompile is garbled there).
        /// </summary>
        public bool IsOverlappingKw(Actor Other, float Extra)
        {
            if (IsBrush() || Other.IsBrush()) return false;
            if (Other == Level || XLevel == null) return false;
            var e = GetCylinderExtent();
            var r = CheckResult.NoHit;
            return !XLevel.ActorPointCheck(Other, ref r, Location, new Vector(e.X + Extra, e.Y + Extra, e.Z + Extra));
        }

        /// <summary>
        /// Not the original (co-op, owner decision 2026-11-19, docs/specs/coop-rules.md §7): true when this actor and
        /// <paramref name="other"/> must neither block nor touch each other (nor stop each other's traces) whatever their
        /// collision flags say — an HP1 prop levitated by one player and the other players' pawns. Default false: with one
        /// player no override returns true, so collision is the original's.
        /// </summary>
        public virtual bool CoopIgnoresCollision(Actor other) => false;

        /// <summary>Either side of the pair ignores the other (co-op, <see cref="CoopIgnoresCollision"/>).</summary>
        public static bool CoopNoCollision(Actor a, Actor b) =>
            a != null && b != null && (a.CoopIgnoresCollision(b) || b.CoopIgnoresCollision(a));

        /// <summary>AActor::BeginTouch (Engine.dll!0x79fa0): TouchTo(this, Other) then TouchTo(Other, this).</summary>
        public void BeginTouch(Actor Other)
        {
            if (CoopNoCollision(this, Other)) return;   // co-op (not the original), see CoopIgnoresCollision
            if (TouchTo(this, Other)) TouchTo(Other, this);
        }

        /// <summary>
        /// Engine.dll!0x7a060: puts Other in a free Touching slot (the last free one; when full, evicts a PHYS_None
        /// toucher, else a non-pawn for a pawn, else a non-player for a player) and sends Touch.
        /// </summary>
        static bool TouchTo(Actor a, Actor other)
        {
            int slot = -1;
            for (int i = 0; i < 4; i++)
            {
                if (a.Touching[i] == null) slot = i;
                else if (a.Touching[i] == other) return true;
            }
            if (slot == -1)
            {
                for (int i = 0; i < 4; i++)
                    if (a.Touching[i].Physics == EPhysics.PHYS_None) { a.EndTouch(a.Touching[i], false); slot = i; }
                if (slot == -1 && other is Pawn)
                {
                    for (int i = 0; i < 4; i++)
                        if (!(a.Touching[i] is Pawn)) { a.EndTouch(a.Touching[i], false); slot = i; break; }
                    if (slot == -1)
                    {
                        if (!(other is Pawn op && op.bIsPlayer)) return true;
                        for (int i = 0; i < 4; i++)
                            if (!(a.Touching[i] is Pawn tp) || !tp.bIsPlayer) { a.EndTouch(a.Touching[i], false); slot = i; break; }
                    }
                }
            }
            if (slot >= 0)
            {
                a.Touching[slot] = other;
                a.Touch(other);
                if (a.Touching[slot] != other) return false;
            }
            return true;
        }

        /// <summary>AActor::EndTouch (Engine.dll!0x7a3a0): clears both sides and sends UnTouch (to self unless bNoNotifySelf).</summary>
        public void EndTouch(Actor Other, bool bNoNotifySelf)
        {
            for (int i = 0; i < 4; i++)
            {
                if (Touching[i] == Other)
                {
                    Touching[i] = null;
                    if (!bNoNotifySelf) UnTouch(Other);
                    break;
                }
            }
            for (int i = 0; i < 4; i++)
            {
                if (Other.Touching[i] == this)
                {
                    Other.Touching[i] = null;
                    Other.UnTouch(this);
                    break;
                }
            }
        }

        /// <summary>AActor::SetBase (Engine.dll!0x7a6b0): Detach/Attach on the old/new base (not the LevelInfo), BaseChange.</summary>
        public void SetBase(Actor NewBase, bool bNotifyActor = true)
        {
            for (var t = NewBase; t != null; t = t.Base) if (t == this) return; // no cycles
            if (NewBase == Base) return;
            if (Base != null && Base != Level)
            {
                Base.StandingCount--;
                Base.Detach(this);
            }
            Base = NewBase;
            if (Base != null && Base != Level)
            {
                Base.StandingCount++;
                Base.Attach(this);
            }
            if (bNotifyActor) BaseChange();
        }

        /// <summary>AActor::FindBase (Engine.dll!0xe4cb0): trace 8 units down with the cylinder extent, SetBase to the hit actor.</summary>
        public void FindBase()
        {
            XLevel.SingleLineCheck(out var hit, this, new Vector(Location.X, Location.Y, Location.Z - 8f), Location, TraceFlags.AllColliding, GetCylinderExtent());
            if (Base != hit.Actor) SetBase(hit.Actor, true);
        }

        /// <summary>
        /// AActor::setPhysics (Engine.dll!0xe4e20): walking/none/rolling/rotating/spider find or set a base, other modes
        /// clear it; PHYS_None and PHYS_Rotating zero Velocity and Acceleration.
        /// </summary>
        public void SetPhysics(EPhysics newPhysics, Actor NewFloor = null)
        {
            // H3.2: in a UE2 world a pawn's SetPhysics is the UE2 setPhysics (APawn::SetBase keeps Floor; volume notify).
            if (this is Pawn up && XLevel != null && XLevel.IsUE2) { up.SetPhysicsUe2(newPhysics, NewFloor, new Vector(0f, 0f, 1f)); return; }
            if (Physics == newPhysics) return;
            Physics = newPhysics;
            if (newPhysics == EPhysics.PHYS_Walking || newPhysics == EPhysics.PHYS_None || newPhysics == EPhysics.PHYS_Rolling ||
                newPhysics == EPhysics.PHYS_Rotating || newPhysics == EPhysics.PHYS_Spider)
            {
                if (NewFloor == null) FindBase();
                else if (Base != NewFloor) SetBase(NewFloor, true);
            }
            else if (Base != null) SetBase(null, true);
            if (Physics == EPhysics.PHYS_None || Physics == EPhysics.PHYS_Rotating)
            {
                Velocity = Vector.Zero;
                Acceleration = Vector.Zero;
            }
        }

        /// <summary>SetLocation (execSetLocation → ULevel::FarMoveActor).</summary>
        public bool SetLocation(Vector NewLocation) => XLevel.FarMoveActor(this, NewLocation);
        /// <summary>SetRotation (execSetRotation → MoveActor with zero delta).</summary>
        public bool SetRotation(Rotator NewRotation) => XLevel.MoveActor(this, Vector.Zero, NewRotation, out _);
        /// <summary>Move(Delta) (execMove → MoveActor).</summary>
        public bool Move(Vector Delta) => XLevel.MoveActor(this, Delta, Rotation, out _);
        public bool MoveSmooth(Vector Delta) => moveSmooth(Delta);

        /// <summary>AActor::SetCollision (Engine.dll!0x79b20).</summary>
        public void SetCollision(bool NewColActors, bool NewBlockActors, bool NewBlockPlayers)
        {
            bool wasColliding = bCollideActors;
            // hp3content5, UE2 (HP3 AActor::SetCollision Engine.dll!0x103e5e00): turning actor collision off ends every touch,
            // turning it on touches every actor it now overlaps. **Not the original (scope, labelled):** applied only to
            // actors that opt in (Ue2SetCollisionTouches: HP3's spells — the Draconifors flame launched on the bird's beak
            // touching the torch in front of it). For every actor it changes the chapter 1 routes (the spell cursor's and
            // the poxies' touches when their collision turns on: Hp3Ch1Tests.Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms
            // fails) — to be verified before it is widened.
            bool ue2 = XLevel != null && XLevel.IsUE2 && Ue2SetCollisionTouches;
            if (ue2 && wasColliding && !NewColActors)
                for (int i = 0; i < Touching.Length; i++)
                    if (Touching[i] != null) EndTouch(Touching[i], false);
            if (bCollideActors != NewColActors) XLevel?.InvalidateColliders();
            bCollideActors = NewColActors;
            bBlockActors = NewBlockActors;
            bBlockPlayers = NewBlockPlayers;
            // ... (not itself, what it is joined to, its owner, nor what blocks it).
            if (ue2 && NewColActors && !wasColliding) XLevel.Ue2SetCollisionTouches(this);
        }

        /// <summary>hp3content5: this actor's SetCollision touches/untouches as UE2's does (see SetCollision; opt-in).</summary>
        [Ue2] public virtual bool Ue2SetCollisionTouches => false;

        /// <summary>AActor::SetCollisionSize (Engine.dll!0x79c40); the script version also sets CollisionWidth.</summary>
        public bool SetCollisionSize(float NewRadius, float NewHeight, float NewWidth = 0f)
        {
            CollisionWidth = NewWidth;
            CollisionRadius = NewRadius;
            CollisionHeight = NewHeight;
            NoteColliderMoved();   // L1 collider grid (not the original)
            return true;
        }

        // ------------------------------------------------------------------------------------------------
        // Physics dispatch

        /// <summary>
        /// The physics modes' "not in a valid spot" test (physFalling !0xee700, physWalking !0xe6840, physProjectile
        /// !0xf2790: Region.ZoneNumber == 0, the BSP's outside zone; e.g. a picked-up bean flying 2·10⁷ uu in its last
        /// Move, tut1b_vase@1448). Worlds without a zoned BSP (hand-built test worlds) use Region.Zone == null as before.
        /// </summary>
        public bool OutsideWorld()
        {
            var m = XLevel?.Model;
            if (m == null || m.NumZones == 0) return Region.Zone == null;
            return Region.ZoneNumber == 0;
        }

        /// <summary>
        /// AActor::performPhysics (Engine.dll!0xe4fa0): Falling, Projectile, Rolling (as falling **uncertain**),
        /// MovingBrush (velocity from displacement), Trailer; physicsRotation when RotationRate is non-zero; PendingTouch.
        /// </summary>
        public virtual void performPhysics(float DeltaSeconds)
        {
            switch (Physics)
            {
                case EPhysics.PHYS_Falling: physFalling(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Projectile: physProjectile(DeltaSeconds, 0); break;
                case EPhysics.PHYS_MovingBrush:
                    OldLocation = Location;
                    physMovingBrush(DeltaSeconds);
                    float inv = 1f / DeltaSeconds;
                    Velocity = new Vector(inv * (Location.X - OldLocation.X), inv * (Location.Y - OldLocation.Y), inv * (Location.Z - OldLocation.Z));
                    break;
                case EPhysics.PHYS_Trailer: physTrailer(DeltaSeconds); break;
            }
            if ((RotationRate.Pitch & 0xffff) != 0 || (RotationRate.Yaw & 0xffff) != 0 || (RotationRate.Roll & 0xffff) != 0)
                physicsRotation(DeltaSeconds);
            ProcessPendingTouch();
        }

        protected void ProcessPendingTouch()
        {
            var pt = PendingTouch;
            if (pt != null)
            {
                pt.PostTouch(this);
                var p2 = PendingTouch;
                if (p2 != null)
                {
                    PendingTouch = p2.PendingTouch;
                    p2.PendingTouch = null;
                }
            }
        }

        /// <summary>PHYS_MovingBrush (Mover interpolation). Implemented by Mover.</summary>
        protected virtual void physMovingBrush(float DeltaTime) { }

        /// <summary>PHYS_Trailer: follow the owner (location, optionally rotation/prepivot). HP2: <see cref="physTrailerKwV79"/>.</summary>
        protected virtual void physTrailer(float DeltaTime)
        {
            if (Owner == null) return;
            if (XLevel.IsKwV79) { physTrailerKwV79(DeltaTime); return; }
            // H3.10 (UE2): a bone-attached trailer (HP3's charge spell on the wand's 'tip' bone) is placed by its
            // attachment (Ue2UpdateAttachment), not pulled to its owner's origin.
            // H3.22 (hp3content13): traced in HP3's Engine.dll — AActor::physTrailer (RVA 0x17eba0,
            // work/hp3/decomp/Engine/1047eba0_AActor__physTrailer.c) does nothing unless Owner != None AND Base == None
            // (`*(this+0x48) != 0 && *(this+0x4c) == 0`; 0x4c is Base, as AActor::SetBase reads it). A based trailer
            // stays with its base: HP3_FA1Ron's circling Carpe Retractum targets (PHYS_Trailer, based on the turning
            // Mover18) are given the caster as Owner by RetractumTarget.StatePullAndDrop and must not follow him.
            if (XLevel.IsUE2 && Base != null) return;
            var loc = Owner.Location;
            if (bTrailerPrePivot) loc = loc + PrePivot;
            XLevel.FarMoveActor(this, loc, false, true);
            if (bTrailerSameRotation) Rotation = Owner.Rotation;
        }

        /// <summary>
        /// AActor::physicsRotation (Engine.dll!0xe5c90): turns each axis by round(RotationRate*dt) with fixedTurn
        /// (toward DesiredRotation when bRotateToDesired); EndedRotation when reached.
        /// </summary>
        public void physicsRotation(float deltaTime)
        {
            if (!(bRotateToDesired || bFixedRotationDir)) return;
            if (bRotateToDesired && Rotation == DesiredRotation) return;
            int pitch = Rotation.Pitch, yaw = Rotation.Yaw, roll = Rotation.Roll;
            int dRoll = UMath.Round(RotationRate.Roll * deltaTime);
            int dYaw = UMath.Round(RotationRate.Yaw * deltaTime);
            int dPitch = UMath.Round(RotationRate.Pitch * deltaTime);
            if (dYaw != 0 && (!bRotateToDesired || DesiredRotation.Yaw != yaw)) yaw = fixedTurn(yaw, DesiredRotation.Yaw, dYaw);
            if (dPitch != 0 && (!bRotateToDesired || DesiredRotation.Pitch != pitch)) pitch = fixedTurn(pitch, DesiredRotation.Pitch, dPitch);
            if (dRoll != 0 && (!bRotateToDesired || DesiredRotation.Roll != roll)) roll = fixedTurn(roll, DesiredRotation.Roll, dRoll);
            var nr = new Rotator(pitch, yaw, roll);
            if (nr != Rotation) XLevel.MoveActor(this, Vector.Zero, nr, out _);
            if (bRotateToDesired && Rotation == DesiredRotation && IsProbing("EndedRotation")) EndedRotation();
        }

        /// <summary>AActor::fixedTurn (Engine.dll, 0x3ef9 thunk): turn current toward desired by at most deltaRate (65536 units).</summary>
        public int fixedTurn(int current, int desired, int deltaRate)
        {
            if (deltaRate == 0) return current & 0xffff;
            int cur = current & 0xffff;
            int des = desired & 0xffff;
            if (bFixedRotationDir)
            {
                if (!bRotateToDesired) return (cur + deltaRate) & 0xffff;
                int d;
                if (deltaRate < 1)
                {
                    int c = cur < des ? cur + 0x10000 : cur;
                    d = des - c;
                    if (d <= deltaRate) d = deltaRate;
                }
                else
                {
                    if (des < cur) des += 0x10000;
                    d = des - cur;
                    if (deltaRate <= d) return (cur + deltaRate) & 0xffff;
                }
                return (cur + d) & 0xffff;
            }
            if (bRotateToDesired)
            {
                int rate = deltaRate < 0 ? -deltaRate : deltaRate;
                if (des < cur)
                {
                    int d = cur - des;
                    if (0x7fff < d)
                    {
                        d = (des - cur) + 0x10000;
                        if (rate < d) return (cur + rate) & 0xffff;
                        return (cur + d) & 0xffff;
                    }
                    if (rate < d) return (cur - rate) & 0xffff;
                    return (cur - d) & 0xffff;
                }
                else
                {
                    int d = des - cur;
                    if (d < 0x8000)
                    {
                        if (rate < d) d = rate;
                        return (cur + d) & 0xffff;
                    }
                    d = (cur - des) + 0x10000;
                    if (rate < d) d = rate;
                    return (cur - d) & 0xffff;
                }
            }
            return cur & 0xffff;
        }

        /// <summary>
        /// AActor::TwoWallAdjust (Engine.dll!0x1c3c0): adjust Delta after hitting a second wall.
        /// </summary>
        public void TwoWallAdjust(Vector DesiredDir, ref Vector Delta, Vector HitNormal, Vector OldHitNormal, float HitTime)
        {
            if (0f < HitNormal.X * OldHitNormal.X + OldHitNormal.Z * HitNormal.Z + HitNormal.Y * OldHitNormal.Y)
            {
                float d = Delta.Z * HitNormal.Z + Delta.X * HitNormal.X + HitNormal.Y * Delta.Y;
                float k = 1f - HitTime;
                Delta = new Vector((Delta.X - d * HitNormal.X) * k, (Delta.Y - d * HitNormal.Y) * k, (Delta.Z - d * HitNormal.Z) * k);
                if (DesiredDir.X * Delta.X + DesiredDir.Y * Delta.Y + DesiredDir.Z * Delta.Z <= 0f) Delta = Vector.Zero;
            }
            else
            {
                var n = HitNormal;
                var o = OldHitNormal;
                var cross = new Vector(n.Y * o.Z - n.Z * o.Y, o.X * n.Z - n.X * o.Z, n.X * o.Y - n.Y * o.X);
                var nd = cross.SafeNormal();
                float k = (1f - HitTime) * (nd.Y * Delta.Y + nd.Z * Delta.Z + nd.X * Delta.X);
                Delta = new Vector(nd.X * k, nd.Y * k, nd.Z * k);
                if (DesiredDir.X * Delta.X + DesiredDir.Y * Delta.Y + DesiredDir.Z * Delta.Z < 0f)
                    Delta = new Vector(Delta.X * -1f, Delta.Y * -1f, Delta.Z * -1f);
            }
        }

        /// <summary>
        /// AActor::moveSmooth (Engine.dll!0xe4910): MoveActor; on a hit slide along the wall (HitWall(Normal, None)),
        /// then TwoWallAdjust and a third move.
        /// </summary>
        public bool moveSmooth(Vector Delta)
        {
            bool didHit = XLevel.MoveActor(this, Delta, Rotation, out var hit);
            if (hit.Time < 1f)
            {
                var n = hit.Normal;
                float d = n.X * Delta.X + Delta.Y * n.Y + Delta.Z * n.Z;
                float k = 1f - hit.Time;
                var adj = new Vector((Delta.X - d * n.X) * k, (Delta.Y - n.Y * d) * k, (Delta.Z - n.Z * d) * k);
                if (0f <= adj.X * Delta.X + Delta.Z * adj.Z + Delta.Y * adj.Y)
                {
                    var oldN = n;
                    var desired = Delta.SafeNormal();
                    HitWall(n, null);
                    XLevel.MoveActor(this, adj, Rotation, out hit);
                    if (hit.Time < 1f)
                    {
                        TwoWallAdjust(desired, ref adj, hit.Normal, oldN, hit.Time);
                        XLevel.MoveActor(this, adj, Rotation, out hit);
                    }
                }
            }
            return didHit;
        }

        /// <summary>
        /// AActor::processHitWall (Engine.dll!0xecc00): pawns hitting pawns are ignored; a pawn gets HitWall only when
        /// the wall faces the direction to its Destination more than MinHitWall; AI without a HitWall handler (not
        /// falling) instead sets MoveTimer = -1 and bFromWall.
        /// </summary>
        public void processHitWall(Vector HitNormal, Actor HitActor)
        {
            if (HitActor is Pawn) return;
            if (this is Pawn p)
            {
                if (Acceleration.X == 0f && Acceleration.Y == 0f && Acceleration.Z == 0f) return;
                // Direction toward the AI Destination (Pawn+0x298), not the acceleration.
                var dir = new Vector(p.Destination.X - Location.X, p.Destination.Y - Location.Y, p.Destination.Z - Location.Z).SafeNormal();
                float nz = HitNormal.Z, dz = dir.Z;
                if (Physics == EPhysics.PHYS_Walking) { nz = 0f; dz = 0f; }
                if (p.MinHitWall < dz * nz + HitNormal.X * dir.X + dir.Y * HitNormal.Y) return;
                if (!IsProbing("HitWall") && Physics != EPhysics.PHYS_Falling)
                {
                    p.MoveTimer = -1f;
                    p.bFromWall = true;
                    return;
                }
                HitWall(HitNormal, HitActor);
                return;
            }
            if (!IsProbing("HitWall")) return;
            HitWall(HitNormal, HitActor);
        }

        /// <summary>
        /// AActor::processLanded (Engine.dll!0xecef0), non-decoration path: Landed event; falling pawns switch to
        /// PHYS_Walking (others PHYS_None with zero velocity); a walking pawn normalises its acceleration and continues
        /// physWalking with the remaining time. Decoration stability probing is not ported (**uncertain**).
        /// </summary>
        public void processLanded(Vector HitNormal, Actor HitActor, float remainingTime, int Iterations)
        {
            // Zone "bounce" for non-pawns (ZoneInfo bit 9 at +0x2cc, KW): kept as decompiled.
            if (!bIsPawn && Region.Zone != null && Region.Zone.bBounceVelocity)
            {
                var zv = Region.Zone.ZoneVelocity;
                if (zv.X != 0f || zv.Y != 0f || zv.Z != 0f)
                {
                    Velocity = new Vector(zv.X + 0f, zv.Y + 0f, zv.Z + 80f);
                    return;
                }
            }
            Landed(HitNormal);
            if (Physics == EPhysics.PHYS_Falling)
            {
                if (this is Pawn) SetPhysics(EPhysics.PHYS_Walking, HitActor);
                else
                {
                    SetPhysics(EPhysics.PHYS_None, HitActor);
                    Velocity = Vector.Zero;
                }
            }
            if (Physics == EPhysics.PHYS_Walking && this is Pawn pawn)
            {
                Acceleration = Acceleration.SafeNormal();
                if (0.01f < remainingTime) pawn.physWalking(remainingTime, Iterations);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // PHYS_Falling (AActor::physFalling, Engine.dll!0xee700)

        /// <summary>
        /// Gravity integration with sub-steps of at most 0.1 s, air control for pawns, apex splitting, landing on
        /// floors with Normal.Z &gt; 0.7, wall sliding, terminal velocity. See ue1-physics.md §6.
        /// </summary>
        public void physFalling(float deltaTime, int Iterations)
        {
            var pawn = this as Pawn;
            // hp3content3: UE2 (HP3) non-pawns fall with the UE2 rules (the physics volume's gravity, 0.05 s steps).
            if (pawn == null && XLevel != null && XLevel.IsUE2) { Ue2PhysFallingActor(deltaTime, Iterations); return; }
            if (OutsideWorld())
            {
                FellOutOfWorld();
                return;
            }
            var oldAccel = Acceleration;
            float maxSpeed2D = 0f;
            if (pawn != null)
            {
                float effAir = pawn.AirControl;
                if (0.15f < effAir)
                {
                    float k = effAir * pawn.AccelRate;
                    var an = Acceleration.SafeNormal();
                    float ty = k * an.Y;
                    float tx = k * an.X + Velocity.X;
                    var testEnd = new Vector(tx * deltaTime + Location.X, (ty + Velocity.Y) * deltaTime + Location.Y, Location.Z);
                    XLevel.SingleLineCheck(out var th, this, testEnd, Location, TraceFlags.World, new Vector(CollisionRadius, CollisionRadius, CollisionHeight));
                    if (th.Actor != null) effAir = 0.05f;
                }
                float maxAccel = effAir * pawn.AccelRate;
                Acceleration = new Vector(Acceleration.X, Acceleration.Y, 0f);
                float speed2D = UMath.Sqrt(Velocity.Y * Velocity.Y + Velocity.X * Velocity.X);
                if (speed2D < 10f) maxAccel = (10f - speed2D) / deltaTime + maxAccel;
                else if (pawn.GroundSpeed <= speed2D)
                {
                    if (effAir <= 0.05f) maxAccel = 1f;
                    else maxSpeed2D = speed2D;
                }
                if (maxAccel * maxAccel < Acceleration.Z * Acceleration.Z + Acceleration.Y * Acceleration.Y + Acceleration.X * Acceleration.X)
                {
                    var n = Acceleration.SafeNormal();
                    Acceleration = new Vector(maxAccel * n.X, maxAccel * n.Y, maxAccel * n.Z);
                }
            }

            float remainingTime = deltaTime;
            int numBounces = 0;
            bool split = false;
            while (remainingTime > 0f && Iterations < 8)
            {
                Iterations++;
                float timeTick;
                if (remainingTime <= 0.1f) timeTick = remainingTime;
                else { timeTick = remainingTime * 0.5f; if (0.1f <= timeTick) timeTick = 0.1f; }
                OldLocation = Location;
                bJustTeleported = false;
                var oldVel = Velocity;
                remainingTime -= timeTick;
                Velocity = FallVelocity(oldVel, timeTick);

                if (!split && ((0f < oldVel.Z) != (0f < Velocity.Z)))
                {
                    float ao = System.Math.Abs(oldVel.Z), an = System.Math.Abs(Velocity.Z);
                    if (ao <= 5f || an <= 5f) split = false;
                    else
                    {
                        split = true;
                        float part = ao / (an + ao);
                        float t1 = part * timeTick;
                        if (0.015f < t1)
                        {
                            float t2 = (1f - part) * timeTick;
                            if (0.015f < t2)
                            {
                                remainingTime = t2 + remainingTime;
                                Velocity = FallVelocity(oldVel, t1);
                                timeTick = t1;
                            }
                        }
                    }
                }
                else split = false;

                if (maxSpeed2D != 0f)
                {
                    var v2 = new Vector(Velocity.X, Velocity.Y, 0f);
                    if (maxSpeed2D * maxSpeed2D < v2.Y * v2.Y + v2.X * v2.X)
                    {
                        var n = v2.SafeNormal();
                        Velocity = new Vector(n.X * maxSpeed2D, n.Y * maxSpeed2D, Velocity.Z);
                    }
                }

                var zoneVel = Vector.Zero;
                if (!bIsPawn || this is PlayerPawn || Region.Zone.ZoneVelocity.SizeSquared() > 40000f) zoneVel = Region.Zone.ZoneVelocity;
                var adjusted = new Vector((zoneVel.X + Velocity.X) * timeTick, (zoneVel.Y + Velocity.Y) * timeTick, (zoneVel.Z + Velocity.Z) * timeTick);
                XLevel.MoveActor(this, adjusted, Rotation, out var hit);
                if (bDeleteMe) return;
                if (pawn != null && Physics == EPhysics.PHYS_Swimming)
                {
                    remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                    pawn.startSwimming(oldVel, timeTick, remainingTime, Iterations);
                    return;
                }
                if (hit.Time < 1f)
                {
                    if (bBounce)
                    {
                        HitWall(hit.Normal, hit.Actor);
                        if (Physics == EPhysics.PHYS_None) return;
                        if (numBounces < 2) remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                        numBounces++;
                    }
                    else
                    {
                        if (0.7f < hit.Normal.Z)
                        {
                            remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                            if (!bJustTeleported && 0.1f < hit.Time && 0.003f < hit.Time * timeTick)
                            {
                                double inv = 1.0 / ((double)hit.Time * timeTick); // x87: reciprocal kept in a register
                                var d = Location - OldLocation;
                                Velocity = new Vector((float)(d.X * inv), (float)(inv * d.Y), (float)(inv * d.Z));
                            }
                            processLanded(hit.Normal, hit.Actor, remainingTime, Iterations);
                            return;
                        }
                        if (pawn != null) pawn.Mount(new Vector(0f, 0f, 1f), ref hit);
                        processHitWall(hit.Normal, hit.Actor);
                        var oldHitNormal = hit.Normal;
                        var n = hit.Normal;
                        float dot = adjusted.Y * n.Y + n.Z * adjusted.Z + adjusted.X * n.X;
                        var nd = new Vector(n.X * dot, dot * n.Y, dot * n.Z);
                        float k = 1f - hit.Time;
                        var delta = new Vector((adjusted.X - nd.X) * k, k * (adjusted.Y - nd.Y), k * (adjusted.Z - nd.Z));
                        if (0f <= delta.Y * adjusted.Y + delta.Z * adjusted.Z + delta.X * adjusted.X)
                        {
                            XLevel.MoveActor(this, delta, Rotation, out hit);
                            if (hit.Time < 1f)
                            {
                                if (0.7f < hit.Normal.Z) { processLanded(hit.Normal, hit.Actor, remainingTime, Iterations); return; }
                                processHitWall(hit.Normal, hit.Actor);
                                var desired = adjusted.SafeNormal();
                                TwoWallAdjust(desired, ref delta, hit.Normal, oldHitNormal, hit.Time);
                                bool ditch = 0f < oldHitNormal.Z && 0f < hit.Normal.Z && delta.Z == 0f &&
                                             oldHitNormal.Z * hit.Normal.Z + oldHitNormal.Y * hit.Normal.Y + oldHitNormal.X * hit.Normal.X < 0f;
                                XLevel.MoveActor(this, delta, Rotation, out hit);
                                if (ditch || 0.7f < hit.Normal.Z) { processLanded(hit.Normal, hit.Actor, remainingTime, Iterations); return; }
                            }
                        }
                        // OldVelocity.xy becomes the average horizontal velocity of the tick (Z unchanged).
                        float invT = 1f / timeTick;
                        var dl = Location - OldLocation;
                        oldVel = new Vector(dl.X * invT, invT * dl.Y, oldVel.Z);
                    }
                }

                if (!bBounce && !bJustTeleported)
                {
                    var avg = (Location - OldLocation) / timeTick;
                    Velocity = avg - zoneVel;
                    if (Velocity.Z < oldVel.Z || 0f <= oldVel.Z)
                        Velocity = Velocity * 2f - oldVel;
                    float term = Region.Zone.ZoneTerminalVelocity;
                    if (term * term < Velocity.SizeSquared())
                        Velocity = Velocity.SafeNormal() * term;
                }
            }
            Acceleration = oldAccel;
        }

        /// <summary>Velocity update of one falling sub-step (the three branches of physFalling, Engine.dll!0xee700).</summary>
        Vector FallVelocity(Vector oldVel, float t)
        {
            var z = Region.Zone;
            var g = z.ZoneGravity;
            var a = Acceleration;
            if (!z.bWaterZone)
            {
                if (this is Decoration dec && dec.bBobbing)
                {
                    return new Vector((g.X * 0.5f + a.X) * 0.5f * t + oldVel.X, (g.Y * 0.5f + a.Y) * 0.5f * t + oldVel.Y, (g.Z * 0.5f + a.Z) * 0.5f * t + oldVel.Z);
                }
                if (this is PlayerPawn pp && pp.FootRegion.Zone != null && pp.FootRegion.Zone.bWaterZone && oldVel.Z < 0f)
                {
                    float f = 1f - t * pp.FootRegion.Zone.ZoneFluidFriction;
                    var h = new Vector((g.X + a.X) * 0.5f * t, (g.Y + a.Y) * 0.5f * t, (g.Z + a.Z) * 0.5f * t);
                    return new Vector(f * oldVel.X + h.X, f * oldVel.Y + h.Y, f * oldVel.Z + h.Z);
                }
                var s = new Vector((g.X + a.X) * 0.5f, (g.Y + a.Y) * 0.5f, (g.Z + a.Z) * 0.5f);
                var st = new Vector(s.X * t, t * s.Y, t * s.Z);
                return new Vector(st.X + oldVel.X, oldVel.Y + st.Y, oldVel.Z + st.Z);
            }
            else
            {
                float m = Mass; if (m <= 1f) m = 1f;
                float bf = 1f - Buoyancy / m;
                var gb = new Vector(bf * g.X, bf * g.Y, bf * g.Z);
                var s = new Vector((gb.X + a.X) * 0.5f * t, (gb.Y + a.Y) * 0.5f * t, (gb.Z + a.Z) * 0.5f * t);
                float ff = t * z.ZoneFluidFriction;
                ff = 1f - (ff + ff);
                return new Vector(s.X + ff * oldVel.X, s.Y + ff * oldVel.Y, s.Z + ff * oldVel.Z);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // PHYS_Projectile (AActor::physProjectile, Engine.dll!0xf2790)

        public void physProjectile(float deltaTime, int Iterations)
        {
            if (OutsideWorld()) { Destroy(); return; }
            OldLocation = Location;
            bJustTeleported = false;
            float remainingTime = deltaTime;
            int numBounces = 0;
            while (0f < remainingTime && Iterations < 8)
            {
                Iterations++;
                if (Region.Zone.bWaterZone)
                {
                    float f = 1f - remainingTime * Region.Zone.ZoneFluidFriction * 0.2f;
                    Velocity = new Vector(f * Velocity.X, f * Velocity.Y, f * Velocity.Z);
                }
                Velocity = new Vector(remainingTime * Acceleration.X + Velocity.X, remainingTime * Acceleration.Y + Velocity.Y, remainingTime * Acceleration.Z + Velocity.Z);
                float timeTick = remainingTime;
                remainingTime = 0f;
                if (this is Projectile proj && proj.MaxSpeed * proj.MaxSpeed < Velocity.SizeSquared())
                {
                    var n = Velocity.SafeNormal();
                    Velocity = new Vector(proj.MaxSpeed * n.X, proj.MaxSpeed * n.Y, proj.MaxSpeed * n.Z);
                }
                // Note: the HP1 build moves by Velocity * the full deltaTime each pass (decompile uses param_1).
                var adj = new Vector(deltaTime * Velocity.X, deltaTime * Velocity.Y, deltaTime * Velocity.Z);
                XLevel.MoveActor(this, adj, Rotation, out var hit);
                if (hit.Time < 1f && !bDeleteMe && !bJustTeleported)
                {
                    HitWall(hit.Normal, hit.Actor);
                    if (bBounce)
                    {
                        if (numBounces < 2) remainingTime = (1f - hit.Time) * timeTick;
                        numBounces++;
                        if (Physics == EPhysics.PHYS_Falling) physFalling(remainingTime, Iterations);
                    }
                }
            }
            if (!bBounce && !bJustTeleported)
            {
                float inv = 1f / deltaTime;
                Velocity = new Vector(inv * (Location.X - OldLocation.X), (Location.Y - OldLocation.Y) * inv, (Location.Z - OldLocation.Z) * inv);
            }
        }
    }
}
