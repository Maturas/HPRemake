using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

// hp3content11 (H3.20): kwGame.FadeActorDelegate (work/hp3/src/kwGame/FadeActorDelegate.uc) — fades an actor (and the
// actors based on it) to a colour over FadeTime, then optionally destroys it (the charmed skeletons' stateDead).
// H3.CHK: the skin colour's alpha is modelled — Actor.SetSkinColor's A (KW SkinColorModifier.A, 255 = opaque) is the
// actor's Opacity (A / 255), which the presentation draws as transparency — and the cut-scene command FadeActor
// (KWACTION_FadeActor) is ported: Scabbers' prop vanishing in 8180BuckExecuted_02Temp, the Peeves scroll in 1080PortShort,
// the fades at the Dementor encounter's exit (9120DemEncBExit) and in the Quidditch scene (7010QuidDem) did nothing before.
// **Not the original (labelled):** the R/G/B tint of SkinColorModifier is not modelled (alpha only); an actor's start
// colour is taken as neutral grey with its current Opacity as alpha.
namespace HP.Game.HP3.kwGame
{
    public partial class FadeActorDelegate
    {
        /// <summary>FadeActorDelegate.Init: other delegates of the actor finish; no actor → gone; the end colour, time,
        /// move type and bDestroy; a delegate for each actor based on it; the start colour (bUseSkinColorMod,
        /// SkinColorModifier: its alpha = Opacity here); stateFlash from CurTime 0.</summary>
        public virtual void Init(Actor act, byte A, byte R, byte G, byte B, float fTime, Core.Object.enumMoveType mtype = default, bool bShouldDestroy = default)
        {
            DestroyAllFadeActorDelegates();
            if (act == null) { Destroy(); return; }
            ActorToFade = act;
            DestroyAllFadeActorDelegates();
            FadeEnd = new Core.Object.Color { A = A, R = R, G = G, B = B };
            FadeTime = fTime;
            MoveType = mtype;
            bDestroy = bShouldDestroy;
            FadeAllActorsBasedOn(ActorToFade);
            CurTime = 0f;
            FadeStart = new Core.Object.Color { R = 128, G = 128, B = 128, A = AlphaOf(ActorToFade) };
            GotoState("stateFlash");
        }

        /// <summary>The skin colour alpha of an actor (its Opacity × 255).</summary>
        static byte AlphaOf(Actor a) => (byte)System.Math.Max(0, System.Math.Min(255, (int)(a.Opacity * 255f + 0.5f)));

        /// <summary>Actor.SetSkinColor(R, G, B, A) (KW native): the alpha part — Opacity = A / 255 (H3.CHK; the tint is not
        /// modelled).</summary>
        public static void SetSkinColor(Actor a, byte R, byte G, byte B, byte A)
        {
            if (a != null) a.Opacity = A / 255f;
        }

        /// <summary>FadeActorDelegate.FadeAllActorsBasedOn: a delegate with the same fade for every dynamic actor based on
        /// <paramref name="mainActor"/> (not bNoDelete, not static).</summary>
        public virtual void FadeAllActorsBasedOn(Actor mainActor)
        {
            foreach (var A in AllActors<Actor>().ToList())   // DynamicActors: the non-static ones (tested below)
                if (A.Base == mainActor && !A.bNoDelete && !A.bStatic)
                    (Spawn(typeof(FadeActorDelegate)) as FadeActorDelegate)?.Init(A, FadeEnd.A, FadeEnd.R, FadeEnd.G, FadeEnd.B, FadeTime, MoveType, bDestroy);
        }

        /// <summary>FadeActorDelegate.DestroyAllFadeActorDelegates: the other delegates of the same actor finish.</summary>
        public virtual void DestroyAllFadeActorDelegates()
        {
            foreach (var A in AllActors<FadeActorDelegate>().ToList())
                if (A != this && A.ActorToFade == ActorToFade) A.Finish();
        }

