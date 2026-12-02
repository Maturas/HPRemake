using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H2.9 step 2 (agent hp2potion): small classes the shipped story maps reach, ranked by the HP.Coverage smoke run
// (docs/reports/hp2-coverage.md; docs/milestones/H2.9.md §3). Sources: work/hp2/src/hgame/{PopupTrigger,
// TriggerShakeCamera,GestureSprite,HPHud,Ron,Hermione}.uc, work/hp2/src/Engine/{Actor,BlockPlayer,ParticleFX,Decal,
// ActorShadow}.uc.

namespace HP.Game.HP2
{
    /// <summary>Engine.Actor functions of the KW v79 layer that HP.Sim does not declare (ported for the HP2 classes).</summary>
    public static class Hp2Dialog
    {
        /// <summary>
        /// Engine.Actor.DeliverLocalizedDialog: the line's text (Localize all/ID/HPdialog, or intFileName) and, with
        /// bPlaySound, its voice (AllDialog.ID: SLOT_Talk, volume 1.4, radius 10000, 2D); the duration = the sound's length,
        /// else Len(text)·0.01 + 3, replaced by fDisplayDuration when that is above 0; the text (HandleFacialExpression) as
        /// player 1's subtitle. Returns the duration.
        /// </summary>
        public static float DeliverLocalizedDialog(Actor self, string dlgId, bool bPlaySound, float fDisplayDuration, string intFileName = "")
        {
            dlgId ??= "";   // an UnrealScript string is never None (H2.13: a duellist comment with no variant crashed Localize)
            var lvl = self.XLevel;
            string dlgString = lvl != null ? lvl.Localize("all", dlgId, string.IsNullOrEmpty(intFileName) ? "HPdialog" : intFileName) : "";
            float sndLen;
            if (bPlaySound && lvl?.GameText != null && lvl.GameText.TryGetSound("AllDialog." + dlgId, out var dlgSound, out float dur))
            {
                sndLen = dur;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                self.PlaySound(dlgSound, SoundSlot.Talk, 1.4f, false, 10000f);
            }
            else sndLen = Len(dlgString) * 0.01f + 3.0f;
            if (fDisplayDuration > 0f) sndLen = fDisplayDuration;
            dlgString = self.HandleFacialExpression(dlgString, UMath.Ftol(sndLen));
            self.Level?.PlayerHarryActor?.HudSetSubtitleText(dlgString, sndLen);
            return sndLen;
        }
    }
}

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.PopupTrigger: the "finding my way" hints — touched or triggered, a dialog line as a
    /// subtitle (not while a cut scene holds Harry, by default). Its Activate replaces Trigger's (no event, stays armed).</summary>
    public partial class PopupTrigger
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => Activate(Other, EventInstigator);

        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (bDoNothingIfHarryCaptured && (Level.PlayerHarryActor as harry)?.bIsCaptured == true) return;
            if (!string.IsNullOrEmpty(dialogID)) Hp2Dialog.DeliverLocalizedDialog(this, dialogID, bPlayDialogSound, fPopupDuration);
        }
    }

    /// <summary>Hand port of hgame.TriggerShakeCamera: triggered → player 1's view shakes (ShakeView).</summary>
    public partial class TriggerShakeCamera
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        public virtual void ProcessTrigger() => (Level.PlayerHarryActor as harry)?.ShakeView(fShakeTime, fRollMagnitude, fVertMagnitude);
    }

    /// <summary>Hand port of hgame.GestureSprite.PreBeginPlay: no collision at all.</summary>
    public partial class GestureSprite
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(false, false, false);
            bCollideWorld = false;
        }
    }

    /// <summary>hgame.HPHud.PostBeginPlay: only the super call.</summary>
    public partial class HPHud
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
    }

    /// <summary>hgame.Ron.GetFootStepVol: full volume.</summary>
    public partial class Ron
    {
        public override float GetFootStepVol() => 1.0f;
    }

    /// <summary>hgame.Hermione.GetFootStepVol: full volume.</summary>
    public partial class Hermione
    {
        public override float GetFootStepVol() => 1.0f;
    }
}

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of Engine.BlockPlayer (an invisible wall for players; the map's class defaults make it collide and block
    /// players): with bTriggerToggles a trigger flips its player blocking (Adv9Aragog's AragogPitBlockPlayer). Without this
    /// class the instances were plain Keypoints and ignored their trigger.
    /// </summary>
    public partial class BlockPlayer : Keypoint
    {
        public bool bTriggerToggles;

        public BlockPlayer()
        {
            bCollideActors = true;   // Engine.BlockPlayer.default.bCollideActors
            bBlockPlayers = true;    // Engine.BlockPlayer.default.bBlockPlayers
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bTriggerToggles) SetCollision(bCollideActors, bBlockActors, !bBlockPlayers);
        }
    }

    public partial class ParticleFX
    {
        /// <summary>Engine.ParticleFX.EnableEmission: turning emission on restarts the age.</summary>
        public virtual void EnableEmission(bool B)
        {
            if (!bEmit && B)
            {
                Age = 0f;
                ElapsedTime = 0f;
            }
            bEmit = B;
        }

        /// <summary>Engine.ParticleFX.CutCommand: EnableEmission / DisableEmission (then the cue), Capture/Release.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "EnableEmission")) { EnableEmission(true); CutCue(cue); return true; }
            if (EqI(c, "DisableEmission")) { EnableEmission(false); CutCue(cue); return true; }
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }
    }

    /// <summary>
    /// Hand port of Engine.Decal (projected textures: shadows, marks). The projection is the renderer's: AttachDecal /
    /// DetachDecal are natives that build and drop the decal's surface list. Not the original (approximation): the
    /// simulation has no surface list, so AttachDecal reports the decal's texture (never None: the decal is kept, as on
    /// a surface within reach) and DetachDecal does nothing.
    /// </summary>
    public partial class Decal
    {
        public virtual ObjRef AttachDecal(float TraceDistance, Vector DecalDir = default) => Texture;

        public virtual void DetachDecal() { }

        public override void Global_PostBeginPlay() => AttachToSurface();

        public virtual void AttachToSurface()
        {
            if (AttachDecal(100f).IsNone) Destroy();
        }

        public override void Global_Destroyed()
        {
            DetachDecal();
            base.Global_Destroyed();
        }

        /// <summary>Engine.Decal.Update (event, called by the renderer): empty.</summary>
        public virtual void Update(Actor L) { }
    }

    /// <summary>
    /// Hand port of Engine.ActorShadow (the blob shadow under a pawn): the renderer calls Update each drawn frame (move to
    /// the owner, size from its render extent, re-attach); Tick drops a shadow that was not updated since the last tick.
    /// </summary>
    public partial class ActorShadow
    {
        public override void AttachToSurface() { }

        public override void Global_Tick(float DeltaTime)
        {
            if (!bUpdated)
            {
                DetachDecal();
                OldOwnerLocation = Vector.Zero;
            }
            bUpdated = false;
        }

        /// <summary>
        /// Engine.ActorShadow.Update. Not the original (approximation, presentation): the owner's render extent
        /// (GetRenderExtent, native) is taken as its collision cylinder and the light direction as straight down when no
        /// light is given; the shadow is placed and turned as the original.
        /// </summary>
        public override void Update(Actor L)
        {
            if (Owner == null || Owner.bDeleteMe || Owner.Style == ERenderStyle.STY_Translucent) return;
            bUpdated = true;
            Opacity = Owner.Opacity;
            var Loc = Owner.Location;
            Loc.Z += 1f;
            float Movement = (OldOwnerLocation - Loc).Size();
            if (Movement <= MoveThreshold && (!bOriented || OldOwnerRotation == Owner.Rotation)) return;
            DetachDecal();
            Vector ShadowDir;
            if (L == null) ShadowDir = new Vector(0f, 0f, -1f);
            else
            {
                ShadowDir = (Loc - L.Location).SafeNormal();
                if (ShadowDir.Z > 0f) ShadowDir.Z *= -1f;
            }
            SetLocation(Loc);
            SetRotation((-ShadowDir).Rotation());
            AttachDecal(MaxShadowDist, bOriented ? Owner.Rotation.Vector() : new Vector(1f, 0f, 0f));
            OldOwnerLocation = Loc;
            OldOwnerRotation = Owner.Rotation;
        }
    }
}
