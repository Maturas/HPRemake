using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1
{
    /// <summary>
    /// Co-op rule for cut scenes (M3 plan §2.2 [lead]; owner 2026-11-12, work/BRIEF_COOP_FIXES.md C1/C2): player 1's
    /// Harry (the level's harry0, the script's playerHarry) plays "Harry" in every cut scene; the other players' Harrys
    /// are hidden, non-colliding and frozen while player 1's HUD is in cut-scene mode (baseHud.bCutSceneMode, the
    /// original's single "a cut scene is running" flag) and placed beside player 1, facing his way, when it ends. The
    /// rule itself is HP.Sim's World.CoopSync (CoopRules.cs, run every tick); a capture/release applies it at once.
    /// Not the original: HP1 has one player; with one player this does nothing (co-op).
    /// </summary>
    public static class CoopCutScene
    {
        /// <summary>Called with CUT_CAPTURE of the Harry cast member (after cut-scene mode is on): hide and freeze the other players now.</summary>
        // Not the original (co-op, owner 2026-11-12): applied at the capture tick instead of the next tick's sync.
        public static void Capture(CutScene cs) => cs.XLevel?.CoopSync();

        /// <summary>Called with CUT_RELEASE of the Harry cast member (after cut-scene mode is off): place the other players beside Harry now.</summary>
        // Not the original (co-op, owner 2026-11-12): applied at the release tick instead of the next tick's sync.
        public static void Release(CutScene cs) => cs.XLevel?.CoopSync();
    }
}

namespace HP.Game.HP1.HPBase
{
    public partial class baseHarry
    {
        /// <summary>
        /// The BaseCam a Harry takes in Harry.PlayerWalking.BeginState / ChessMode ("foreach AllActors(class'BaseCam',
        /// cam) break;": the first camera). Not the original (co-op): a co-op Harry (player 2/3) has its own camera (the
        /// host spawns one per player, BaseCam.P = that Harry) and keeps it — after a cut scene's release or a snapshot
        /// restore it would otherwise take player 1's. Player 1 takes the first camera as in the original.
        /// </summary>
        public BaseCam FirstCameraFor()
        {
            BaseCam first = null;
            foreach (var c in AllActors<BaseCam>())
            {
                if (PlayerIndex < 1) return c;
                if (first == null) first = c;
                if (c.P == this) return c;
            }
            return first;
        }

        /// <summary>
        /// Co-op cut-scene flag (World.CoopSync): player 1's HUD is in cut-scene mode — baseHud.bCutSceneMode, set by
        /// CutScene CAPTURE/RELEASE, lessons, scrolls, chess and the NPC dialogs, exactly where the original sets it.
        /// </summary>
        // Not the original (co-op, owner 2026-11-12): read for players 2/3; single player never asks.
        public override bool CoopCutSceneRunning() => (myHUD as baseHud)?.bCutSceneMode == true;

        /// <summary>Co-op: a hidden Harry stands idle (CutDoIdle, input ignored); released, it walks again (CutRelease).</summary>
        // Not the original (co-op, owner 2026-11-12): players 2/3 frozen during player 1's cut scene.
        public override void OnCoopCutScene(bool hidden)
        {
            if (hidden) CutDoIdle();
            else
            {
                CutRelease();
                SnapCoopCamera();
            }
        }

        public override void OnSoloSpectate(bool spectating)
        {
            if (!spectating) SnapCoopCamera();
        }

        // A re-seated partner starts with its camera by the new pawn position (O2).
        void SnapCoopCamera()
        {
            if (!(ViewTarget is BaseCam camera) || camera.P != this) return;
            var forward = new Rotator(0, Rotation.Yaw, 0).Vector();
            var spot = camera.CheckPosition(Location - forward * camera.CameraDistance + new Vector(0f, 0f, camera.CameraHeight));
            XLevel.FarMoveActor(camera, spot, false, true);
            var lookAt = Location + new Vector(0f, 0f, TargetEyeHeight);
            camera.SetRotation((lookAt - camera.Location).Rotation());
            camera.DesiredRotation = camera.ViewRotation = camera.Rotation;
            camera.HarrysPreviousPosition = Location;
            camera.StoreMove();
        }

        /// <summary>
        /// Co-op: a partner left frozen in CutIdleing (hidden by a cut scene that then started a player-1-only section:
        /// the section's end shows it again) walks again (CutRelease).
        /// </summary>
        // Not the original (co-op, owner 2026-11-12): players 2/3 are never left frozen once no cut scene runs.
        public override void CoopEnsureReleased()
        {
            if (IsInState("CutIdleing")) CutRelease();
        }
    }
}
