using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.Target (work/hp1/src/HPBase/Target.uc): the aiming reticle Harry spawns while the cast
    /// button is held (Harry.makeTarget). Each tick (seeking.setTarget) it traces 512 units along Harry's yaw at
    /// TargetPitch (mouse Y / forward input moves the pitch, -8000..12000); the first projectile target or blocking
    /// actor on the line, else the nearest visible projectile target within ±4000 of the aim (baseHarry.ExtendTarget),
    /// becomes the victim if it is a projectile target: the wand then picks the spell the victim is vulnerable to, and
    /// the spell's gesture shape is drawn on it. The reticle (itself a particle system) and two glows move there.
    /// </summary>
    public partial class Target
    {
        public const string LimitOnlineAimParticlesOption = "hp1.online.limitAimParticles";
        const float OnlineAimRate = 240f;
        /// <summary>HPBase.Target.Destroyed: the glows go, the effect stops.</summary>
        public override void Global_Destroyed()
        {
            TargetGlowObjRed?.Destroy();
            TargetGlowObjBlue?.Destroy();
            StopEffect();
            base.Global_Destroyed();
        }

        /// <summary>
        /// HPBase.Target.DrawSpellFX: the spell's gesture particle system (curSpell.GestureParticleEffectClass) on the
        /// near side of the target (half its depth towards Harry), facing Harry's yaw, scaled to the target width;
        /// it does not emit (ParticlesMax 0) until the cast.
        /// </summary>
        public virtual void DrawSpellFX(Vector HitLocation, float TargetSize, float TargetDepth)
        {
            StartSound();
            Vector SpellLoc = HitLocation - Rot(new Vector(TargetDepth / 2f, 0f, 0f), P.Rotation);
            var wand = P.Weapon as baseWand;
            var cls = wand?.curSpell != null ? ((baseSpell)MagicNatives.ClassDefault(wand.curSpell)).GestureParticleEffectClass : null;
            Winfx = cls != null && Victim != null ? (ParticleFX)Victim.Spawn(cls, null, default, SpellLoc) : null;
            if (Winfx == null) return; // accessed none in the original: no effect
            Winfx.SetRotation(P.Rotation);
            Winfx.DrawScale = TargetSize;
            Winfx.Pattern = SpellGesture;
            Winfx.Period.Base = 0f;
            Winfx.Period.Rand = 1f;
            Winfx.ParticlesMax = 0;
            // Sustained lock effects compete for the same frame time in online co-op.
            if (FXVisible && XLevel.HasOption(LimitOnlineAimParticlesOption))
            {
                var rate = Winfx.ParticlesPerSec;
                float peak = rate.Base + System.Math.Max(0f, rate.Rand);
                if (peak > OnlineAimRate)
                {
                    float scale = OnlineAimRate / peak;
                    Winfx.ParticlesPerSec.Base *= scale;
                    Winfx.ParticlesPerSec.Rand *= scale;
                }
            }
        }

        /// <summary>HPBase.Target.StartSound: target lock start (SLOT_Misc) and its loop (SLOT_Interact).</summary>
        public virtual void StartSound()
        {
            PlaySound("HPSounds.magic_sfx.pickups.spell_target_nl3", SoundSlot.Misc);
            PlaySound("HPSounds.magic_sfx.pickups.spell_targetloop", SoundSlot.Interact);
        }

        /// <summary>HPBase.Target.StopEffect: hide the gesture effect; "off target" sound; stop the loop.</summary>
        public virtual void StopEffect()
        {
            if (FXVisible)
            {
                FXVisible = false;
                Winfx?.Shutdown();
            }
            PlaySound("HPSounds.magic_sfx.pickups.spell_off_target3", SoundSlot.Misc);
            StopSound("HPSounds.magic_sfx.pickups.spell_targetloop", SoundSlot.Interact);
        }

        /// <summary>HPBase.Target auto state seeking.</summary>
        public partial class seeking
        {
            /// <summary>
            /// HPBase.Target.seeking.startup: find Harry (first player baseHarry; co-op: the Harry that spawned the
            /// target, see Harry.makeTarget), initial pitch towards Harry's head height as seen from the camera (or a
            /// random error in the boss camera), two glows (red, cyan), effect off.
            /// </summary>
            public override void startup(Target self)
            {
                if (self.P == null)
                {
                    foreach (var h in self.AllActors<baseHarry>())
                        if (h.bIsPlayer && (Actor)h != self) { self.P = h; break; }
                }
                var p = self.P;
                self.TargetCounter = 0;
                self.bNoMove = true;
                if (p.bTargettingError && p.Cam != null && p.Cam.IsInState("bossstate"))
                {
                    self.TargetPitch = self.Rand(8000) - 4000;
                    self.TargetYaw = self.Rand(4000) - 2000;
                }
                else
                {
                    Vector PivotPoint = p.Location;
                    if (p.Cam != null) PivotPoint.Z += p.Cam.CameraHeight;
                    Vector TraceEnd = Normal(PivotPoint - (p.Cam != null ? p.Cam.Location : p.Location));
                    Rotator TargetRotation = ToRotator(TraceEnd);
                    self.TargetPitch = TargetRotation.Pitch;
                    self.TargetYaw = 0;
                }
                self.TargetGlowObjRed = (TargetGlow)self.Spawn(typeof(TargetGlow), null, default, self.Location);
                self.TargetGlowObjRed?.SetColour(255, 0, 0);
                self.TargetGlowObjBlue = (TargetGlow)self.Spawn(typeof(TargetGlow), null, default, self.Location);
                self.TargetGlowObjBlue?.SetColour(0, 255, 255);
                self.StopEffect();
            }

            /// <summary>HPBase.Target.seeking.Touch: nothing.</summary>
            public override void Touch(Actor self, Actor Other) { }

            /// <summary>HPBase.Target.seeking.HitWall: nothing.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            /// <summary>HPBase.Target.seeking.Tick: setTarget.</summary>
            public override void Tick(Actor a, float DeltaTime) => ((Target)a).setTarget(DeltaTime);

            /// <summary>HPBase.Target.seeking.setTarget (see the class summary). The HUD debug strings are not kept.</summary>
            public override void setTarget(Target self, float deltatime)
            {
                var p = self.P;
                if (p == null) return;
                self.ColorStart.Base.R = 13; self.ColorStart.Base.G = 108; self.ColorStart.Base.B = 2;
                self.ColorEnd.Base.R = 0; self.ColorEnd.Base.G = 0; self.ColorEnd.Base.B = 0;
                // Not the original (modern controls, owner 2026-11-13): aimed by the crosshair ray (Target.Modern.cs).
                if (p.ModernActive) { self.ModernSetTarget(p); return; }
                self.Victim = null;
                if (p.aForMove == 0f) self.bNoMove = false;
                if (!p.bLockedOnTarget) self.TargetYaw = 0;
                else
                {
                    if (p.SmoothMouseX > 256f && self.TargetYaw < 16384) self.TargetYaw += 128;
                    if (p.SmoothMouseX < -256f && self.TargetYaw > -16384) self.TargetYaw -= 128;
                }
                if (p.SmoothMouseY > 256f && self.TargetPitch < 12000) self.TargetPitch = Int(self.TargetPitch + p.SmoothMouseY / 8f);
                if (p.aForMove > 64f && self.TargetPitch < 12000 && !self.bNoMove) self.TargetPitch += 256;
                if (p.SmoothMouseY < -256f && self.TargetPitch > -8000) self.TargetPitch = Int(self.TargetPitch + p.SmoothMouseY / 8f);
                if (p.aForMove < -64f && self.TargetPitch > -8000 && !self.bNoMove) self.TargetPitch -= 256;
                if (self.TargetPitch < -8000) self.TargetPitch = -8000;
                else if (self.TargetPitch > 12000) self.TargetPitch = 12000;

                Rotator TargetRot = p.Rotation;
                TargetRot.Pitch = self.TargetPitch;
                TargetRot.Yaw = TargetRot.Yaw + self.TargetYaw;
                Vector TraceStart = p.Location;
                Vector TraceEnd = ToVector(TargetRot);
                Vector Cushion = TraceEnd;
                TraceEnd = p.bExtendedTargetting ? TraceEnd * 1024f : TraceEnd * 512f;
                TraceEnd = TraceEnd + p.Location;

                Actor PossibleVictim = null;
                Vector HitLocation = Vector.Zero;
                foreach (var h in self.TraceActors(TraceEnd, TraceStart))
                {
                    // Not the original (co-op, owner 2026-11-13): another player's Harry is not a spell target; the
                    // line passes through it. Single player: no other player Harry exists.
                    if (CoopTargets.IsCoopPartner(p, h.Actor)) continue;
                    if (h.Actor.bProjTarget || h.Actor.bBlockActors)
                    {
                        PossibleVictim = h.Actor;
                        HitLocation = h.Location;
                        break;
                    }
                }
                if (PossibleVictim == null)
                {
                    PossibleVictim = p.ExtendTarget();
                    if (PossibleVictim == null) PossibleVictim = self.Trace(out HitLocation, out _, TraceEnd, TraceStart, self.bCollideActors);
                    // Not the original (co-op, owner 2026-11-13): a partner Harry stopping the fallback trace is no victim.
                    if (CoopTargets.IsCoopPartner(p, PossibleVictim)) { PossibleVictim = null; HitLocation = Vector.Zero; }
                }
                if (PossibleVictim != null)
                {
                    if (PossibleVictim.bProjTarget)
                    {
                        self.Victim = PossibleVictim;
                        var TargetArea = self.Victim.GetWorldCollisionBox(true);
                        HitLocation = ((TargetArea.Max - TargetArea.Min) / 2f) + TargetArea.Min;
                        float radius = PossibleVictim.CollideType == ECollideType.CT_Box ? PossibleVictim.CollisionWidth : PossibleVictim.CollisionRadius;
                        Cushion = Cushion * (radius / 2f);
                        HitLocation = HitLocation - Cushion;
                        MagicNatives.Targeted(self.Victim);
                        self.LockOn(self.Victim);
                    }
                    else
                    {
                        self.SetTargetUnlock();
                        self.TargetGlowObjRed?.SetTargetUnlock();
                        self.TargetGlowObjBlue?.SetTargetUnlock();
                        HitLocation -= Cushion;
                    }
                }
                else
                {
                    self.SetTargetUnlock();
                    self.TargetGlowObjRed?.SetTargetUnlock();
                    self.TargetGlowObjBlue?.SetTargetUnlock();
                    HitLocation = TraceEnd;
                    HitLocation -= Cushion;
                    self.SetFloatTarget();
                    self.TargetGlowObjRed?.SetFloatTarget();
                    self.TargetGlowObjBlue?.SetFloatTarget();
                }
                self.MoveSmooth(HitLocation - self.Location);
                if (self.TargetGlowObjRed != null) self.TargetGlowObjRed.MoveSmooth(HitLocation - self.TargetGlowObjRed.Location);
                if (self.TargetGlowObjBlue != null) self.TargetGlowObjBlue.MoveSmooth(HitLocation - self.TargetGlowObjBlue.Location);
            }

            /// <summary>
            /// HPBase.Target.seeking.LockOn: the reticle and glows wrap the target's box (width/height scaled by
            /// SizeModifier); the wand chooses the victim's spell; the spell's gesture is drawn once (characters only
            /// when bGestureOnTargeting, otherwise remembered for EndState).
            /// </summary>
            public override void LockOn(Target self, Actor TargetActor)
            {
                var TargetArea = TargetActor.GetWorldCollisionBox(true);
                Vector TargetCentre = ((TargetArea.Max - TargetArea.Min) / 2f) + TargetArea.Min + TargetActor.CentreOffset;
                float fTargetWidth = Abs(TargetArea.Max.Y - TargetArea.Min.Y) * TargetActor.SizeModifier;
                float fTargetHeight = Abs(TargetArea.Max.Z - TargetArea.Min.Z) * TargetActor.SizeModifier;
                float fTargetDepth = Abs(TargetArea.Max.X - TargetArea.Min.X);
                self.SetTargetLock(fTargetWidth, fTargetHeight, fTargetDepth);
                self.TargetGlowObjRed?.SetTargetLock(fTargetWidth, fTargetHeight, fTargetDepth);
                self.TargetGlowObjBlue?.SetTargetLock(fTargetWidth, fTargetHeight, fTargetDepth);
                var wand = self.P.Weapon as baseWand;
                wand?.ChooseSpell(self.Victim.eVulnerableToSpell);
                if (wand?.curSpell != null && wand.curSpell != typeof(spelldud))
                    self.SpellGesture = ((baseSpell)MagicNatives.ClassDefault(wand.curSpell)).Gesture;
                if (!self.FXVisible)
                {
                    if (self.Victim is baseChar ch)
                    {
                        if (ch.bGestureOnTargeting)
                        {
                            self.FXVisible = true;
                            self.DrawSpellFX(TargetCentre, fTargetWidth, fTargetDepth);
                        }
                        else
                        {
                            self.TargetHitLocation = TargetCentre;
                            self.TargetSize = fTargetWidth;
                        }
                    }
                    else
                    {
                        self.FXVisible = true;
                        self.DrawSpellFX(TargetCentre, fTargetWidth, fTargetDepth);
                    }
                }
            }

            /// <summary>HPBase.Target.seeking.RotateSpellFX: +128 yaw (unused).</summary>
            public override void RotateSpellFX(Target self)
            {
                if (self.Winfx == null) return;
                var r = self.Winfx.Rotation;
                r.Yaw += 128;
                self.Winfx.SetRotation(r);
            }

            /// <summary>HPBase.Target.seeking.SetFloatTarget.</summary>
            public override void SetFloatTarget(Target self)
            {
                self.SourceWidth.Base = 50f; self.SourceHeight.Base = 50f; self.SourceDepth.Base = 50f;
            }

            /// <summary>HPBase.Target.seeking.SetHitTarget: nothing.</summary>
            public override void SetHitTarget(Target self) { }

            /// <summary>HPBase.Target.seeking.SetTargetLock: yellow sparkles over the target's box.</summary>
            public override void SetTargetLock(Target self, float TargetWidth, float TargetHeight, float TargetDepth)
            {
                self.ParticlesPerSec.Base = 10f;
                self.SourceWidth.Base = TargetWidth; self.SourceHeight.Base = TargetHeight; self.SourceDepth.Base = TargetDepth;
                self.AngularSpreadWidth.Base = 2f; self.AngularSpreadHeight.Base = 2f;
                self.Speed.Base = 2f; self.Lifetime.Base = 2f;
                self.ColorStart.Base.R = 255; self.ColorStart.Base.G = 255; self.ColorStart.Base.B = 0;
                self.ColorEnd.Base.R = 255; self.ColorEnd.Base.G = 255; self.ColorEnd.Base.B = 0;
                self.SizeWidth.Base = 2f; self.SizeWidth.Rand = 10f; self.SizeLength.Base = 2f; self.SizeLength.Rand = 10f;
                self.SizeEndScale.Base = -0.5f;
                self.SpinRate.Base = 0.5f; self.SpinRate.Rand = 10f;
                self.Attraction.X = 10f; self.Attraction.Y = 10f;
                self.ParticlesAlive = 5;
                self.bRotateToDesired = true;
            }

            /// <summary>HPBase.Target.seeking.SetTargetUnlockStatic (unused).</summary>
            public override void SetTargetUnlockStatic(Target self)
            {
                self.ParticlesPerSec.Base = 20f;
                self.SourceWidth.Base = 3f; self.SourceHeight.Base = 3f; self.SourceDepth.Base = 3f;
                self.Speed.Base = 0f; self.Lifetime.Base = 0.3f;
                self.ColorStart.Base.R = 13; self.ColorStart.Base.G = 108; self.ColorStart.Base.B = 2;
                self.ColorEnd.Base.R = 0; self.ColorEnd.Base.B = 0;
                self.SizeWidth.Base = 32f; self.SizeLength.Base = 32f;
                self.SizeEndScale.Base = 0.75f;
                self.SpinRate.Base = 4f; self.SpinRate.Rand = -8f;
                self.ParticlesAlive = 10;
            }

            /// <summary>HPBase.Target.seeking.SetTargetUnlock: free-floating yellow sparkles; stops the gesture effect.</summary>
            public override void SetTargetUnlock(Target self)
            {
                self.ParticlesPerSec.Base = 20f;
                self.SourceWidth.Base = 10f; self.SourceHeight.Base = 10f; self.SourceDepth.Base = 10f;
                self.AngularSpreadWidth.Base = 2f; self.AngularSpreadHeight.Base = 2f;
                self.Speed.Base = 5f; self.Lifetime.Base = 2f;
                self.ColorStart.Base.R = 255; self.ColorStart.Base.G = 255; self.ColorStart.Base.B = 0;
                self.ColorEnd.Base.R = 255; self.ColorEnd.Base.G = 255; self.ColorEnd.Base.B = 0;
                self.SizeWidth.Base = 2f; self.SizeWidth.Rand = 10f; self.SizeLength.Base = 2f; self.SizeLength.Rand = 10f;
                self.SizeEndScale.Base = -0.5f;
                self.SpinRate.Base = 1f; self.SpinRate.Rand = 20f;
                self.Attraction.X = 10f; self.Attraction.Y = 10f;
                self.ParticlesAlive = 10;
                self.bRotateToDesired = true;
                self.StopEffect();
            }

            /// <summary>HPBase.Target.seeking.BeginState: reset the circle, lockTime 0, startup.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Target)a;
                self.circle = new Rotator(0, 0, 0);
                self.lockTime = 0f;
                self.startup();
            }

            /// <summary>
            /// HPBase.Target.seeking.EndState: stop the effect; for a character target without bGestureOnTargeting the
            /// gesture is drawn now (at the remembered point, 200 particles).
            /// </summary>
            public override void EndState(Actor a)
            {
                var self = (Target)a;
                if (self.FXVisible) self.StopEffect();
                else if (self.Victim is baseChar ch && !ch.bGestureOnTargeting)
                {
                    self.DrawSpellFX(self.TargetHitLocation, self.TargetSize, self.TargetSize);
                    if (self.Winfx != null) self.Winfx.ParticlesMax = 200;
                }
            }
        }
    }
}

