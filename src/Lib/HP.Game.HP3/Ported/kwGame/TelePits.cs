using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.5 (hp3dev6): pits and level exits of the challenge levels — kwGame.TelePit (fall into a pit: fade out, the hero is
// moved to TelePitDest, damage, fade in), KWPawn.MovePawn/RelocatePawn (with the trailing companions), the telepit hooks
// of KWPawn/HPHeroPawn/HPCharacter/KWHeroController, kwGame.ChangeLevelTrigger (KWPawn.LoadLevel → Level.ServerTravel).
// Sources: work/hp3/src/kwGame/TelePit.uc, KWPawn.uc, KWHeroController.uc, ChangeLevelTrigger.uc; HGame/HPHeroPawn.uc,
// HPCharacter.uc. Not ported (labelled): TouchSounds (PlayFX), StopAllMusic.
namespace HP.Game.HP3.kwGame
{
    public partial class TelePit
    {
        /// <summary>kwGame.TelePit.IsRelevant: inactive → no; a KWPawn relevant to telepits (a hero controlling a
        /// creature) → yes; else Trigger's.</summary>
        public override bool IsRelevant(Actor Other)
        {
            if (!bInitiallyActive) return false;
            if (Other is KWPawn k && k.IsRelevantToTelepit(this)) return true;
            return base.IsRelevant(Other);
        }

        /// <summary>kwGame.TelePit.IsTelepittingPlayer: false (true in stateFadeOut).</summary>
        public virtual bool Global_IsTelepittingPlayer() => false;

        /// <summary>kwGame.TelePit.Activate: inactive → nothing; bActivateJustSetsAsActiveTelepit → the hero controller's
        /// active telepit; else DoAction.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (!bIsActive) return;
            if (bActivateJustSetsAsActiveTelepit)
            {
                if (Level.PlayerHeroActor?.Controller is KWHeroController hc) hc.SetActiveTelePit(this);
                return;
            }
            DoAction(Other, Instigator);
        }

        /// <summary>kwGame.TelePit.DoAction: not while fading; a pawn in a cut scene only when bPawnsInCutscenesCanActivate;
        /// Deactivate; KWPawn.OnTelepitTouch may take it over; else fade out (stateFadeOut).</summary>
        public virtual void DoAction(Actor Other, Pawn Instigator)
        {
            if (bFading) return;
            if (!bPawnsInCutscenesCanActivate && Other is Pawn p && p.Controller is KWCutController) return;
            CoopVictim = CoopVictimOf(Other);
            Deactivate(Other, Instigator);
            if (Other is KWPawn k && k.OnTelepitTouch(this)) return;
            bFading = true;
            // PlayFX(TouchSounds): sounds not ported.
            GotoState("stateFadeOut");
        }

        // FB1210 C5 (co-op, owner 2026-12-10; **not the original**: HP3 is single player). The original's pit acts on the
        // level's hero (Level.PlayerHeroActor): in co-op another player falling in got the leader faded, hurt and moved
        // while he himself stayed in the pit (alive, and stuck: the pit was busy with the leader). Now the pit acts on the
        // player who fell in: his view fades, he is hurt (dies if it was his last health) and moved to TelePitDest; the
        // leader is untouched. A partner falling in while the pit is busy is taken when it is free again. One player:
        // the victim is the level's hero, as the original.

        /// <summary>FB1210 C5: the other player's hero this fall acts on (null: the level's hero, as the original).</summary>
        public KWPawn CoopVictim;

        KWPawn Hero => CoopVictim != null && !CoopVictim.bDeleteMe ? CoopVictim : Level.PlayerHeroActor as KWPawn;

        /// <summary>FB1210 C5: a hero played by another player than the leader's (its own controller), else null.</summary>
        KWPawn CoopVictimOf(Actor other) =>
            other is KWPawn k && k != Level.PlayerHeroActor && k.Controller is KWHeroController c && c.PlayerIndex >= 0 ? k : null;

        /// <summary>The controller told of the move (the original: the level's hero controller; C5: the partner's own).</summary>
        KWHeroController HeroControllerForMove => CoopVictim != null && !CoopVictim.bDeleteMe && CoopVictim.Controller is KWHeroController own
            ? own : Hp3Game.GetHeroController(XLevel);

        /// <summary>The controller whose view fades and whose camera follows the move (the original: the hero's).</summary>
        Controller HeroControllerForView => Hero?.Controller ?? Level.PlayerHeroActor?.Controller;

        void HurtOrKill()
        {
            var h = (Pawn)Hero ?? Level.PlayerHeroActor;
            h.Health = 1;
            h.TakeDamage(1, null, h.Location, new Vector(0, 0, 0), null);
        }

        /// <summary>FB1210 C5: back to NormalTrigger, a partner still standing in the pit (he fell in while it was busy)
        /// falls now. Partners only: the original never has a second pawn there.</summary>
        void CoopRetouch()
        {
            for (int i = 0; i < Touching.Length; i++)
                if (CoopVictimOf(Touching[i]) is KWPawn k && IsRelevant(k)) { DoAction(k, k); return; }
        }

        public partial class stateFadeIn
        {
            /// <summary>TelePit.stateFadeIn.BeginState: fade the view in over TelePitFadeIn, timer.</summary>
            public override void BeginState(Actor a)
            {
                var self = (TelePit)a;
                self.FadeController = self.Spawn<FadeViewDelegate>(self.HeroControllerForView);
                self.FadeController?.Init(0f, 0f, 0f, 0f, self.TelePitFadeIn, 0);
                self.SetTimer(self.TelePitFadeIn, false);
            }
            /// <summary>TelePit.stateFadeIn.EndState: the camera back to its last mode; fading done.</summary>
            public override void EndState(Actor a)
            {
                var self = (TelePit)a;
                (self.HeroControllerForView as KWHeroController)?.Camera?.GotoLastCameraMode();
                self.bFading = false;
            }
            public override void Timer(Actor a)
            {
                var self = (TelePit)a;
                self.GotoState("NormalTrigger");
                self.CoopVictim = null;
                self.CoopRetouch();
            }
        }

        public partial class stateFadeOut
        {
            /// <summary>TelePit.stateFadeOut.BeginState: bMoveInstantly → damage, move at once (or the death path);
            /// else the hero cannot be hurt while the view fades out over TelePitFadeOut (+ExtraDelayWhileFadedOut).</summary>
            public override void BeginState(Actor a)
            {
                var self = (TelePit)a;
                var hero = self.Hero;
                if (self.bMoveInstantly)
                {
                    if (self.DamageToDoToHero > 0 && hero != null) hero.AddHealth(-self.DamageToDoToHero);
                    if (((Pawn)hero ?? self.Level.PlayerHeroActor).Health <= 0) self.HurtOrKill();
                    else
                    {
                        if (hero != null)
                        {
                            hero.MovePawnWithoutRotation(self.TelePitDest, true, self.bUseTagForDest);
                            self.HeroControllerForMove?.OnPostTelepitMove(self);
                            hero.OnPostTelepitMove(self);
                        }
                        self.bFading = false;
                        self.GotoState("NormalTrigger");
                        self.CoopVictim = null;
                    }
                    return;
                }
                if (hero != null) hero.bTakesDamage = false;
                self.FadeController = self.Spawn<FadeViewDelegate>(self.HeroControllerForView);
                self.FadeController?.Init(1f, 0f, 0f, 0f, self.TelePitFadeOut, 0);
                self.SetTimer(self.TelePitFadeOut + self.ExtraDelayWhileFadedOut, false);
            }
            /// <summary>TelePit.stateFadeOut.EndState: (unless instant) the hero is moved to TelePitDest.</summary>
            public override void EndState(Actor a)
            {
                var self = (TelePit)a;
                if (self.bMoveInstantly) return;
                var hero = self.Hero;
                if (hero == null) return;
                hero.MovePawn(self.TelePitDest, true, self.bUseTagForDest);
                self.HeroControllerForMove?.OnPostTelepitMove(self);
                hero.OnPostTelepitMove(self);
            }
            public override bool IsTelepittingPlayer(TelePit self) => true;
            /// <summary>TelePit.stateFadeOut.Timer: damage, hurtable again; dead → the death path, else fade in.</summary>
            public override void Timer(Actor a)
            {
                var self = (TelePit)a;
                var hero = self.Hero;
                if (hero != null)
                {
                    if (self.DamageToDoToHero > 0) hero.AddHealth(-self.DamageToDoToHero);
                    hero.bTakesDamage = true;
                }
                if (((Pawn)hero ?? self.Level.PlayerHeroActor).Health <= 0) self.HurtOrKill();
                else self.GotoState("stateFadeIn");
            }
        }
    }

    public partial class KWPawn
    {
        /// <summary>kwGame.KWPawn.MovePawn: the actor by label (or tag) of the first token; its rotation (unless
        /// bNoRotation), RelocatePawn there, stop; outside cut scenes the camera goes to Standard and retargets.</summary>
        public virtual void MovePawn(string S, bool bInstant = default, bool bUseTagInsteadOfLabel = default, bool bNoRotation = default)
        {
            string tok = (S ?? "").Trim();
            int sp = tok.IndexOf(' ');
            if (sp >= 0) tok = tok.Substring(0, sp);
            Actor A = null;
            foreach (var x in XLevel.Actors)
            {
                if (x == null || x.bDeleteMe) continue;
                if (bUseTagInsteadOfLabel ? (!x.Tag.IsNone && string.Equals(x.Tag.Text, tok, StringComparison.OrdinalIgnoreCase))
                                          : string.Equals(x.Label, tok, StringComparison.OrdinalIgnoreCase)) { A = x; break; }
            }
            if (A == null) return;   // CMAndLog: couldn't find the actor
            if (!bNoRotation) SetRotation(A.Rotation);
            RelocatePawn(A.Location);
            Velocity = new Vector(0, 0, 0);
            var cam = KWGetCamera();
            if (cam != null && !(cam.Controller is KWCutController))
            {
                cam.SetModeByString("Standard");
                cam.InitTarget(this, bInstant ? 0f : 1f);
            }
        }

        public virtual void MovePawnWithoutRotation(string S, bool bInstant = default, bool bUseTagInsteadOfLabel = default)
            => MovePawn(S, bInstant, bUseTagInsteadOfLabel, true);

        /// <summary>kwGame.KWPawn.KWGetCamera: the hero controller's camera. Co-op (FB1210 C5, not the original): a pawn
        /// another player controls uses its own player's camera (the original's single hero controller is the leader's).</summary>
        public virtual BaseCam KWGetCamera() =>
            Controller is KWHeroController own && own.PlayerIndex >= 0 && this != Level.PlayerHeroActor && own.Camera != null
                ? own.Camera : Hp3Game.GetHeroController(XLevel)?.Camera;

        /// <summary>kwGame.KWPawn.RelocatePawn: Engine.Pawn's (FancySetLocation), then the trailing companions behind
        /// (their own DegreeOffsetFromBehind / DistanceOffset, 25 UU up; else at the spot), the trail reset.</summary>
        public virtual bool RelocatePawn(Vector Loc)
        {
            bool B = Hp3Game.FancySetLocation(this, Loc);
            if (B)
            {
                for (int i = 0; i < 2; i++)
                {
                    var tc = TrailingChar[i];
                    if (tc == null) continue;
                    var OffsetRotation = Rotation;
                    OffsetRotation.Yaw += 32767 + (int)(tc.DegreeOffsetFromBehind * 65536f / 360f);
                    float Distance = tc.DistanceOffset;
                    if (!Hp3Game.FancySetLocation(tc, Loc + OffsetRotation.Vector() * Distance + new Vector(0, 0, 25)))
                        Hp3Game.FancySetLocation(tc, Loc + new Vector(0, 0, 25));
                }
                ResetLastLocationArray();
            }
            return B;
        }

        public virtual void ResetLastLocationArray() => LastLocationArray.Clear();
        public virtual bool IsRelevantToTelepit(TelePit tp) => false;
        public virtual bool OnTelepitTouch(TelePit tp) => false;
        public virtual void OnPostTelepitMove(TelePit tp) { }

        /// <summary>kwGame.KWPawn.LoadLevel: StopAllMusic (not ported), Level.ServerTravel.</summary>
        public virtual void LoadLevel(string LevelName) => Hp3Game.ServerTravel(XLevel, LevelName);
    }

    public partial class KWHeroController
    {
        public virtual void SetActiveTelePit(TelePit t) => aActiveTelepit = t;
        public virtual void Global_OnPostTelepitMove(TelePit tp) { }

        public partial class PlayerSliding
        {
            /// <summary>KWHeroController.PlayerSliding.OnPostTelepitMove: out of a sliding volume → PlayerWalking.</summary>
            public override void OnPostTelepitMove(KWHeroController self, TelePit tp)
            {
                if (!(self.Pawn?.PhysicsVolume is SlidingVolume)) self.GotoState("PlayerWalking");
            }
        }
    }

    public partial class ChangeLevelTrigger
    {
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.LevelChange;

        /// <summary>kwGame.ChangeLevelTrigger.FadeOutScreen: a FadeViewDelegate on the hero.</summary>
        public virtual void FadeOutScreen()
        {
            var fader = Spawn<FadeViewDelegate>(Level.PlayerHeroActor);
            fader?.Init(1f, 0f, 0f, 0f, 0f, HP.Game.HP3.Core.Object.enumMoveType.MOVE_TYPE_EASE_FROM, false);
        }

        /// <summary>kwGame.ChangeLevelTrigger.Activate: Super; the new game state; fade; "?quiet" without the loading
        /// screen; the hero's LoadLevel.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            base.Activate(Other, Instigator);
            if (bSetGameState) Level.SetGameState(NewGameState);
            if (!bNoFade) FadeOutScreen();
            if (!bShowLoadingScreen) NewMapName = NewMapName + "?quiet";
            (Level.PlayerHeroActor as KWPawn)?.LoadLevel(NewMapName);
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPHeroPawn
    {
        /// <summary>HGame.HPHeroPawn.IsRelevantToTelepit: while controlling a creature.</summary>
        public override bool IsRelevantToTelepit(HP.Game.HP3.kwGame.TelePit tp) => IsControllingCreature();

        /// <summary>HGame.HPHeroPawn.OnTelepitTouch: PrepareForReset; Super (false).</summary>
        public override bool OnTelepitTouch(HP.Game.HP3.kwGame.TelePit tp)
        {
            PrepareForReset();
            return false;
        }

        /// <summary>HGame.HPHeroPawn.PrepareForReset: stop casting, the wand's last spell; the lead's companions save;
        /// every possessed creature released.</summary>
        public virtual void PrepareForReset()
        {
            StopCasting();
            Wand?.StopLastSpell();
            if (IsLeadChar())
                for (int i = 0; i < 2; i++) TrailingChar[i]?.OnSaveGame();
            foreach (var A in XLevel.Actors)
                if (A is ControlCreature cc && !cc.bDeleteMe) cc.EndPossess(true);
        }
    }

    public partial class HPCharacter
    {
        /// <summary>HGame.HPCharacter.IsControllingCreature: aControlledCreature set (the consistency logs dropped).</summary>
        public virtual bool IsControllingCreature() => aControlledCreature != null;

        /// <summary>HGame.HPCharacter.OnPostTelepitMove: StopCasting.</summary>
        public override void OnPostTelepitMove(HP.Game.HP3.kwGame.TelePit tp) => StopCasting();
    }
}
