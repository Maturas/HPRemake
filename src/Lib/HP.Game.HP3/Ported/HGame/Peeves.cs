using System;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content3: HGame.Peeves, the poltergeist boss of the Inside Hub (work/hp3/src/HGame/Peeves.uc; extends Poxie, whose
// flight is PoxieFlight.cs / Fights.cs), and HGame.PeevesThrowable (PeevesThrowable.uc; the bottle, stink pellet and
// torch he throws). The fight: Peeves flies between his move points and throws at a random hero; the heroes' combined
// cast (his embedded CompanionSpellTrigger, HPPawn.PostBeginPlay) stuns him (stateVulnerable); a Rictusempra Peeves
// (GState010) loses a wave on every stun, the others drop armour pieces to the spell of their type (the spawned
// SpellTrigger); after NumArmorWaves waves stateDefeated sends EventToSendWhenDefeated (peeves1: PortShort → 1080PortShort).
// **Not the original (labelled):**
// * Persistence (SavePersistentData/RestorePersistentData: KWGame's persistent store) is not ported (no HP3 save game):
//   bHasBeenDefeated lives in the actor only.
// * The HUD's Peeves health item (FadeHudItemIn(15)) and the hero's generic fight list (EnemyWentActive/Inactive) are
//   the existing stubs; KWPawn.aBoss is set as the original.
// * The armour pieces are attached decorations with their HProps mesh name only (no skins/glow: presentation).
// * PostLoadGame (a loaded save game's HUD fade): no save games.
namespace HP.Game.HP3.HGame
{
    public partial class Peeves
    {
        /// <summary>Peeves.PostBeginPlay: Super (Poxie); armour; the scroll (a Rictusempra Peeves); NumArmorWaves (1..5,
        /// else 3) and the pieces each wave removes; not vulnerable itself; the companion trigger also sends single
        /// hits; a SpellTrigger trailing him (no collision until stunned) for his type's spell, 0.66 s to trigger.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            // Not the original (labelled): HPPawn.PostBeginPlay's embedded companion target is reached through
            // Creatures.PostBeginPlay, which is not ported (it would re-roll every creature's size and speed); so it is
            // made here, with the vulnerability Poxie.PostBeginPlay saved (in the original HPPawn's runs first and
            // Poxie then saves None).
            if (bEmbedCompanionCastTarget && aCompanionSpellTrigger == null)
            {
                EmbedCompanionCastTarget(VulnerableToClassSave);
                VulnerableToClassSave = null;
            }
            if (bSpawnArmor) SpawnArmor();
            if (_PeevesType == enumPeevesType.RictusempraPeeves) SpawnScroll();
            if (NumArmorWaves < 1 || NumArmorWaves > 5) NumArmorWaves = 3;
            ArmorRemoveWaves.Clear();
            for (int i = 0; i < NumArmorWaves; i++) ArmorRemoveWaves.Add(new cArmorToRemove { ArmorToRemove = new enumPeevesArmor[5] });
            void W(int wave, params enumPeevesArmor[] pieces) { for (int i = 0; i < pieces.Length; i++) ArmorRemoveWaves[wave].ArmorToRemove[i] = pieces[i]; }
            const enumPeevesArmor C = enumPeevesArmor.ArmorChest, L = enumPeevesArmor.ArmorLeftLeg, R = enumPeevesArmor.ArmorRightLeg, S = enumPeevesArmor.ArmorShield, M = enumPeevesArmor.ArmorMace;
            switch (NumArmorWaves)
            {
                case 1: W(0, C, L, R, S, M); break;
                case 2: W(0, C, L, R); W(1, S, M); break;
                case 3: W(0, C, L); W(1, R); W(2, S, M); break;
                case 4: W(0, C); W(1, L); W(2, R); W(3, S, M); break;
                case 5: W(0, C); W(1, L); W(2, R); W(3, S); W(4, M); break;
            }
            vulnerableToClass = null;
            if (aCompanionSpellTrigger != null) aCompanionSpellTrigger.bDontSendSingleHitEventIfCompanionSpellsOnWay = false;
            aSpellTrigger = Spawn(typeof(SpellTrigger), this) as SpellTrigger;
            if (aSpellTrigger != null)
            {
                aSpellTrigger.SetPhysics(EPhysics.PHYS_Trailer);
                aSpellTrigger.bProjTarget = false;
                aSpellTrigger.bCallHandleSpellOnHPawnOwner = true;
                aSpellTrigger.SetCollision(false, false, false);
                aSpellTrigger.fTimeToTrigger = 0.66f;
                aSpellTrigger.vulnerableToClass = _PeevesType switch
                {
                    enumPeevesType.RictusempraPeeves => typeof(RictusempraSpell),
                    enumPeevesType.RetractumPeeves => typeof(RetractumSpell),
                    _ => typeof(GlaciusSpell),
                };
            }
        }

        /// <summary>Peeves.AddAnimNotifys: Super; 'ThrowRock' on ShootMace at ThrowAnimFrame·30.</summary>
        public override void AddAnimNotifys()
        {
            base.AddAnimNotifys();
            Hp3Game.AddNotifyUe2(this, "ShootMace", ThrowAnimFrame * 30f, "ThrowRock");
        }

        public virtual void SavePersistentData() { }      // not ported (file note)
        public virtual void RestorePersistentData() { }
        public override void Global_PostLoadGame(bool bLoadFromSaveGame) => base.Global_PostLoadGame(bLoadFromSaveGame);

        /// <summary>Peeves.SpawnArmor: the fixed pieces and the removable ones (chest, legs, shield, the mace when not a
        /// Rictusempra Peeves — he holds the scroll instead).</summary>
        public virtual void SpawnArmor()
        {
            SpawnArmorToBone("PeevesArmor_Back", "body_root");
            RemovableArmorPiece[0] = SpawnArmorToBone("PeevesArmor_Chest", "body_root");
            SpawnArmorToBone("PeevesArmor_lFoot", "body_rheel");
            SpawnArmorToBone("PeevesArmor_lHand", "Body_lHand");
            RemovableArmorPiece[1] = SpawnArmorToBone("PeevesArmor_lLeg", "Body_lKnee");
            if (_PeevesType != enumPeevesType.RictusempraPeeves) RemovableArmorPiece[4] = SpawnArmorToBone("PeevesArmor_Mace", "body_rhand");
            else SpawnScroll();
            SpawnArmorToBone("PeevesArmor_rFoot", "body_rheel");
            SpawnArmorToBone("PeevesArmor_rHand", "body_rhand");
            RemovableArmorPiece[2] = SpawnArmorToBone("PeevesArmor_rLeg", "Body_rKnee");
            RemovableArmorPiece[3] = SpawnArmorToBone("PeevesArmor_Shield", "Body_lHand");
        }

        /// <summary>Peeves.SpawnArmorToBone: a PeevesArmorPiece with the HProps mesh at the bone, attached to it.</summary>
        public virtual HPDecoration SpawnArmorToBone(string meshname, Name BoneName)
        {
            if (!Ue2GetBoneCoords(BoneName, out var C) || C.Origin.IsZero()) return null;
            var A = Spawn(typeof(PeevesArmorPiece), this, default, C.Origin, C.XAxis.Rotation()) as HPDecoration;
            if (A == null) return null;
            A.Mesh = "HProps." + meshname;
            A.DrawScale = DrawScale;
            AttachToBone(A, BoneName);
            ArmorPiece.Add(A);
            return A;
        }

        /// <summary>Peeves.SpawnScroll: the scroll in his right hand (no collision).</summary>
        public virtual void SpawnScroll()
        {
            if (Scroll != null) return;
            if (!Ue2GetBoneCoords("body_rhand", out var C) || C.Origin.IsZero()) return;
            Scroll = Spawn(typeof(PeevesScroll), this, default, C.Origin, C.XAxis.Rotation()) as PeevesScroll;
            if (Scroll == null) return;
            Scroll.SetCollision(false, false, false);
            AttachToBone(Scroll, "body_rhand");
            Scroll.RelativeRotation = ScrollRotation;
            Scroll.RelativeLocation = ScrollLocation;
        }

        /// <summary>Peeves.Tick: Super; 20 s without a companion-cast hit → the help line.</summary>
        public override void Global_Tick(float dt)
        {
            base.Global_Tick(dt);
            if (Level.TimeSeconds - LastCompanionCastHit > 20f)
            {
                LastCompanionCastHit = Level.TimeSeconds;
                SetTimerDialog(0.1f, "HelpInfo", true);
            }
        }

        static bool IsStunSpell(baseSpell s) => s is GlaciusSpell || s is RictusempraSpell || s is DepulsoSpell;

        /// <summary>Peeves.OnHandleSpell: a Glacius/Rictusempra/Depulso (the combined cast) stuns him while waves are left.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (IsStunSpell(spell))
            {
                LastCompanionCastHit = Level.TimeSeconds + 20f;
                if (CurrentWave < NumArmorWaves) GotoState("stateVulnerable");
            }
            return true;
        }

        /// <summary>Peeves.OnEvent: GoActive (Super: Poxie's; the HUD item, the hero's boss, the dialog timer may run);
        /// GoInactive; BeatBoss (defeated); DestroyScroll.</summary>
        public override void Global_OnEvent(Name E)
        {
            var hero = Level.PlayerHeroActor as KWPawn;
            if (E == "GoActive")
            {
                base.Global_OnEvent(E);
                Hp3Game.HudOf(hero?.Controller as PlayerController)?.FadeHudItemIn(15);
                if (hero != null) hero.aBoss = this;
                TimerDialogInterruptable = true;
                hero?.EnemyWentActive(this, true);
            }
            else if (E == "GoInactive")
            {
                Hp3Game.HudOf(hero?.Controller as PlayerController)?.FadeHudItemOut(15);
                if (hero != null) hero.aBoss = null;
                SetTimer(0f, false);
                TimerDialogInterruptable = false;
                hero?.EnemyWentInactive(this);
            }
            else if (E == "BeatBoss" && bActive) GotoState("stateDefeated");
            else if (E == "DestroyScroll" && bActive)
            {
                if (Scroll != null) { Scroll.Destroy(); Scroll = null; }
            }
            else base.Global_OnEvent(E);
        }

        /// <summary>Peeves.GetHealth: 1 − CurrentWave / NumArmorWaves — an integer division in the original (1 until the
        /// last wave, then 0), kept.</summary>
        public override float GetHealth() => 1f - CurrentWave / NumArmorWaves;

        public virtual void SetTimerDialog(float Time, Name type, bool bIsInterruptable)
        {
            if (!TimerDialogInterruptable) return;
            TimerDialogType = type;
            TimerDialogInterruptable = false;
            SetTimer(Math.Max(Time, 0.01f), false);
        }

        float Say(Name kid, string id) => GetKwPawnFromTag(kid)?.DeliverLocalizedDialog(id, true) ?? 0f;

        /// <summary>Peeves.Timer: the pending dialog (GoodJob, HelpInfo, HelpAfterCompanionCast, LookOut) by type and wave.</summary>
        public override void Global_Timer()
        {
            float SoundLen = 0f;
            TimerDialogInterruptable = true;
            if (Level.TimeSeconds < TimeNextSpeechIsAllowed) return;
            if (TimerDialogType == "GoodJob")
            {
                if (_PeevesType == enumPeevesType.RictusempraPeeves) SoundLen = Say("harry", "PC_HRY_PEEVESENC2_15");
                else if (_PeevesType == enumPeevesType.RetractumPeeves)
                {
                    if (CurrentWave <= NumArmorWaves / 2) SoundLen = FRand() < 0.5f ? Say("harry", "PC_HRY_PEEVESENC2_15") : Say("Hermione", "PC_HER_PEEVESENC2_13");
                    else if (CurrentWave == NumArmorWaves - 1) SoundLen = Say("Hermione", "PC_HER_PEEVESENC2_10");
                    else SoundLen = Say("harry", "PC_HRY_PEEVESENC2_9");
                }
                else if (CurrentWave > NumArmorWaves / 2)
                    SoundLen = FRand() < 0.5f ? Say("Ron", "PC_RON_ADV4PEEVESENC_22") : Say("Hermione", "PC_HER_ADV4PEEVESENC_20");
            }
            else if (TimerDialogType == "HelpInfo")
            {
                if (bIgnoreFirstHelpInfoDialog) { bIgnoreFirstHelpInfoDialog = false; SoundLen = 7f; }
                else if (_PeevesType == enumPeevesType.RictusempraPeeves) SoundLen = Rand(2) == 0 ? Say("Ron", "PC_RON_PEEVESENC1_12") : Say("Ron", "PC_RON_PEEVESENC1_22");
                else { Rand(1); SoundLen = Say("Ron", "PC_RON_PEEVESENC1_12"); }
            }
            else if (TimerDialogType == "HelpAfterCompanionCast")
            {
                if (_PeevesType == enumPeevesType.RetractumPeeves)
                {
                    if (iCompanionCastHelp == 2) SoundLen = Say("harry", "PC_HRY_PEEVESENC2_7");
                    else if (iCompanionCastHelp == 1) SoundLen = Say("Hermione", "PC_HER_PEEVESENC2_8");
                    iCompanionCastHelp--;
                }
                else if (_PeevesType == enumPeevesType.GlaciusPeeves) SoundLen = Say("Ron", "PC_RON_ADV4PEEVESENC_18");
            }
            else if (TimerDialogType == "LookOut")
            {
                if (_PeevesType == enumPeevesType.RetractumPeeves) SoundLen = Say("Ron", "PC_RON_PEEVESENC2_11");
                else if (_PeevesType == enumPeevesType.GlaciusPeeves) SoundLen = Say("Hermione", "PC_HER_ADV4PEEVESENC_24");
            }
            TimeNextSpeechIsAllowed = Level.TimeSeconds + SoundLen;
        }

        public override void PlayMoveStartAnim() => PlayAnim(MoveStartAnimName, RandRange(0.8f, 1.2f), 0.5f);
        public override void PlayStartupSound(bool bPlayQuiet) { }

        public override void PlayAttackSound()
        {
            if (Level.TimeSeconds < TimeNextSpeechIsAllowed) return;
            if (!bPlayedFirstThrowDialog)
            {
                bPlayedFirstThrowDialog = true;
                TimeNextSpeechIsAllowed = Level.TimeSeconds + DeliverLocalizedDialog("PC_PEV_PEEVESENC1_2", true);
            }
            else if (!bPlayedFirstLookOutDialog)
            {
                bPlayedFirstLookOutDialog = true;
                SetTimerDialog(1.7f, "LookOut", false);
            }
            // else: switch (3) with cases 0..2 only — nothing, as compiled.
        }

        public override void PlayTalkSound()
        {
            if (!bPlayedFirstThrowDialog || Level.TimeSeconds < TimeNextSpeechIsAllowed) return;
            string S = _PeevesType switch
            {
                enumPeevesType.RictusempraPeeves => "PC_PEV_PEEVESENC1_4",
                enumPeevesType.RetractumPeeves => "PC_PEV_PEEVESENC2_2",
                _ => "PC_PEV_ADV4PEEVESENC_4",
            };
            TimeNextSpeechIsAllowed = Level.TimeSeconds + DeliverLocalizedDialog(S, true, bNoSubtitle: false);
        }

        public virtual void PlayHitByCompanionCastSound()
        {
            if (Level.TimeSeconds < TimeNextSpeechIsAllowed) return;
            string S; bool bDontShowText = false;
            switch (Rand(4))
            {
                case 0: S = "PC_PEV_PEEVESENC2_3"; bDontShowText = true; break;
                case 1: S = "PC_PEV_PEEVESENC2_5"; bDontShowText = true; break;
                case 2: S = "PC_PEV_PEEVESENC2_6"; bDontShowText = true; break;
                default: S = "PC_PEV_ADV4PEEVESENC_6"; break;
            }
            TimeNextSpeechIsAllowed = Level.TimeSeconds + DeliverLocalizedDialog(S, true, bNoSubtitle: bDontShowText);
        }

        public override void PlayOuchSound()
        {
            if (Level.TimeSeconds < TimeNextSpeechIsAllowed) return;
            string[] lines = { "PC_PEV_PEEVESENC1_6", "PC_PEV_PEEVESENC1_8", "PC_PEV_PEEVESENC1_10", "PC_PEV_PEEVESENC2_4", "PC_PEV_ADV4PEEVESENC_8", "PC_PEV_ADV4PEEVESENC_12", "PC_PEV_ADV4PEEVESENC_34" };
            TimeNextSpeechIsAllowed = Level.TimeSeconds + DeliverLocalizedDialog(lines[Rand(7)], true);
        }

        public override bool ShouldDoAttack() => !bPlayedFirstThrowDialog;

        /// <summary>Peeves.TurnToTarget: face the actor, pitch within ±maxPitch.</summary>
        public override void TurnToTarget(Actor A)
        {
            if (A == null || Controller == null) return;
            var R = (A.Location - Location).Rotation();
            R.Pitch = Math.Clamp(R.Pitch, -maxPitch, maxPitch);
            Controller.TurnToRot(R);
        }

        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            foreach (var p in ArmorPiece) if (p != null && !p.bDeleteMe) p.Destroy();
        }

        // ---- states

        internal void Vul_BeginState()
        {
            if (aCompanionSpellTrigger != null) { aCompanionSpellTrigger.bProjTarget = false; aCompanionSpellTrigger.SetCollision(false, false, false); }
            if (aSpellTrigger != null) { aSpellTrigger.bProjTarget = true; aSpellTrigger.SetCollision(true, false, false); }
            TurnToTarget(Level.PlayerHeroActor);
        }

        internal void Vul_EndState()
        {
            if (aCompanionSpellTrigger != null) { aCompanionSpellTrigger.bProjTarget = true; aCompanionSpellTrigger.SetCollision(true, false, false); }
            if (aSpellTrigger != null) { aSpellTrigger.bProjTarget = false; aSpellTrigger.SetCollision(false, false, false); }
        }

        /// <summary>stateVulnerable.OnHandleSpell: his type's spell knocks off the wave's armour (all of it on the last
        /// wave), the last wave throws the scroll (bThrowScrollWhenDefeated), ouch, next wave, good-job line.</summary>
        internal bool Vul_OnHandleSpell(baseSpell spell)
        {
            if (!(spell is GlaciusSpell || spell is RictusempraSpell || spell is RetractumSpell || spell is DepulsoSpell)) return true;
            if (CurrentWave >= NumArmorWaves) return true;
            if (_PeevesType != enumPeevesType.RictusempraPeeves)
            {
                // H3.CHK: the armour's bust-off sounds (PlayFX(, BustOffPieceSounds): 3 on the last wave, one per piece
                // before) were not ported.
                if (CurrentWave == NumArmorWaves - 1)
                {
                    foreach (var p in ArmorPiece.ToList()) BustOffPiece(p);
                    for (int k = 0; k < 3; k++) ActorFx.PlayFX(this, default, BustOffPieceSounds, 71 + k);   // FxRandom draws (labelled)
                }
                else
                    for (int i = 0; i < 5; i++)
                    {
                        var a = ArmorRemoveWaves[CurrentWave].ArmorToRemove[i];
                        if (a == enumPeevesArmor.ArmorNone) break;
                        BustOffPiece(RemovableArmorPiece[(int)a - 1]);
                        ActorFx.PlayFX(this, default, BustOffPieceSounds, 81 + i);   // FxRandom draws (labelled)
                    }
            }
            if (CurrentWave == NumArmorWaves - 1 && Scroll != null && bThrowScrollWhenDefeated)
            {
                Scroll.bHidden = false;
                DetachFromBone(Scroll);
                Scroll.SetPhysics(EPhysics.PHYS_Falling);
                Actor A = null;
                if (!DestTagForScrollThrow.IsNone) A = AllActors<Actor>(DestTagForScrollThrow).FirstOrDefault();
                float g = Scroll.PhysicsVolume != null ? Scroll.PhysicsVolume.Gravity.Z : -800f;
                if (A != null) Scroll.Velocity = Hp3Game.ComputeTrajectoryByAngle(Scroll.Location, A.Location, 0f, g);
                else Scroll.Velocity = Normal((Level.PlayerHeroActor.Location - Location) * new Vector(1f, 1f, 0f)) * RandRange(100f, 130f) + Hp3Game.VRand(this) * 30f + new Vector(0f, 0f, RandRange(250f, 300f));
                Scroll.bCollideWorld = true;
                Scroll = null;
            }
            PlayOuchSound();
            VulnerableUpdateWave();
            SetTimerDialog(RandRange(1f, 1.5f), "GoodJob", true);
            return true;
        }

        internal void Vul_UpdateWave()
        {
            CurrentWave++;
            GotoState(CurrentWave == NumArmorWaves ? "stateDefeated" : "stateLoseArmor");
        }

        /// <summary>stateVulnerable.BustOffPiece: detached and falling — a Glacius Peeves' pieces fly at the hero and
        /// shatter on walls; the others arc toward between the camera and the hero.</summary>
        internal void Vul_BustOffPiece(HPDecoration A)
        {
            if (A == null) return;
            DetachFromBone(A);
            A.SetPhysics(EPhysics.PHYS_Falling);
            float g = A.PhysicsVolume != null ? A.PhysicsVolume.Gravity.Z : -800f;
            if (_PeevesType == enumPeevesType.GlaciusPeeves)
            {
                A.Velocity = Normal((Level.PlayerHeroActor.Location - Location) * new Vector(1f, 1f, 0f)) * RandRange(130f, 180f) + Hp3Game.VRand(this) * 80f + new Vector(0f, 0f, RandRange(300f, 450f));
                A.bCollideWorld = true;
                A.EmitterToTurnIntoOnHitWall = typeof(SalamanderBodyBreakSmall);
            }
            else
            {
                var V = Hp3Game.VRand(this);
                V.Z = Math.Abs(V.Z) * 0.3f;
                V *= 100f;
                var cam = Hp3Game.GetHeroController(XLevel)?.Camera;
                var mid = cam != null ? (cam.Location + Level.PlayerHeroActor.Location) / 2f : Level.PlayerHeroActor.Location;
                A.Velocity = Hp3Game.ComputeTrajectoryByAngle(A.Location, mid + V, RandRange(30f, 40f), g);
            }
        }

        static readonly string[] _vulLabels = { "Begin" };

        /// <summary>stateVulnerable code: the companion-cast hit sound and line, RicutHit1, a Rictusempra Peeves loses a
        /// wave at once, RicutHit2 looped for StunnedTime, then stateRecover.</summary>
        internal static int VulCode(Peeves self, int pc)
        {
            switch (pc)
            {
                case 0:
                    self.PlayHitByCompanionCastSound();
                    self.SetTimerDialog(self.RandRange(0.2f, 0.6f), "HelpAfterCompanionCast", true);
                    self.PlayAnim("RicutHit1", 1f, 0f);
                    self.FinishAnim();
                    return 1;
                case 1:
                    {
                        int fv = self.FrameVersion;
                        if (self._PeevesType == enumPeevesType.RictusempraPeeves) self.VulnerableUpdateWave();
                        if (self.FrameVersion != fv) return ActorState.Stop;
                        self.LoopAnim("RicutHit2", 1f, 0f);
                        self.Sleep(self.StunnedTime);
                        return 2;
                    }
                case 2:
                    self.GotoState("stateRecover");
                    return ActorState.Stop;
            }
            return ActorState.Stop;
        }

        public partial class stateVulnerable
        {
            public override void BeginState(Actor self) => ((Peeves)self).Vul_BeginState();
            public override void EndState(Actor self) => ((Peeves)self).Vul_EndState();
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => ((Peeves)self).Vul_OnHandleSpell(spell);
            public override void VulnerableUpdateWave(Peeves self) => self.Vul_UpdateWave();
            public override void BustOffPiece(Peeves self, HPDecoration A) => self.Vul_BustOffPiece(A);
            public override string[] Labels => _vulLabels;
            public override int Code(Actor a, int pc) => VulCode((Peeves)a, pc);
        }

        /// <summary>state stateRecover extends stateVulnerable: RictuRecover, then stateMove (stateVulnerable's functions).</summary>
        public partial class stateRecover
        {
            public override void BeginState(Actor self) => ((Peeves)self).Vul_BeginState();
            public override void EndState(Actor self) => ((Peeves)self).Vul_EndState();
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => ((Peeves)self).Vul_OnHandleSpell(spell);
            public override void VulnerableUpdateWave(Peeves self) => self.Vul_UpdateWave();
            public override void BustOffPiece(Peeves self, HPDecoration A) => self.Vul_BustOffPiece(A);
            public override string[] Labels => _vulLabels;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                if (pc == 0) { self.PlayAnim("RictuRecover", 1f, 0.1f); self.FinishAnim(); return 1; }
                self.GotoState("stateMove");
                return ActorState.Stop;
            }
        }

        /// <summary>state stateLoseArmor: no companion target while CarpePull plays; then stateMove (not vulnerable).</summary>
        public partial class stateLoseArmor
        {
            public override void BeginState(Actor a)
            {
                var self = (Peeves)a;
                if (self.aCompanionSpellTrigger != null) { self.aCompanionSpellTrigger.bProjTarget = false; self.aCompanionSpellTrigger.SetCollision(false, false, false); }
            }
            public override void EndState(Actor a)
            {
                var self = (Peeves)a;
                if (self.aCompanionSpellTrigger != null) { self.aCompanionSpellTrigger.bProjTarget = true; self.aCompanionSpellTrigger.SetCollision(true, false, false); }
                self.vulnerableToClass = null;
                self.bProjTarget = false;
            }
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;
            public override string[] Labels => _vulLabels;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                if (pc == 0) { self.PlayAnim("CarpePull", 1f, 0f); self.FinishAnim(); return 1; }
                self.GotoState("stateMove");
                return ActorState.Stop;
            }
        }

        /// <summary>state stateAttack (Peeves): the throw by type at a random hero (±ProjectileInaccuracy, 30° arc, the
        /// volume's gravity) on the ShootMace notify; he keeps facing the hero.</summary>
        public new partial class stateAttack
        {
            public override void ThrowRock(Poxie p)
            {
                var self = (Peeves)p;
                var hero = self.Level.PlayerHeroActor;
                if (hero == null) return;
                Vector V; Type t;
                switch (self._PeevesType)
                {
                    case enumPeevesType.RictusempraPeeves:
                        V = self.Ue2GetBoneCoords("body_rhand", out var c0) ? c0.Origin : self.Location;
                        t = typeof(PeevesThrowableBottle);
                        break;
                    case enumPeevesType.RetractumPeeves:
                        V = self.RemovableArmorPiece[4] != null && self.RemovableArmorPiece[4].Ue2GetBoneCoords("spawnpoint", out var c1) ? c1.Origin : self.Location;
                        t = typeof(PeevesThrowableStinkPellet);
                        break;
                    default:
                        V = self.RemovableArmorPiece[4] != null && self.RemovableArmorPiece[4].Ue2GetBoneCoords("spawnpoint", out var c2) ? c2.Origin : self.Location;
                        t = typeof(PeevesThrowableTorch);
                        break;
                }
                var A = self.FancySpawn(t, null, default, V, (hero.Location - self.Location).Rotation()) as PeevesThrowable;
                if (A == null) return;
                A.DamageAmount = self.ProjectileDamage;
                A.LifeSpan = self.RandRange(2f, 3f);
                Actor aTarget = (hero as KWPawn)?.PickRandomCompanion() ?? hero;
                float inacc = self.ProjectileInaccuracy;
                var vTemp = aTarget.Location + new Vector(self.RandRange(-inacc, inacc), self.RandRange(-inacc, inacc), inacc * 0.6f);
                float g = self.PhysicsVolume != null ? self.PhysicsVolume.Gravity.Z : -800f;
                A.Velocity = Hp3Game.ComputeTrajectoryByAngle(A.Location, vTemp, 30f, g);
                A.SetPhysics(EPhysics.PHYS_Falling);
            }

            public override void Tick(Actor a, float dt)
            {
                var self = (Peeves)a;
                self.Global_Tick(dt);
                self.TurnToTarget(self.Level.PlayerHeroActor);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                if (pc == 0)
                {
                    self.PlayAttackSound();
                    if (self.Scroll != null) self.Scroll.bHidden = true;
                    self.PlayAnim(self.ThrowProjAnimName, self.fRockThrowAnimRate, 0.25f);
                    self.FinishAnim();
                    return 1;
                }
                self.GotoState("stateMove");
                return ActorState.Stop;
            }
        }

        /// <summary>state stateDefeated: defeated for good (no more spell targets), EventToSendWhenDefeated, GoInactive, the
        /// generic spawner (if any) let go; a cut scene holds him (CutWait), afterwards 'die' — the Defeated animation
        /// (bPlayDefeatedAnimOnCutUnPossess) and, with bAutoDestroyWhenDefeated, gone.</summary>
        public partial class stateDefeated
        {
            public override void BeginState(Actor a)
            {
                var self = (Peeves)a;
                if (self.Scroll != null) self.Scroll.bHidden = false;
                self.bHasBeenDefeated = true;
                self.SavePersistentData();
                self.DestroyDelegates();
                if (self.aCompanionSpellTrigger != null) { self.aCompanionSpellTrigger.bProjTarget = false; self.aCompanionSpellTrigger.SetCollision(false, false, false); }
                if (self.aSpellTrigger != null) { self.aSpellTrigger.bProjTarget = false; self.aSpellTrigger.SetCollision(false, false, false); }
                self.TriggerEvent(self.EventToSendWhenDefeated, self, null);
                self.OnEvent("GoInactive");
                if (!self.GenericSpawnerToTriggerWhenDefeated.IsNone)
                    foreach (var gs in self.AllActors<KWGenericSpawner>(self.GenericSpawnerToTriggerWhenDefeated).ToList())
                    {
                        gs.SetCollision(false, false, false);
                        gs.bActivateOnTrigger = true;
                        gs.SetPhysics(EPhysics.PHYS_None);
                        gs.vulnerableToClass = null;
                        gs.Trigger(self, self);
                    }
            }
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => true;
            public override void Tick(Actor self, float DeltaTime) { }
            public override void PreCutPossess(KWPawn self)
            {
                self.Global_PreCutPossess();
                self.GotoState("stateDefeated", "CutWait");
            }
            public override void PostCutUnPossess(KWPawn self)
            {
                self.Global_PostCutUnPossess();
                self.GotoState("stateDefeated", "die");
            }

            static readonly string[] _labels = { "Begin", "CutWait", "die" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Peeves)a;
                switch (pc)
                {
                    // Begin: goto 'die'. **Not the original (labelled, hp3content4; uncertain: actor tick order):** one tick
                    // first, so the exit scene EventToSendWhenDefeated starts (6170PeevesExit2, 9227ADV4PeevesExit script a
                    // PEEVES thread and wait for its cue) can capture him (PreCutPossess → CutWait) before 'die' destroys
                    // him — in the simulation his code ran first and the scene waited forever for the missing pawn.
                    case 0: self.Sleep(0f); return 4;
                    case 4: goto case 2;
                    case 1: self.Sleep(10f); return 1;   // CutWait
                    case 2:   // die:
                        if (self.bPlayDefeatedAnimOnCutUnPossess) { self.PlayAnim("Defeated", 1f, 0.1f); self.FinishAnim(); return 3; }
                        goto case 3;
                    case 3:
                        if (self.bAutoDestroyWhenDefeated) self.Destroy();
                        return ActorState.Stop;
                }
                return ActorState.Stop;
            }
        }
    }

    public partial class PeevesThrowable
    {
        /// <summary>PeevesThrowable.PostBeginPlay: Super; the throw sounds (presentation: not ported); spinning in pitch
        /// at 80000–100000; an AI controller that does not rotate it.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            RotationRate = new Rotator(-(int)RandRange(80000f, 100000f), 0, 0);
            rCurRot = Rotation;
            CreateKWAIController();
            if (Controller != null) Controller.bRotateToDesired = false;
        }

        /// <summary>PeevesThrowable.Tick: Super; spins; its attached emitter follows at the offset.</summary>
        public override void Global_Tick(float dt)
        {
            base.Global_Tick(dt);
            rCurRot = new Rotator(rCurRot.Pitch + (int)(RotationRate.Pitch * dt), rCurRot.Yaw + (int)(RotationRate.Yaw * dt), rCurRot.Roll + (int)(RotationRate.Roll * dt));
            SetRotation(rCurRot);
            if (GenericAttachedEmitter != null && !GenericAttachedEmitterOffset.IsZero())
            {
                if (GenericAttachedEmitter.Physics != EPhysics.PHYS_None) GenericAttachedEmitter.SetPhysics(EPhysics.PHYS_None);
                GenericAttachedEmitter.SetLocation(Location + Rot(GenericAttachedEmitterOffset, Rotation));
            }
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>KWPawn.PickRandomCompanion: the lead char or one of its trailing chars, at random.</summary>
        public virtual KWPawn PickRandomCompanion()
        {
            if (IsTrailingChar() && KWAIController?.LeadChar != null) return KWAIController.LeadChar.PickRandomCompanion();
            var A = new KWPawn[3];
            int i = 0;
            A[i++] = this;
            if (TrailingChar[0] != null) A[i++] = TrailingChar[0];
            if (TrailingChar[1] != null) A[i++] = TrailingChar[1];
            return A[Rand(i)];
        }

        /// <summary>KWPawn.GetKwPawnFromTag: the hero or a trailing char with that tag, else any KWPawn with it.</summary>
        public virtual KWPawn GetKwPawnFromTag(Name kid)
        {
            if (!(Level.PlayerHeroActor is KWPawn hero)) return null;
            if (hero.Tag == kid) return hero;
            for (int i = 0; i < 2; i++) if (hero.TrailingChar[i] != null && hero.TrailingChar[i].Tag == kid) return hero.TrailingChar[i];
            foreach (var A in AllActors<KWPawn>(kid)) return A;
            return null;
        }
    }
}