        /// <summary>FadeActorDelegate.Finish: the end colour; the actor destroyed with bDestroy; gone.</summary>
        public virtual void Finish()
        {
            if (ActorToFade != null && !ActorToFade.bDeleteMe) SetSkinColor(ActorToFade, FadeEnd.R, FadeEnd.G, FadeEnd.B, FadeEnd.A);
            if (bDestroy) ActorToFade?.Destroy();
            Destroy();
        }

        public partial class stateFlash
        {
            /// <summary>stateFlash.Tick: no actor → gone; while CurTime ≤ FadeTime the colour eases from the start to the end
            /// colour (EaseFunction(CurTime / FadeTime, MoveType), byte truncation as the script), then Finish; CurTime
            /// advances.</summary>
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (FadeActorDelegate)a;
                if (self.ActorToFade == null || self.ActorToFade.bDeleteMe) { self.Destroy(); return; }
                if (self.CurTime <= self.FadeTime)
                {
                    float f = KWScriptedAction.EaseFunction(self.FadeTime != 0f ? self.CurTime / self.FadeTime : 1f, self.MoveType);
                    byte Lerp(byte end, byte start) => (byte)(int)((end - start) * f + start);
                    SetSkinColor(self.ActorToFade, Lerp(self.FadeEnd.R, self.FadeStart.R), Lerp(self.FadeEnd.G, self.FadeStart.G),
                                 Lerp(self.FadeEnd.B, self.FadeStart.B), Lerp(self.FadeEnd.A, self.FadeStart.A));
                }
                else
                {
                    self.bIsFading = false;
                    self.Finish();
                    return;
                }
                self.CurTime += fTimeDelta;
            }
        }
    }

    /// <summary>
    /// kwGame.KWACTION_FadeActor (cut-scene command "FadeActor [Actor=tag] [time=] [R=] [G=] [B=] [A=] [bDestroy=]
    /// [Linear|EaseFrom|EaseTo|EaseBetween]"; defaults time 1, colour (128,128,128) alpha 0, EaseBetween): a
    /// FadeActorDelegate on the tagged actor (else the controller's pawn) — H3.CHK, was unported.
    /// </summary>
    public partial class KWACTION_FadeActor
    {
        public override bool InitActionFor(KWCutController C)
        {
            ActorToFade = !ActorTag.IsNone ? C.AllActors<Actor>(ActorTag).FirstOrDefault() : C.Pawn;
            if (ActorToFade == null) { CLog("FadeActor Error: no Actor to fade"); return false; }
            var fader = C.Spawn(typeof(FadeActorDelegate), ActorToFade) as FadeActorDelegate;
            if (bDestroy && !SafeToDestroy(ActorToFade))
            {
                CLog("Not safe to destroy: " + ActorToFade.ObjectName + " setting bDestroy to false");
                bDestroy = false;
            }
            fader?.Init(ActorToFade, A, R, G, B, FadeTime, MoveType, bDestroy);
            return false;
        }

        public override void ForceFinish(KWCutController C)
        {
            foreach (var f in C.AllActors<FadeActorDelegate>().ToList()) if (!f.bDeleteMe) f.Finish();
        }

        public virtual bool SafeToDestroy(Actor A) => !(A.bNoDelete || A is PlayerController);

        public override string GetActionString() => ActionString + " " + FadeTime.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            for (int i = 1; i < 11 && s != ""; i++)
            {
                if (EqI(UStr.Left(s, 5), "time=")) FadeTime = ToFloat(UStr.Mid(s, 5));
                else if (EqI(UStr.Left(s, 2), "R=")) R = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "G=")) G = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "B=")) B = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "A=")) A = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 9), "bDestroy=")) bDestroy = ParseBool(UStr.Mid(s, 9));
                else if (EqI(UStr.Left(s, 6), "Actor=")) ActorTag = new Name(UStr.Mid(s, 6));
                else if (EqI(s, "Linear")) MoveType = MoveType.MOVE_TYPE_LINEAR;
                else if (EqI(s, "EaseFrom")) MoveType = MoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo")) MoveType = MoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = MoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                else CLog("***** ERROR: Fade option '" + s + "' not recognised.  Ignoring.");
                s = KWHelper.ParseDelimitedString(args, " ", i + 1, false);
            }
        }
    }
}