namespace HP.Game.HP1.HPParticle
{
    /// <summary>Hand port of HPParticle.TargetGlow: the coloured glows around the aiming reticle.</summary>
    public partial class TargetGlow
    {
        /// <summary>HPParticle.TargetGlow.SetTargetLock.</summary>
        public virtual void SetTargetLock(float TargetWidth, float TargetHeight, float TargetDepth)
        {
            ParticlesPerSec.Base = 10f;
            SourceWidth.Base = TargetWidth; SourceHeight.Base = TargetHeight; SourceDepth.Base = TargetDepth;
            AngularSpreadWidth.Base = 2f; AngularSpreadHeight.Base = 2f;
            Speed.Base = 2f; Lifetime.Base = 2f;
            SizeWidth.Base = 2f; SizeWidth.Rand = 10f; SizeLength.Base = 2f; SizeLength.Rand = 10f;
            SizeEndScale.Base = -0.5f;
            SpinRate.Base = 0.5f; SpinRate.Rand = 10f;
            Attraction.X = 10f; Attraction.Y = 10f;
            ParticlesAlive = 5;
            bRotateToDesired = true;
            SetColour(RComp, GComp, BComp);
        }

        /// <summary>HPParticle.TargetGlow.SetTargetUnlock.</summary>
        public virtual void SetTargetUnlock()
        {
            ParticlesPerSec.Base = 20f;
            SourceWidth.Base = 10f; SourceHeight.Base = 10f; SourceDepth.Base = 10f;
            AngularSpreadWidth.Base = 2f; AngularSpreadHeight.Base = 2f;
            Speed.Base = 5f; Lifetime.Base = 2f;
            SizeWidth.Base = 2f; SizeWidth.Rand = 10f; SizeLength.Base = 2f; SizeLength.Rand = 10f;
            SizeEndScale.Base = -0.5f;
            SpinRate.Base = 1f; SpinRate.Rand = 20f;
            Attraction.X = 10f; Attraction.Y = 10f;
            ParticlesAlive = 10;
            bRotateToDesired = true;
            SetColour(RComp, GComp, BComp);
        }

        /// <summary>HPParticle.TargetGlow.SetFloatTarget.</summary>
        public virtual void SetFloatTarget() { SourceWidth.Base = 50f; SourceHeight.Base = 50f; SourceDepth.Base = 50f; }

        /// <summary>HPParticle.TargetGlow.SetHitTarget: nothing.</summary>
        public virtual void SetHitTarget() { }

        /// <summary>HPParticle.TargetGlow.SetColour: start and end colour.</summary>
        public virtual void SetColour(int RedComp, int GreenComp, int BlueComp)
        {
            RComp = RedComp; GComp = GreenComp; BComp = BlueComp;
            ColorStart.Base.R = (byte)RedComp; ColorStart.Base.G = (byte)GreenComp; ColorStart.Base.B = (byte)BlueComp;
            ColorEnd.Base.R = (byte)RedComp; ColorEnd.Base.G = (byte)GreenComp; ColorEnd.Base.B = (byte)BlueComp;
        }
    }
}
