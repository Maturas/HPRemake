using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// Hand ports of the HGame hero pawn chain (HPPawn → HPCharacter → HPHeroPawn → harry/Ron/Hermione,
    /// work/hp3/src/HGame/*.uc) — H3.2: the start-up, tick and landing links so the KWPawn movement code runs.
    /// Not ported here (later chunks): casting and spell aiming (H3.3), Spongify pads, enemies, companion spell
    /// triggers, the prop wand and animation set-up, damage.
    /// </summary>
    public partial class HPPawn
    {
        /// <summary>HGame.HPPawn.PostBeginPlay: Super; with bEmbedCompanionCastTarget (Peeves, charmed skeletons) a
        /// CompanionSpellTrigger trailing the pawn takes its vulnerability (the heroes' combined cast; hp3content3).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (bEmbedCompanionCastTarget) EmbedCompanionCastTarget(vulnerableToClass);
        }

        /// <summary>HPPawn.PostBeginPlay's embedded companion target: a CompanionSpellTrigger owned by the pawn, trailing
        /// it, vulnerable to <paramref name="vulnerability"/>; the pawn itself no longer is.</summary>
        public void EmbedCompanionCastTarget(System.Type vulnerability)
        {
            aCompanionSpellTrigger = Spawn(typeof(CompanionSpellTrigger), this) as CompanionSpellTrigger;
            if (aCompanionSpellTrigger != null)
            {
                aCompanionSpellTrigger.SetPhysics(EPhysics.PHYS_Trailer);
                aCompanionSpellTrigger.vulnerableToClass = vulnerability;
            }
            vulnerableToClass = null;
        }

        /// <summary>HGame.HPPawn.AllowEndPossess: true (hp3content11; the controlled creatures override it).</summary>
        public virtual bool Global_AllowEndPossess(bool bUserIsTryingToEnd) => true;

        /// <summary>HGame.HPPawn.Landed: Super; AirControl back to the class default.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            AirControl = DefaultFloat("AirControl", AirControl);
        }
    }

    public partial class HPCharacter
    {
        /// <summary>HGame.HPCharacter.PostBeginPlay: Super; SetWalking(false). Not ported: the movement-animation
        /// fallbacks (HasAnim). The prop wand (H3.4) and SetupCastingAnimation (H3.9 T8) are.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetWalking(false);
            // H3.4: the prop wand (NPCs such as Lupin hold a decoration wand at BoneToAddPropWandTo).
            if (!BoneToAddPropWandTo.IsNone)
            {
                PropWand = Spawn(typeof(HPDecorationNotSolid), this);
                if (PropWand != null)
                {
                    AttachToBone(PropWand, BoneToAddPropWandTo);
                    PropWand.Mesh = "HPCharacters.HarrysWand";   // LinkMesh(SkeletalMesh'HPCharacters.HarrysWand')
                    PropWand.DrawType = EDrawType.DT_Mesh;
                }
            }
            // Not the original (labelled): the wand from RequiredEquipment[0] comes through the inventory
            // (KWPawn.AddDefaultInventory → HPCharacter.PostPersistentDataRestored: Weapon = Wand, AttachToPawn); the
            // simulation has no persistent-data pass, so the hero's wand is created here.
            if (RequiredEquipment != null && RequiredEquipment.Count >= 1 && this is HPHeroPawn) EnsureWand();
            SetupCastingAnimation();   // H3.9 T8: the cast channels at alpha 0 (CastChannels.cs)
        }

        /// <summary>HGame.HPCharacter.Tick: Super (KWPawn.Tick); a held fire casts when CanCastAim (spells: the
        /// generated stubs, H3.3); a Spongify pad hit bounces (not ported); the generic fight radius check of current
        /// enemies (stub).</summary>
        public override void Global_Tick(float Delta)
        {
            base.Global_Tick(Delta);
            if (Controller is KWHeroController kc && kc.bFire != 0 && CanCastAim()) Fire();
            TickSpongify();   // FB1126 T23 (Spongify.cs)
            if (!bDontUseGenericFightRadiusCheck && CurrentEnemies.Count > 0) TickCurrentEnemies(Delta);
        }

        /// <summary>HGame.HPCharacter.PlayLanded (event): landing grunts, sounds and effects unless inactive
        /// (presentation, not ported); LandAnims[1] on channel 1 (N10); the controller's jump-apex notification is armed again.</summary>
        public override void Global_PlayLanded(float impactVel)
        {
            // H3.8: the landing grunt (main player) and the landing sound by surface; CreateLandedFX: not ported.
            if (!IsInState("StateInactive"))
            {
                if (bIsMainPlayer) DeliverRandomDialog(LandGrunts_String, true);
                PlayLandingSound();
            }
            Ue2PlayAnimChannel1(LandAnims[1], fLandingAnimRate, false);
            if (Controller != null) Controller.bNotifyApex = true;   // None: "Accessed None" in the script, no effect
        }

        /// <summary>HGame.HPCharacter.Landed: Super; a touched enabled SpongifyPad is remembered (Spongify: H3.5).</summary>
        public override void Global_Landed(Vector N)
        {
            base.Global_Landed(N);
            LandedSpongify();   // FB1126 T23
        }
    }

    public partial class HPHeroPawn
    {
        // HGame.HPHeroPawn.TakeDamage: fully ported in HeroDamage.cs (it keeps FB1126 T29's HUD trigger, FadeHudItem(0)).

        public partial class StateIdleInactive
        {
            /// <summary>HPHeroPawn.StateIdleInactive (a hero placed waiting for a controller): no casting or jumping;
            /// Tick = Super(KWPawn).Tick, and a controller ends the state; PossessedBy leaves the state first.</summary>
            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;
            public override bool DoJump(KWPawn self, bool bUpdating) => false;
            public override bool AllowFire(KWPawn self) => false;
            public override bool AllowAltFire(KWPawn self) => false;
            public override bool ShowLoading(HPHeroPawn self) => true;

            public override void Tick(Actor a, float dt)
            {
                var self = (HPHeroPawn)a;
                self.KWPawnTick(dt);
                if (self.Controller != null) self.GotoState(Name.None);
            }

            public override void PossessedBy(KWPawn self, Controller C)
            {
                self.GotoState(Name.None);
                self.PossessedBy(C);   // Super.PossessedBy: the state is gone, so the global body runs
            }
        }

        public partial class StateStayInactive
        {
            /// <summary>HPHeroPawn.StateStayInactive (extends StateIdleInactive): no collision while in it; no tick;
            /// PossessedBy → StateIdleInactive's (leave the state, then the global body). Logging not ported.</summary>
            public override void BeginState(Actor a) { a.SetCollision(false, false, false); }

            public override void EndState(Actor a)
            {
                var def = (Actor)System.Activator.CreateInstance(a.GetType());
                a.SetCollision(def.bCollideActors, def.bBlockActors, def.bBlockPlayers);
            }

            public override void Tick(Actor a, float dt) { }
            public override void PlayLanded(Pawn self, float impactVel) { }

            public override void PossessedBy(KWPawn self, Controller C)
            {
                self.GotoState(Name.None);
                self.PossessedBy(C);
            }

            public override bool AllowShowMenu(KWPawn self) => false;
            // Inherited from StateIdleInactive (`extends`, not modelled by the scaffold).
            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;
            public override bool DoJump(KWPawn self, bool bUpdating) => false;
            public override bool AllowFire(KWPawn self) => false;
            public override bool AllowAltFire(KWPawn self) => false;
            public override bool ShowLoading(HPHeroPawn self) => true;
        }

        /// <summary>HGame.HPHeroPawn.IsAHeroPawn: true.</summary>
        public override bool IsAHeroPawn() => true;

        /// <summary>HGame.HPHeroPawn.TakeFallingDamage: only when allowed for this landing (then re-armed).</summary>
        public override void TakeFallingDamage()
        {
            if (bAllowTakeDamageOnNextLanding) base.TakeFallingDamage();
            bAllowTakeDamageOnNextLanding = true;
        }

        /// <summary>
        /// HGame.HPHeroPawn.Tick: Super (HPCharacter.Tick → KWPawn.Tick; HPCharacter's casting/Spongify/enemy parts are
        /// spells and creatures, H3.3+: not ported, the KWPawn part runs); the time of the last physics change (the
        /// landing animation blend after 1 s of walking is animation).
        /// </summary>
        public override void Global_Tick(float dt)
        {
            base.Global_Tick(dt);
            if (Physics != HackLastPhysics)
            {
                HackLastPhysicsChangeTime = Level.TimeSeconds;
                HackLastPhysics = Physics;
            }
            // N10: one second after landing (walking) the jump channel blends out over 0.7 s.
            if (Physics == EPhysics.PHYS_Walking && Level.TimeSeconds - HackLastPhysicsChangeTime >= 1f
                && Level.TimeSeconds - HackLastPhysicsChangeTime - dt < 1f)
                Ue2BlendToAlphaChannel1(0f, 0.7f);
            // FB1126 T20: KW's render-time Lumos opacity of the Lumos static meshes (HP.Sim Actor.Ue2LumosOpacity; the
            // original evaluates it when drawing them: run here once per tick for the player hero, labelled there).
            if (Level.PlayerHeroActor == this)
            {
                // A static LumosSparklesTrigger has no world tick. Advance its visual state here with the opacity.
                int count = XLevel.Actors.Count;
                for (int i = 0; i < count; i++)
                {
                    var actor = XLevel.Actors[i];
                    if (actor == null || actor.bDeleteMe) continue;
                    if (actor.LumosType != 0 && (byte)actor.DrawType == 8) actor.Ue2LumosOpacity(this);
                    if (actor.bStatic && actor is LumosSparklesTrigger sparkles) sparkles.Tick(dt);
                }
            }
        }

        /// <summary>HGame.HPHeroPawn.AnimNotifyBlendOutLanding (event; AddAnimNotifys puts it on LandAnims[1] at frame
        /// 1.8): the jump channel blends out over fLandingTweenOutTime (N10).</summary>
        public virtual void AnimNotifyBlendOutLanding() => Ue2BlendToAlphaChannel1(0f, fLandingTweenOutTime);
    }
}
