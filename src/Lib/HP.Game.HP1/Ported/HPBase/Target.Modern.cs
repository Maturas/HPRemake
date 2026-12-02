using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2.6): the reticle aimed by the
    /// crosshair ray instead of HPBase.Target.seeking.setTarget's yaw-plus-TargetPitch line and auto-target. The ray starts
    /// at Harry's shoulder pivot along his view rotation (the presentation camera looks along the same line). The
    /// original's validity rules are kept: the line stops at the level or the first projectile target / blocking actor;
    /// only a projectile target (bProjTarget) is a victim; co-op partners are never targets. A narrow aim assist replaces
    /// baseHarry.ExtendTarget. The victim goes through the original's LockOn (spell choice, gesture glyph). The reticle and
    /// its glows are placed at the aim point and stay visible (K4; the presentation also draws a crosshair).
    /// </summary>
    public partial class Target
    {
        /// <summary>The aim point of the last modern update (tests, presentation evidence).</summary>
        [NonSnapshot] public Vector ModernAimPoint;

        bool IsOwnAimActor(Actor a, baseHarry p) =>
            a == p || a == this || a == TargetGlowObjRed || a == TargetGlowObjBlue || a.Owner == p || a is BaseCam || CoopTargets.IsCoopPartner(p, a);

        /// <summary>Not the original (modern controls): see the class summary. Called by seeking.setTarget.</summary>
        public void ModernSetTarget(baseHarry p)
        {
            // K4 (owner 2026-11-13): the reticle (the floating charm) and its glows stay visible at the aim point, as in the
            // original (HPBase.Target never hides them); they were hidden here behind the crosshair before.
            Victim = null;

            Vector pivot = p.ModernPivot();
            Vector dir = p.ModernAimDir();
            float range = (p.bExtendedTargetting ? 1024f : 512f) + ModernAim.ShoulderRight;
            Vector end = pivot + dir * range;
            Actor victim = null;
            bool blocked = false;
            Vector hitLoc = end;
            float hitDist = range;
            foreach (var h in TraceActors(end, pivot))
            {
                var a = h.Actor;
                if (IsOwnAimActor(a, p)) continue;
                if (a is LevelInfo || a.bProjTarget || a.bBlockActors)
                {
                    hitLoc = h.Location;
                    hitDist = VSize(h.Location - pivot);
                    blocked = true;
                    if (a.bProjTarget && !(a is LevelInfo)) victim = a;
                    break;
                }
            }
            if (victim == null) victim = ModernAimAssist(p, pivot, dir, Math.Min(range, hitDist));

            if (victim != null)
            {
                Victim = victim;
                var TargetArea = Victim.GetWorldCollisionBox(true);
                hitLoc = ((TargetArea.Max - TargetArea.Min) / 2f) + TargetArea.Min;
                float radius = victim.CollideType == ECollideType.CT_Box ? victim.CollisionWidth : victim.CollisionRadius;
                hitLoc = hitLoc - dir * (radius / 2f);
                MagicNatives.Targeted(Victim);
                LockOn(Victim);
            }
            else
            {
                SetTargetUnlock();
                TargetGlowObjRed?.SetTargetUnlock();
                TargetGlowObjBlue?.SetTargetUnlock();
                hitLoc -= dir;
                if (!blocked)
                {
                    SetFloatTarget();
                    TargetGlowObjRed?.SetFloatTarget();
                    TargetGlowObjBlue?.SetFloatTarget();
                }
            }
            ModernAimPoint = hitLoc;
            // SetLocation, not the original's MoveSmooth: the reticle must reach the aim point, not slide along walls.
            if (!SetLocation(hitLoc)) MoveSmooth(hitLoc - Location);
            TargetGlowObjRed?.SetLocation(hitLoc);
            TargetGlowObjBlue?.SetLocation(hitLoc);
        }

        /// <summary>
        /// Not the original (modern controls): the visible (not hidden, BSP line of sight) projectile target nearest in
        /// angle to the aim ray within ModernAim.AimAssistDegrees and closer than <paramref name="maxDist"/>; actor-list
        /// order breaks ties. Replaces baseHarry.ExtendTarget's ±4000-unit auto-target.
        /// </summary>
        Actor ModernAimAssist(baseHarry p, Vector pivot, Vector dir, float maxDist)
        {
            float bestCos = (float)Math.Cos(ModernAim.AimAssistDegrees * Math.PI / 180.0);
            Actor best = null;
            var list = XLevel.Actors;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                if (a == null || a.bDeleteMe || !a.bProjTarget || a.bHidden || IsOwnAimActor(a, p)) continue;
                Vector c = a.GetWorldCollisionBox(true).Center;
                Vector to = c - pivot;
                float d = VSize(to);
                if (d < 1f || d > maxDist + a.CollisionRadius) continue;
                float cos = Dot(to / d, dir);
                if (cos <= bestCos) continue;
                if (!FastTrace(c, pivot)) continue;
                bestCos = cos;
                best = a;
            }
            return best;
        }
    }
}
