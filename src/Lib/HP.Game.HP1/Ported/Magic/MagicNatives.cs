using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1
{
    /// <summary>
    /// Script helpers the spell/target/lesson ports need that are not Engine.Actor natives of HP.Sim (class defaults,
    /// the targeted() event, PlayerPawn.CameraToWorld, Sin). The trace/visibility/collision-box natives (Trace,
    /// FastTrace, TraceActors, VisibleActors, GetWorldCollisionBox) moved to HP.Sim's Actor (Engine/ActorTrace.cs) in
    /// the M3 finish (docs/specs/hp1-magic.md §7).
    /// </summary>
    public static class MagicNatives
    {
        static readonly Dictionary<Type, Actor> _defaults = new Dictionary<Type, Actor>();

        /// <summary>
        /// class'X'.default (the C# constructor defaults, which equal the original class defaults for spawned actors,
        /// docs/specs/sim-core.md §3). Read-only use; one cached instance per class.
        /// </summary>
        public static Actor ClassDefault(Type t)
        {
            lock (_defaults)
            {
                if (!_defaults.TryGetValue(t, out var a)) _defaults[t] = a = (Actor)Activator.CreateInstance(t);
                return a;
            }
        }

        /// <summary>
        /// Engine.Actor event targeted() (empty in Actor; HarryPotter.mrsnorris overrides it): calls the actor's
        /// "targeted" function when its class declares one (HP.Sim's Actor has no such event).
        /// </summary>
        public static void Targeted(Actor a)
        {
            var m = a?.GetType().GetMethod("targeted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.IgnoreCase, null, Type.EmptyTypes, null);
            m?.Invoke(a, null);
        }

        /// <summary>UnrealScript const Pi as a float.</summary>
        public const float Pi = 3.1415926535897932f;

        /// <summary>
        /// Engine.PlayerPawn.CameraToWorld(c): screen point (c.X, c.Y in -1..1) at c.Z units in front of the player's
        /// view, in world space: unproj = c.Z·Tan(FovAngle·Pi/360); w = (c.Z, c.X·unproj, c.Y·unproj) rotated by the view
        /// (PlayerCalcView: the ViewTarget's location/rotation when there is one, as in HarryPotter.Harry.PlayerCalcView).
        /// </summary>
        public static Vector CameraToWorld(PlayerPawn p, Vector c)
        {
            float unproj = c.Z * (float)Math.Tan(p.FovAngle * Pi / 360.0f);
            var w = new Vector(c.Z, c.X * unproj, c.Y * unproj);
            Vector camLoc = p.Location;
            Rotator camRot = p.ViewRotation;
            if (p.ViewTarget != null) { camLoc = p.ViewTarget.Location; camRot = p.ViewTarget.Rotation; }
            return UScript.Rot(w, camRot) + camLoc;
        }

        /// <summary>Core.Object.Sin (native: appSin of the float argument, stored as float).</summary>
        public static float Sin(float a) => (float)Math.Sin(a);

    }

}
