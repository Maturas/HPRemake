using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Spongify — hgame.spellSpongify, the pads it wakes (hgame.SpongifyPad: hidden until hit, raised and turned towards
// its launch direction for fTimeEnabled seconds, then lowered again) and harry's bounce (PlayerWalking.Landed notes an
// enabled pad he lands on, PlayerTick jumps and lets the pad set his velocity: towards its Event's target in
// fTimeToHitTarget seconds, or along PadDir × PadSpeed). Ch4Spongify goldens: H2.7.md.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.spellSpongify: flies (slightly upward start direction), seeks.</summary>
    public partial class spellSpongify
    {
        /// <summary>hgame.spellSpongify.PostBeginPlay: baseSpell's, then CurrentDir tilted up by 0.25.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            CurrentDir = Normal(Rotation.Vector() + new Vector(0f, 0f, 0.25f));
        }

        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellSpongify(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellSpongify)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.Acceleration = self.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellSpongify)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.SpongifyTarget: a marker without collision.</summary>
    public partial class SpongifyTarget
    {
        public override void Global_PreBeginPlay() => SetCollision(false, false, false);
    }

    /// <summary>Hand port of hgame.SpongifyPad.</summary>
    public partial class SpongifyPad
    {
        static SpongifyPad _default;
        static SpongifyPad Default => _default ??= new SpongifyPad();

        public virtual float ConvertDegToRot(float fDeg) => fDeg / 360f * 65536f;

        /// <summary>hgame.SpongifyPad.PreBeginPlay: (the original calls Super.PostBeginPlay here), SetCollision with no
        /// arguments — a no-op: Engine.dll AActor::execSetCollision (!0x10418510) defaults each omitted flag to the actor's
        /// current one (P_GET_UBOOL_OPTX), so the pad keeps colliding (bCollideActors, not blocking) and the spell cursor
        /// can trace it —; the first actor tagged Event is the target: the launch velocity to reach it in
        /// fTimeToHitTarget sets PadSpeed/PadDir; the start position is kept.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            SetCollision(bCollideActors, bBlockActors, bBlockPlayers);
            if (!Event.IsNone)
            {
                Target = null;
                foreach (var a in AllActors<Actor>())
                    if (a.Tag == Event) { Target = a; break; }
            }
            if (Target != null)
            {
                var vel = ComputeTrajectoryByTime(Location, Target.Location, fTimeToHitTarget);
                PadSpeed = vel.Size();
                PadDir = Normal(vel);
            }
            vStartPosition = Location;
        }

        public virtual Vector ProjectFuturePosition(float AtTime) =>
            Location + PadDir * PadSpeed * AtTime + (Region.Zone?.ZoneGravity ?? Vector.Zero) * AtTime;

        public override void Global_Destroyed()
        {
            TurnOffSpecialFX();
            base.Global_Destroyed();
        }

        public virtual bool IsEnabled() => !IsInState("stateDisabled");

        /// <summary>hgame.SpongifyPad.TurnOnSpecialFX: the rug sheet (turned a quarter) and the sparkles sized to the box.</summary>
        public virtual void TurnOnSpecialFX()
        {
            if (fxSheet == null)
            {
                fxSheet = Spawn(typeof(SpongifySheet), this, default, Location) as SpongifySheet;
                if (fxSheet != null)
                {
                    fxSheet.DesiredRotation = new Rotator(0, 0, 0);
                    fxSheet.DesiredRotation.Yaw += 16383;
                    fxSheet.SetRotation(fxSheet.DesiredRotation);
                }
            }
            if (fxSparkles == null)
            {
                var hwd = CollideType == ECollideType.CT_AlignedCylinder || CollideType == ECollideType.CT_OrientedCylinder || CollisionWidth == 0f
                    ? new Vector(CollisionRadius, CollisionRadius, CollisionHeight)
                    : new Vector(CollisionRadius, CollisionWidth, CollisionHeight);
                var r = Rot(hwd, Rotation);
                fxSparkles = Spawn(fxSparklesClass, this, default, Location) as Engine.ParticleFX;
                if (fxSparkles != null)
                {
                    fxSparkles.SourceDepth.Base = r.X * 2.0f;
                    fxSparkles.SourceWidth.Base = r.Y * 2.0f;
                    fxSparkles.SourceHeight.Base = r.Z * 1.0f;
                }
            }
        }

        public virtual void TurnOffSpecialFX()
        {
            if (fxSparkles != null) { fxSparkles.Shutdown(); fxSparkles = null; }
            if (fxSheet != null) { fxSheet.Destroy(); fxSheet = null; }
        }

        /// <summary>hgame.SpongifyPad.UpdateSpecialFX: the sheet and sparkles follow the pad; a bounce swells the sheet
        /// back down at 4 per second. (Accessed None in the original when the effects are gone.)</summary>
        public virtual void UpdateSpecialFX(float fTimeDelta)
        {
            fxSparkles?.SetRotation(Rotation);
            fxSparkles?.SetLocation(Location);
            if (fxSheet == null) return;
            fxSheet.DesiredRotation = Rotation;
            fxSheet.DesiredRotation.Yaw += 16383;
            fxSheet.SetRotation(fxSheet.DesiredRotation);
            fxSheet.SetLocation(Location);
            if (bBouncing)
            {
                float d = SheetDefaultDrawScale;
                if (fxSheet.DrawScale > d) fxSheet.DrawScale -= 4f * fTimeDelta;
                else { fxSheet.DrawScale = d; bBouncing = false; }
            }
        }

        static float? _sheetDefaultDrawScale;
        static float SheetDefaultDrawScale => _sheetDefaultDrawScale ??= new SpongifySheet().DrawScale;

        /// <summary>hgame.SpongifyPad.OnBounce: Harry is thrown towards the target (or along PadDir × PadSpeed), the sheet
        /// swells, the bounce sound.</summary>
        public virtual void OnBounce(Actor Other)
        {
            if (!(Other is harry)) return;
            Other.Velocity = Target != null ? ComputeTrajectoryByTime(Location, Target.Location, fTimeToHitTarget) : PadDir * PadSpeed;
            if (fxSheet != null) fxSheet.DrawScale = SheetDefaultDrawScale * 2f;
            bBouncing = true;
            PlaySound("HPSounds.Magic_sfx.SPN_bounce_on", SoundSlot.None);
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("stateDisabled");

        /// <summary>state stateWaitForEvent (auto): disabled at once unless bEnableOnEvent.</summary>
        public partial class stateWaitForEvent
        {
            public override void BeginState(Actor a)
            {
                if (!((SpongifyPad)a).bEnableOnEvent) a.GotoState("stateDisabled");
            }
        }

        /// <summary>state stateDisabled: hidden, flat, Spongify wakes it.</summary>
        public partial class stateDisabled
        {
            public override void BeginState(Actor a)
            {
                var self = (SpongifyPad)a;
                self.eVulnerableToSpell = ESpellType.SPELL_Spongify;
                self.bHidden = true;
                self.DesiredRotation = Default.Rotation;
                self.SetRotation(self.DesiredRotation);
                self.TurnOffSpecialFX();
            }

            public override bool HandleSpellSpongify(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                self.GotoState("stateGoingToEnabled");
                return true;
            }
        }

        /// <summary>state stateGoingToEnabled: the effects on, the pad turns (PHYS_Rotating) to its launch yaw and rises
        /// fRaiseAmount; enabled once the rotation stops and the sheet is up.</summary>
        public partial class stateGoingToEnabled
        {
            public override void BeginState(Actor a)
            {
                var self = (SpongifyPad)a;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.TurnOnSpecialFX();
                var rNew = self.PadDir.Rotation();
                self.DesiredRotation.Yaw = rNew.Yaw;
                self.rLast = self.DesiredRotation;
                self.PlaySound("HPSounds.Magic_sfx.SPN_activate", SoundSlot.None);
                self.SetLocation(self.vStartPosition + new Vector(0f, 0f, self.fRaiseAmount));
                self.fxSheet?.SetLocation(self.Location);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (SpongifyPad)a;
                self.UpdateSpecialFX(fTimeDelta);
                if (self.rLast == self.Rotation && self.fxSheet != null && self.fxSheet.Location.Z == self.vStartPosition.Z + self.fRaiseAmount)
                    self.GotoState("stateEnabled");
                self.rLast = self.Rotation;
            }
        }

        /// <summary>state stateEnabled: after the class default fTimeEnabled seconds it lowers (the instance's
        /// fTimeEnabled is the clock).</summary>
        public partial class stateEnabled
        {
            public override void BeginState(Actor a) => ((SpongifyPad)a).fTimeEnabled = 0f;

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (SpongifyPad)a;
                self.fTimeEnabled += fTimeDelta;
                self.UpdateSpecialFX(fTimeDelta);
                if (self.fTimeEnabled > Default.fTimeEnabled) self.GotoState("stateGoingToDisabled");
            }
        }

        public partial class stateGoingToDisabled
        {
            public override void BeginState(Actor a)
            {
                var self = (SpongifyPad)a;
                self.DesiredRotation = new Rotator(0, 0, 0);
                self.SetLocation(self.vStartPosition);
                self.fxSheet?.SetLocation(self.Location);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (SpongifyPad)a;
                self.UpdateSpecialFX(fTimeDelta);
                if (self.rLast == self.Rotation) self.GotoState("stateDisabled");
                self.rLast = self.Rotation;
            }
        }
    }

    public partial class SpongifySheet
    {
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.LoopAnim(a.AnimSequence); return Stop; }
        }
    }

    public partial class harry
    {
        /// <summary>hgame.harry.CreateSpongifyEffects: returns at once in the shipped script (the foot effects below the
        /// return are dead code).</summary>
        public virtual void CreateSpongifyEffects() { }

        /// <summary>hgame.harry.StopSpongifyEffects: SpongifyFX are never created (above), so this only reads None.</summary>
        public virtual void StopSpongifyEffects() { }
    }

    public partial class SpellCursor
    {
        /// <summary>hgame.SpellCursor.SetLOSDistance: 0 restores the class default.</summary>
        public virtual void SetLOSDistance(float fNewDistance)
        {
            if (fNewDistance == 0f) fNewDistance = new SpellCursor().fLOS_Distance;
            fLOS_Distance = fNewDistance;
        }
    }
}
