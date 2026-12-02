using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Harry taking damage, dying and boss encounters (M4.1: Peeves' throws and bumps in Lev_Tut3b, the Malfoy duel):
    /// HPBase.baseHarry.TakeDamage / HarryIsDead / KillHarry / state stateDead and Start/StopBossEncounter.
    /// </summary>
    public partial class baseHarry
    {
        /// <summary>The Custom event a dead Harry sends to load the selected save slot (baseConsole.LoadSelectedSlot).</summary>
        public const string LoadSelectedSlotEvent = "LoadSelectedSlot";

        /// <summary>
        /// HPBase.baseHarry.TakeDamage: with health left, lose Damage (not below 0), tell the boss, and die at 0.
        /// </summary>
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
            => BaseHarryTakeDamage(Damage, instigatedBy, hitlocation, momentum, damageType);

        /// <summary>baseHarry's own TakeDamage body, for <c>Super(BaseHarry).TakeDamage</c> calls from subclasses (BroomHarry).</summary>
        public void BaseHarryTakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (lifePotions > 0f)
            {
                this.ClientMessage("baseHarry: argghhh I'm HIT!!!!  " + Damage);
                bool bHarryKilled = false;
                lifePotions = UMath.FMax(0f, lifePotions - Damage);
                if (lifePotions <= 0.0f) bHarryKilled = true;
                if (BossTarget != null) BossTarget.HarryWasHurt(bHarryKilled);
                if (bHarryKilled) KillHarry(true);
            }
            else this.ClientMessage("baseHarry: argghhh I'm HIT!!!! (no damage) " + Damage);
        }

        /// <summary>HPBase.baseHarry.HarryIsDead.</summary>
        public virtual bool HarryIsDead() => lifePotions <= 0f;

        /// <summary>
        /// HPBase.baseHarry.KillHarry: a boss encounter ends; a boss with a victory event sends it instead of killing
        /// Harry; otherwise stateDead (bAllowHarryToDie = immediate).
        /// </summary>
        public virtual void KillHarry(bool bImmediateDeath)
        {
            this.ClientMessage("argghhh I'm Dead!!!!");
            if (BossTarget is baseBoss) StopBossEncounter();
            if (BossTarget is baseBoss b && !b.TrigEventWhenVictor.IsNone) b.SendVictoriousTrigger();
            else
            {
                bAllowHarryToDie = bImmediateDeath;
                GotoState("stateDead");
            }
        }

        /// <summary>
        /// HPBase.baseHarry.StartBossEncounter: Harry's lock-on/strafe/fixed-facing/stationary/cast flags for the fight,
        /// a forced spell (Flipendo → spellFastFlip, fast casting), the boss camera state and offset.
        /// </summary>
        public virtual void StartBossEncounter(baseBoss boss, bool in_bHarryShouldLockOntoBoss, bool in_bReverseInput, bool in_bKeepHarryFixed,
            bool in_bCanCast, Vector in_vFixedFaceDirection, ESpellType ForceSpellType, bool in_bExtendedTargetting)
        {
            BossTarget = boss;
            bLockedOnTarget = in_bHarryShouldLockOntoBoss;
            if (in_vFixedFaceDirection.X != 0f || in_vFixedFaceDirection.Y != 0f || in_vFixedFaceDirection.Z != 0f)
            {
                bFixedFaceDirection = true;
                vFixedFaceDirection = Normal(in_vFixedFaceDirection);
            }
            bStrafe = (byte)(in_bHarryShouldLockOntoBoss ? 1 : 0);
            if (in_bReverseInput)
            {
                bReverseInput = true;
                bConstrainYaw = true;
            }
            if (in_bKeepHarryFixed) bKeepStationary = true;
            bCanCast = in_bCanCast;
            bTargettingError = false;
            var wand = Weapon as baseWand;
            if (ForceSpellType != ESpellType.SPELL_None && wand != null)
            {
                wand.ChooseSpell(ForceSpellType);
                wand.bAutoSelectSpell = false;
                if (ForceSpellType == ESpellType.SPELL_Flipendo)
                {
                    wand.SelectSpell(typeof(spellFastFlip));
                    bCastFastSpells = true;
                }
            }
            bExtendedTargetting = in_bExtendedTargetting;
            if (bStrafe == 0 && Cam != null) Cam.bUseStrafing = false;
            if (boss != null && Cam != null)
            {
                Cam.GotoState(boss.GetCamState());
                Cam.CameraOffset = boss.GetCameraOffset();
            }
        }

        /// <summary>HPBase.baseHarry.StopBossEncounter: standard camera, every fight flag back, the wand chooses spells again.</summary>
        public virtual void StopBossEncounter()
        {
            Cam?.GotoState("StandardState");
            BossTarget = null;
            bLockedOnTarget = false;
            bFixedFaceDirection = false;
            bStrafe = 0;
            bKeepStationary = false;
            bReverseInput = false;
            bConstrainYaw = false;
            this.ClientMessage("baseHarry.StopBossEncounter()");
            if (Weapon is baseWand wand)
            {
                wand.ChooseSpell(ESpellType.SPELL_None);
                wand.bAutoSelectSpell = true;
            }
            bCanCast = true;
            bCastFastSpells = false;
            bTargettingError = true;
            bExtendedTargetting = false;
        }

        /// <summary>state HPBase.baseHarry.stateDead (ignores Tick, AltFire, Fire).</summary>
        public partial class stateDead
        {
            /// <summary>HPBase.baseHarry.stateDead.BeginState: stop, 'faint' (0.65 for a slow death).</summary>
            public override void BeginState(Actor a)
            {
                var self = (baseHarry)a;
                float fAnimRate = 1.0f;
                if (self.bClubDeath) fAnimRate = 1f;
                if (self.bSlowDeath) fAnimRate = 0.65f;
                var v = self.Velocity; v.X = 0f; v.Y = 0f; self.Velocity = v;
                self.Acceleration = Vector.Zero;
                self.PlayAnim("faint", fAnimRate);
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.baseHarry.stateDead code: the camera (cut state, nothing to follow except against Quirrell) watches
            /// the faint; then every 0.5 s (2 s slow) a dead Harry loads the selected save slot — a Custom
            /// "LoadSelectedSlot" event to the presentation (the menu book and slots are presentation, as for saving).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0:
                        if (!(self.BossTarget != null && self.BossTarget.IsA("BossQuirrel")) && self.Cam != null)
                        {
                            self.Cam.PositionActor = null;
                            self.Cam.DirectionActor = null;
                        }
                        self.Cam?.GotoState("CutState");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.Sleep(self.bSlowDeath ? 2.0f : 0.5f);
                        return 2;
                    case 2:
                        if (self.bAllowHarryToDie) self.XLevel.Emit(new SimEvent(SimEventKind.Custom, self, LoadSelectedSlotEvent));
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>HPBase.baseBoss pieces used by the encounters.</summary>
    public partial class baseBoss
    {
        /// <summary>HPBase.baseBoss.SendVictoriousTrigger: the boss won (Harry would have died).</summary>
        public virtual void SendVictoriousTrigger()
        {
            if (!TrigEventWhenVictor.IsNone)
            {
                TriggerEvent(TrigEventWhenVictor, this, this);
                PlayerHarry?.ClientMessage("TrigEventWhenVictor:" + TrigEventWhenVictor.Text);
            }
        }

        /// <summary>HPBase.baseBoss.SendDefeatedTrigger: Harry won.</summary>
        public virtual void SendDefeatedTrigger()
        {
            if (!TrigEventWhenDefeated.IsNone)
            {
                TriggerEvent(TrigEventWhenDefeated, this, this);
                PlayerHarry?.ClientMessage("TrigEventWhenDefeated");
            }
        }

        /// <summary>HPBase.baseBoss.GetCameraOffset: none.</summary>
        public virtual Vector GetCameraOffset() => Vector.Zero;

        /// <summary>HPBase.baseBoss.GetCamState: CamStateName.</summary>
        public virtual Name GetCamState() => CamStateName;
    }

    /// <summary>
    /// Hand port of HPBase.BossEncounterTrigger (work/hp1/src/HPBase/BossEncounterTrigger.uc): touched by Harry or
    /// triggered, it starts the encounter with the boss tagged Event (once) on the first baseHarry.
    /// </summary>
    public partial class BossEncounterTrigger
    {
        /// <summary>
        /// HPBase.BossEncounterTrigger.Trigger: (once) start the encounter, Engine.Trigger.Touch(Other), then trigger every
        /// boss tagged Event directly.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!bDisabled)
            {
                ProcessTrigger();
                base.Global_Touch(Other);
                // AllActors(class, var, Event) with Event None matches every boss (AActor::execAllActors tests the tag
                // only when one is given): an encounter trigger without an Event triggers every baseBoss.
                foreach (var boss in AllActors<baseBoss>(Event)) boss.Trigger(null, null);
            }
        }

        /// <summary>HPBase.BossEncounterTrigger.Touch: Harry only; Engine.Trigger.Touch, then the encounter.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!(Other is baseHarry)) return;
            if (!bDisabled)
            {
                base.Global_Touch(Other);
                ProcessTrigger();
            }
        }

        /// <summary>
        /// HPBase.BossEncounterTrigger.ProcessTrigger: disabled from now on; the first boss tagged Event (or none with
        /// bDontNeedABoss) fights the first baseHarry with this trigger's settings (fixed facing = its rotation).
        /// Not the original (co-op): only the first baseHarry (player 1) gets the encounter, as in the original's loop.
        /// </summary>
        public virtual void ProcessTrigger()
        {
            bDisabled = true;
            Vector vFixedFaceDirection = bFixedFaceDirection ? ToVector(Rotation) : Vector.Zero;
            baseBoss boss = null;
            // The first boss tagged Event — with Event None the first baseBoss of the level (execAllActors ignores a None
            // tag): Lev5_fluffy's BossEncounterTrigger0 has no Event and so starts the encounter with fluffy0 (Harry's
            // BossTarget; its boss-camera speed-up decides CutScene3's camera moves, f_all_asleep).
            foreach (var b in AllActors<baseBoss>(Event)) { boss = b; break; }
            if (boss != null || bDontNeedABoss)
            {
                foreach (var h in AllActors<baseHarry>())
                {
                    h.StartBossEncounter(boss, bHarryShouldLockOntoBoss, bReverseInput, bKeepHarryFixed, bCanCast, vFixedFaceDirection, ForceSpellType, bExtendedTargetting);
                    break;
                }
            }
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// HarryPotter.Harry.TakeDamage: while alive, falling into a pit (ZonePain/pit) hides Harry (hit_InstantPitDeath),
        /// anything else plays a hurt sound (Rand over the 15) and the knock-back (state hit); then baseHarry's damage.
        /// </summary>
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (!HarryIsDead())
            {
                if (damageType == "ZonePain" || damageType == "pit")
                {
                    PlaySound(ObjRef.None); // the emote choice is commented out in the original: a None sound
                    GotoState("hit_InstantPitDeath");
                    bHidden = true;
                }
                else
                {
                    PlaySound(HurtSound[Rand(NUM_HURT_SOUNDS)]);
                    GotoState("hit");
                }
            }
            base.Global_TakeDamage(Damage, instigatedBy, hitlocation, momentum, damageType);
        }

        /// <summary>state HarryPotter.Harry.hit (ignores DoJump, Bump): the knock-back.</summary>
        public partial class Hit
        {
            /// <summary>HarryPotter.Harry.hit.Landed: global Landed, the landing sound, stop.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Harry)a;
                self.ClientMessage("landed: jump dist = " + VSize(self.Location - self.MountDelta) + "   tia=" + self.fTimeInAir);
                self.Global_Landed(HitNormal);
                self.PlayLandedSound();
                self.Velocity *= 0f;
            }

            /// <summary>HarryPotter.Harry.hit.EndState: nothing.</summary>
            public override void EndState(Actor self) { }

            /// <summary>HarryPotter.Harry.hit.AnimEnd: back to walking.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (Harry)a;
                self.bPressedJump = false;
                self.GotoState("PlayerWalking");
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.Harry.hit code: no AnimEnd yet; the reticle and a carried actor go; 'knockback2' with root motion
            /// (unless already playing); AnimEnd on.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                if (pc != 0) return Stop;
                self.Disable("AnimEnd");
                self.DebugState();
                self.bThrow = false;
                if (self.rectarget != null && !self.rectarget.bDeleteMe) self.rectarget.Destroy();
                if (self.CarryingActor != null) self.DropCarryingActor();
                if (self.AnimSequence != "knockback2") self.PlayAnim("knockback2", 1f, -1f, EAnimType.AT_Replace, "move");
                self.Enable("AnimEnd");
                return Stop;
            }
        }

        /// <summary>state HarryPotter.Harry.hit_InstantPitDeath: hidden, no reticle, carried actor dropped.</summary>
        public partial class hit_InstantPitDeath
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.hit_InstantPitDeath code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                if (pc != 0) return Stop;
                self.Disable("AnimEnd");
                self.DebugState();
                self.bThrow = false;
                if (self.rectarget != null && !self.rectarget.bDeleteMe) self.rectarget.Destroy();
                if (self.CarryingActor != null) self.DropCarryingActor();
                self.bHidden = true;
                return Stop;
            }
        }
    }
}
