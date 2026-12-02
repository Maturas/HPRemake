using System;

namespace HP.Sim
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md): flags a game reports for a
    /// player pawn so the presentation can show the over-the-shoulder camera and the crosshair.
    /// </summary>
    [Flags]
    public enum ModernViewFlags : byte
    {
        None = 0,
        /// <summary>The pawn runs the modern movement/aim rules this tick.</summary>
        Active = 1,
        /// <summary>The pawn is aiming a spell (HP1: Harry in state playeraiming).</summary>
        Aiming = 2,
        /// <summary>The aim ray has a valid spell target.</summary>
        LockedOn = 4,
        /// <summary>The player's original camera is in its standard follow state (an OTS movement camera may replace it).</summary>
        StandardCamera = 8,
    }

    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2): the game-neutral geometry
    /// and rates of the modern control scheme, shared by the simulation (the aim ray) and the presentation (the
    /// over-the-shoulder camera sits on the same ray behind <see cref="Pivot"/>, so the screen centre is the sim's aim at
    /// any camera distance). Rotator units (65536 = 360°), Unreal units.
    /// </summary>
    public static class ModernAim
    {
        /// <summary>Height of the shoulder pivot above the pawn's Location (the collision centre).</summary>
        public const float PivotHeight = 30f;
        /// <summary>Sideways offset of the pivot to the pawn's right (outside HP1 Harry's collision radius).</summary>
        public const float ShoulderRight = 24f;
        /// <summary>Aim pitch limit, up and down (≈ 66°).</summary>
        public const int MaxPitch = 12000;
        /// <summary>Yaw/pitch per mouse count at sensitivity 1 (the device side scales the counts by its sensitivity).</summary>
        public const float MouseYawPerCount = 10f;
        /// <summary>Yaw per second for a full turn key / stick (= HP1 Harry's original key turn, 32·0.24·3000 units/s).</summary>
        public const float KeyYawRate = 23040f;
        /// <summary>Pitch per second for a full look key / stick.</summary>
        public const float KeyPitchRate = 16000f;
        /// <summary>The longest over-the-shoulder camera distance the simulation checks for walls behind the pivot.</summary>
        public const float MaxCameraDistance = 320f;
        /// <summary>Aim assist: a target within this angle of the ray counts when the ray itself hits none.</summary>
        public const float AimAssistDegrees = 3f;

        /// <summary>The shoulder pivot of a pawn at <paramref name="location"/> looking along <paramref name="yaw"/>.</summary>
        public static Vector Pivot(Vector location, int yaw) => Pivot(location, yaw, ShoulderRight);

        /// <summary>The pivot with a given sideways distance (shortened by the game when a wall is closer than <see cref="ShoulderRight"/>).</summary>
        public static Vector Pivot(Vector location, int yaw, float shoulder)
        {
            var right = new Rotator(0, yaw + 16384, 0).Vector();
            return new Vector(location.X + right.X * shoulder, location.Y + right.Y * shoulder, location.Z + PivotHeight);
        }

        /// <summary>The aim direction (unit vector) of a view rotation.</summary>
        public static Vector Direction(Rotator view) => new Rotator(view.Pitch, view.Yaw, 0).Vector();

        /// <summary>Signed 16-bit pitch (−32768..32767) of a rotator component.</summary>
        public static int SignedPitch(int pitch) => (short)(ushort)(pitch & 0xffff);

        /// <summary>Clamps a signed aim pitch to ±<see cref="MaxPitch"/>.</summary>
        public static int ClampPitch(int pitch) => pitch > MaxPitch ? MaxPitch : pitch < -MaxPitch ? -MaxPitch : pitch;
    }
}
