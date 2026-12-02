using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Pawn death (M4.0 carry-over "the 0.3 s dying state when falling out of the world"; found by the M3 replays —
    /// Lev_Tut1's Tut1McGonagall4 — and the M4.0 map smoke traces, e.g. Lev2_HogFront_3's H2Crabbe1 in state Dying at
    /// frame 2): FellOutOfWorld → Died → state Dying, whose 0.3 s timer hides the pawn and destroys it (a player pawn is
    /// hidden instead: HidePlayer). Not modelled: the GameInfo side of Died (mutator PreventDeath — the stock mutator never
    /// prevents —, GameInfo.Killed scoring, DiscardInventory: HP.Sim has no GameInfo and no inventory), carcasses
    /// (Pawn.SpawnCarcass returns None), net roles. PlayerPawn's own Died/Dying (restart) are not ported: player pawns use
    /// Pawn's.
    /// </summary>
    public partial class Pawn
    {
        public void Died(Pawn Killer, Name damageType, Vector HitLocation) => PS.Died(this, Killer, damageType, HitLocation);

        /// <summary>Engine.Pawn.FellOutOfWorld: Health −1, no physics, no weapon, Died(None, 'Fell', Location).</summary>
        public override void Global_FellOutOfWorld()
        {
            Health = -1;
            SetPhysics(EPhysics.PHYS_None);
            Weapon = null;
            Died(null, "Fell", Location);
        }

        /// <summary>
        /// Engine.Pawn.Died: (already destroyed → nothing) Health = min(0, Health); every pawn of Level.PawnList is told
        /// (Killed); the pawn's Event is triggered; Velocity.Z × 1.3; PlayDying; state Dying.
        /// </summary>
        public virtual void Global_Died(Pawn Killer, Name damageType, Vector HitLocation)
        {
            if (bDeleteMe) return;
            Health = Math.Min(0, Health);
            foreach (var other in XLevel.PawnList()) other.Killed(Killer, this, damageType);
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, Killer);
            Velocity.Z *= 1.3f;
            if (Gibbed(damageType))
            {
                SpawnGibbedCarcass();
                if (bIsPlayer) HidePlayer();
                else Destroy();
            }
            PlayDying(damageType, HitLocation);
            GotoState("Dying");
        }

        /// <summary>Engine.Pawn.Killed: forget a dead enemy.</summary>
        public virtual void Killed(Pawn Killer, Pawn Other, Name damageType) { if (Enemy == Other) Enemy = null; }

        /// <summary>Engine.Pawn.Gibbed: false.</summary>
        public virtual bool Gibbed(Name damageType) => false;
        /// <summary>Engine.Pawn.SpawnGibbedCarcass: empty.</summary>
        public virtual void SpawnGibbedCarcass() { }
        /// <summary>Engine.Pawn.SpawnCarcass: "should never call base spawncarcass", None.</summary>
        public virtual Actor SpawnCarcass() => null;
        /// <summary>Engine.Pawn.HidePlayer: no collision, TweenToFighter(0.01), hidden.</summary>
        public virtual void HidePlayer()
        {
            SetCollision(false, false, false);
            TweenToFighter(0.01f);
            bHidden = true;
        }

        /// <summary>
        /// Engine.Pawn.PlayDying: by vertical speed, damage type and where the hit was (HitLoc relative to the pawn) one of
        /// the death animation hooks (empty in Pawn; no HP1 class overrides them).
        /// </summary>
        public virtual void PlayDying(Name DamageType, Vector HitLoc)
        {
            if (Velocity.Z > 250f) { PlayBigDeath(DamageType); return; }
            if (DamageType == "Decapitated") { PlayHeadDeath(DamageType); return; }
            var c = Coords.FromRotation(Rotation);
            Vector X = c.XAxis, Y = c.YAxis;
            X.Z = 0f;
            Vector HitVec = (HitLoc - Location).SafeNormal();
            Vector HitVec2D = HitVec;
            HitVec2D.Z = 0f;
            float dotp = Vector.Dot(HitVec2D, X);
            if (HitLoc.Z - Location.Z > 0.5f * CollisionHeight)
            {
                if (dotp > 0f) PlayHeadDeath(DamageType);
                else PlayGutDeath(DamageType);
                return;
            }
            if (dotp > 0.71f) PlayGutDeath(DamageType);
            else
            {
                dotp = Vector.Dot(HitVec, Y);
                if (dotp > 0f) PlayLeftDeath(DamageType);
                else PlayRightDeath(DamageType);
            }
        }

        public virtual void PlayBigDeath(Name DamageType) { }
        public virtual void PlayHeadDeath(Name DamageType) { }
        public virtual void PlayGutDeath(Name DamageType) { }
        public virtual void PlayLeftDeath(Name DamageType) { }
        public virtual void PlayRightDeath(Name DamageType) { }

        /// <summary>
        /// state Engine.Pawn.Dying: ignores SeePlayer, EnemyNotVisible, HearNoise, KilledBy, Trigger, Bump, HitWall,
        /// HeadZoneChange, FootZoneChange, ZoneChange, Falling, WarnTarget, Died, LongFall, PainTimer (those HP.Sim
        /// dispatches); BeginState sets a 0.3 s timer; Timer hides the pawn, spawns its carcass and destroys it (a player
        /// pawn: HidePlayer); landing stops its physics; damage only pushes it.
        /// </summary>
        [State]
        public class Dying : PawnState
        {
            public override void KilledBy(Actor self, Pawn EventInstigator) { }
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) { }
            public override void Bump(Actor self, Actor Other) { }
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }
            public override void HeadZoneChange(Pawn self, ZoneInfo newHeadZone) { }
            public override void FootZoneChange(Pawn self, ZoneInfo newFootZone) { }
            public override void ZoneChange(Actor self, ZoneInfo NewZone) { }
            public override void Falling(Actor self) { }
            public override void Died(Pawn self, Pawn Killer, Name damageType, Vector HitLocation) { }
            public override void PainTimer(Pawn self) { }

            /// <summary>Engine.Pawn.Dying.TakeDamage.</summary>
            public override void TakeDamage(Actor a, int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
            {
                var self = (Pawn)a;
                if (self.bDeleteMe) return;
                self.Health = self.Health - Damage;
                momentum = momentum * (1f / self.Mass);
                self.Velocity = self.Velocity + momentum;   // AddVelocity
                if (!self.bHidden && self.Gibbed(damageType))
                {
                    self.bHidden = true;
                    self.SpawnGibbedCarcass();
                    if (self.bIsPlayer) self.HidePlayer();
                    else self.Destroy();
                }
            }

            /// <summary>Engine.Pawn.Dying.Timer.</summary>
            public override void Timer(Actor a)
            {
                var self = (Pawn)a;
                if (!self.bHidden)
                {
                    self.bHidden = true;
                    self.SpawnCarcass();
                    if (self.bIsPlayer) self.HidePlayer();
                    else self.Destroy();
                }
            }

            /// <summary>Engine.Pawn.Dying.Landed.</summary>
            public override void Landed(Actor self, Vector HitNormal) => self.SetPhysics(EPhysics.PHYS_None);

            /// <summary>Engine.Pawn.Dying.BeginState: SetTimer(0.3, false).</summary>
            public override void BeginState(Actor self) => self.SetTimer(0.3f, false);
        }
    }
}
