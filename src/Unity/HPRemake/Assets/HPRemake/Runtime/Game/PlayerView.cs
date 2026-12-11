using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HPRemake.Game
{
    /// <summary>Viewport rectangles of the local splitscreen (normalised, Unity origin bottom-left).</summary>
    public static class SplitscreenLayout
    {
        /// <summary>
        /// 1 player: full screen. 2: side by side (Vertical, default) or one above the other (Horizontal), player 1
        /// left/top. 3 (<paramref name="three"/>, not the original — HP1 has one view; owner 2026-11-13): one big view
        /// (player 1 across the top half, players 2 and 3 bottom left/right; default), three columns (Vertical), three
        /// rows (Horizontal), or a 2×2 grid with the bottom-right cell empty (<see cref="Empty"/>).
        /// </summary>
        public static Rect[] Rects(int players, SplitLayout two = SplitLayout.Vertical, SplitLayout3 three = SplitLayout3.OneBig)
        {
            const float T = 1f / 3f;
            switch (players)
            {
                case 0: return new Rect[0];
                case 1: return new[] { new Rect(0, 0, 1, 1) };
                case 2:
                    return two == SplitLayout.Vertical
                        ? new[] { new Rect(0, 0, 0.5f, 1), new Rect(0.5f, 0, 0.5f, 1) }
                        : new[] { new Rect(0, 0.5f, 1, 0.5f), new Rect(0, 0, 1, 0.5f) };
                default:
                    switch (three)
                    {
                        case SplitLayout3.Vertical: return new[] { new Rect(0, 0, T, 1), new Rect(T, 0, T, 1), new Rect(2 * T, 0, 1 - 2 * T, 1) };
                        case SplitLayout3.Horizontal: return new[] { new Rect(0, 2 * T, 1, 1 - 2 * T), new Rect(0, T, 1, T), new Rect(0, 0, 1, T) };
                        case SplitLayout3.Grid: return new[] { new Rect(0, 0.5f, 0.5f, 0.5f), new Rect(0.5f, 0.5f, 0.5f, 0.5f), new Rect(0, 0, 0.5f, 0.5f) };
                        default: return new[] { new Rect(0, 0.5f, 1, 0.5f), new Rect(0, 0, 0.5f, 0.5f), new Rect(0.5f, 0, 0.5f, 0.5f) };
                    }
            }
        }

        /// <summary>The screen areas no view covers (the 2×2 grid's fourth cell with three players), drawn black.</summary>
        public static Rect[] Empty(int players, SplitLayout3 three = SplitLayout3.OneBig) =>
            players == 3 && three == SplitLayout3.Grid ? new[] { new Rect(0.5f, 0, 0.5f, 0.5f) } : new Rect[0];

        /// <summary>Viewport rect → UI rect in percent from the top-left (UI Toolkit absolute layout).</summary>
        public static Rect ToUiPercent(Rect r) => new Rect(r.x * 100f, (1f - r.y - r.height) * 100f, r.width * 100f, r.height * 100f);
    }

    /// <summary>Field-of-view rules for the settings' FOV and aspect handling.</summary>
    public static class ViewFov
    {
        /// <summary>
        /// Unity vertical FOV (degrees) for a view of <paramref name="aspect"/> (w/h). <paramref name="fov"/> is UE1's
        /// FovAngle: the horizontal angle of a 4:3 view. Original (UE1, Vert−): horizontal = FovAngle at any aspect.
        /// Hor+: vertical = that of the 4:3 view, for aspects ≥ 4:3; narrower views fall back to the UE1 rule.
        /// </summary>
        public static float Vertical(float fov, float aspect, AspectMode mode)
        {
            float tanH = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            if (mode == AspectMode.HorPlus && aspect >= 4f / 3f)
                return 2f * Mathf.Atan(tanH * 3f / 4f) * Mathf.Rad2Deg;
            return 2f * Mathf.Atan(tanH / Mathf.Max(0.05f, aspect)) * Mathf.Rad2Deg;
        }
    }

    /// <summary>
    /// One local player's camera and viewport. When the simulation gives the player's pawn a camera actor
    /// (<see cref="SimActorState.CameraId"/>: HP1 baseHarry.cam, the ported HPBase.BaseCam) the view is that actor's
    /// interpolated Location/Rotation — the original camera. Otherwise a placeholder third-person follow rig (not the
    /// original): 160 UU behind and 40 UU above the pawn's eyes, pitched by the player's view pitch with a 12° downward
    /// bias (same framing as the M1 tour "behind" view). <see cref="CameraSource"/> tells which one is in use.
    /// </summary>
    public sealed class PlayerView : MonoBehaviour
    {
        public Camera Camera;
        public UniversalAdditionalCameraData CameraData;
        public int ActorId = -1;
        public IPoseSource Poses;
        public float FovAngle = 90f;
        public AspectMode Aspect = AspectMode.HorPlus;
        public float Distance = 160f, Height = 40f, EyeHeight = 32f;
        public const int PitchBias = -2185; // ≈ −12°

        /// <summary>Last pawn pose used (HUD).</summary>
        public SimActorState Target;
        public bool HasTarget;
        /// <summary>Follow the sim's camera actor when there is one (false: always the placeholder rig).</summary>
        public bool UseSimCamera = true;
        /// <summary>"BaseCam" (sim camera actor, with its class name), "placeholder" or "none".</summary>
        public string CameraSource { get; private set; } = "none";

        // ---- Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §1, §4)
        // U16 (owner feedback FB1119 round 3): no over-the-shoulder movement camera any more ("Movement camera" removed):
        // the original camera while not aiming, always.
        /// <summary>Settings: the over-the-shoulder distance behind the shoulder pivot (UU); the aim camera uses a share of it.</summary>
        public float ShoulderDistance = 120f;
        /// <summary>Seconds of the blend between the original camera and the over-the-shoulder one.</summary>
        public const float ShoulderBlendSeconds = 0.2f;
        /// <summary>The aim camera's distance: this share of <see cref="ShoulderDistance"/>, at least <see cref="MinAimDistance"/>.</summary>
        public const float AimDistanceShare = 0.65f, MinAimDistance = 50f;
        /// <summary>The camera stays this far in front of a wall behind the shoulder (UU).</summary>
        public const float WallMargin = 10f;
        /// <summary>How fast the camera moves between the movement and the aim distance (UU per second).</summary>
        public const float ShoulderZoomSpeed = 300f;
        /// <summary>0 = the original camera, 1 = over the shoulder (eased); tests and evidence read it.</summary>
        public float ShoulderBlend { get; private set; }
        /// <summary>The over-the-shoulder camera's current distance behind the pivot (UU, after the wall pull-in).</summary>
        public float ShoulderDistanceNow { get; private set; }
        /// <summary>The crosshair drawn by this view's camera (procedural, our own art).</summary>
        public ModernCrosshair Crosshair { get; private set; }
        float _shoulderDist = -1f;
        float _lastUpdate = -1f;

        public static PlayerView Create(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<PlayerView>();
            v.Camera = go.AddComponent<Camera>();
            v.Camera.nearClipPlane = 0.04f;
            v.Camera.farClipPlane = 3000f;
            v.Camera.clearFlags = CameraClearFlags.SolidColor;
            v.Camera.backgroundColor = Color.black;
            v.CameraData = go.AddComponent<UniversalAdditionalCameraData>();
            v.Crosshair = ModernCrosshair.Create(v.Camera);
            return v;
        }

        /// <summary>Player slot whose pawn this view follows (−1 = none yet).</summary>
        public int Slot = -1;
        /// <summary>
        /// **Not the original (co-op, owner's call pending):** while player 1 is in a cut scene, the co-op views show
        /// player 1's view (camera and HUD/subtitles) instead of their own pawn — the original has one viewport and the
        /// cut scene is filmed for Harry. −1 = own slot. Set every frame by the session.
        /// </summary>
        public int FollowSlot = -1;
        int ViewSlot => FollowSlot >= 0 ? FollowSlot : Slot;
        /// <summary>The viewport this view occupies on screen (also when it renders into a capture texture).</summary>
        public Rect ViewportRect = new Rect(0, 0, 1, 1);
        /// <summary>
        /// Not the original (co-op, owner 2026-11-13): false while player 1's cut scene shows only player 1's view
        /// (GameSession.SingleCutSceneView) — the camera does not draw and the view has no HUD.
        /// </summary>
        public bool Shown = true;
        readonly List<int> _ids = new List<int>();

        public void SetViewport(Rect r) => Camera.rect = r;

        /// <summary>Finds the actor of <see cref="Slot"/> (ids are stable, so this rarely rescans).</summary>
        void ResolveActor()
        {
            if (Poses == null || ViewSlot < 0) { ActorId = -1; return; }
            if (ActorId >= 0 && Poses.TryGetPose(ActorId, out var cur) && cur.PlayerSlot == ViewSlot) return;
            ActorId = -1;
            _ids.Clear();
            Poses.CollectIds(_ids);
            foreach (var id in _ids)
                if (Poses.TryGetPose(id, out var s) && s.PlayerSlot == ViewSlot) { ActorId = id; return; }
        }

        public void ApplyAntiAliasing(AntiAliasingMode aa, bool bloom)
        {
            if (CameraData == null) return;
            CameraData.antialiasing = aa switch
            {
                AntiAliasingMode.FXAA => AntialiasingMode.FastApproximateAntialiasing,
                AntiAliasingMode.SMAA => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                AntiAliasingMode.TAA => AntialiasingMode.TemporalAntiAliasing,
                _ => AntialiasingMode.None,
            };
            CameraData.antialiasingQuality = AntialiasingQuality.High;
            // Post-processing only when a modern option needs it (Original preset: the plain forward path).
            CameraData.renderPostProcessing = aa != AntiAliasingMode.None || bloom;
        }

        void LateUpdate() { UpdateNow(); Placed?.Invoke(this); }

        /// <summary>Test tooling (-camlog): raised after the view placed its camera for the frame.</summary>
        public static event System.Action<PlayerView> Placed;

        /// <summary>Places the camera for the current interpolated pose (also called by batch captures).</summary>
        public void UpdateNow()
        {
            float aspect = Camera.pixelHeight > 0 ? (float)Camera.pixelWidth / Camera.pixelHeight : Camera.aspect;
            Camera.fieldOfView = ViewFov.Vertical(FovAngle, aspect, Aspect);
            ResolveActor();
            HasTarget = Poses != null && ActorId >= 0 && Poses.TryGetPose(ActorId, out Target);
            float now = Time.unscaledTime, dt = _lastUpdate < 0f ? 0f : Mathf.Clamp(now - _lastUpdate, 0f, 0.1f);
            _lastUpdate = now;
            if (!HasTarget) { CameraSource = "none"; ShoulderBlend = 0f; Crosshair?.Show(0f, false); return; }
            if (UseSimCamera && Target.CameraId > 0 && Poses.TryGetPose(Target.CameraId, out var cam))
            {
                // The original camera: the camera actor's Location and Rotation are the view (UE1 renders from the
                // view target's location/rotation, PlayerPawn.PlayerCalcView with ViewTarget = BaseCam).
                transform.SetPositionAndRotation(UnrealSpace.ToUnity(cam.X, cam.Y, cam.Z), UnrealSpace.ToUnity(cam.Pitch, cam.Yaw, cam.Roll));
                CameraSource = cam.ClassName ?? "camera actor";
            }
            else
            {
                CameraSource = "placeholder";
                var eye = UnrealSpace.ToUnity(Target.X, Target.Y, Target.Z + EyeHeight);
                var rot = UnrealSpace.ToUnity(Mathf.Clamp(Target.ViewPitch + PitchBias, -16000, 16000), Target.ViewYaw, 0);
                var pos = eye - rot * Vector3.forward * (Distance * UnrealSpace.UnitScale) + Vector3.up * (Height * UnrealSpace.UnitScale);
                transform.SetPositionAndRotation(pos, rot);
            }
            ApplyShoulderCamera(dt);
        }

        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2.6, §4): while the pawn
        /// runs the modern rules and aims (U16: only then; the movement camera is always the original one),
        /// the view moves to an over-the-shoulder camera on the simulation's aim ray — behind the shoulder pivot
        /// (HP.Sim.ModernAim.Pivot with the sim's ModernShoulder) along the view rotation, pulled in before walls
        /// (ModernCamClear) — so the screen centre is exactly where the spell is aimed. Eased in and out over
        /// <see cref="ShoulderBlendSeconds"/>. The crosshair is visible only while aiming.
        /// </summary>
        void ApplyShoulderCamera(float dt)
        {
            var f = (HP.Sim.ModernViewFlags)Target.ModernFlags;
            if (FollowSlot >= 0 || (f & HP.Sim.ModernViewFlags.Active) == 0)
            {
                ShoulderBlend = 0f;
                _shoulderDist = -1f;
                Crosshair?.Show(0f, false);
                return;
            }

            bool aiming = (f & HP.Sim.ModernViewFlags.Aiming) != 0;
            float goal = aiming ? 1f : 0f;
            float step = dt <= 0f ? 1f : dt / ShoulderBlendSeconds;
            ShoulderBlend = Mathf.MoveTowards(ShoulderBlend, goal, step);
            float wantDist = aiming ? Mathf.Max(MinAimDistance, ShoulderDistance * AimDistanceShare) : ShoulderDistance;
            _shoulderDist = _shoulderDist < 0f || dt <= 0f ? wantDist : Mathf.MoveTowards(_shoulderDist, wantDist, ShoulderZoomSpeed * dt);
            if (ShoulderBlend <= 0f) { Crosshair?.Show(0f, false); return; }

            float clear = Target.ModernCamClear > 0f ? Target.ModernCamClear : HP.Sim.ModernAim.MaxCameraDistance;
            float dist = Mathf.Max(4f, Mathf.Min(_shoulderDist, clear - WallMargin));
            ShoulderDistanceNow = dist;
            var pivot = HP.Sim.ModernAim.Pivot(new HP.Sim.Vector(Target.X, Target.Y, Target.Z), Target.ViewYaw, Target.ModernShoulder);
            var dir = HP.Sim.ModernAim.Direction(new HP.Sim.Rotator(Target.ViewPitch, Target.ViewYaw, 0));
            var ots = UnrealSpace.ToUnity(pivot.X - dir.X * dist, pivot.Y - dir.Y * dist, pivot.Z - dir.Z * dist);
            var otsRot = UnrealSpace.ToUnity(Target.ViewPitch, Target.ViewYaw, 0);
            float e = ShoulderBlend * ShoulderBlend * (3f - 2f * ShoulderBlend);   // smoothstep
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, ots, e), Quaternion.Slerp(transform.rotation, otsRot, e));
            CameraSource = ShoulderBlend >= 1f ? "shoulder" : CameraSource + "→shoulder";
            Crosshair?.Show(aiming ? e : 0f, aiming && (f & HP.Sim.ModernViewFlags.LockedOn) != 0);
        }
    }
}
