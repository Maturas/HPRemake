using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Wingardium Leviosa on props (M4.1): HPBase.baseProps.startLevitate and the levitating branch of
    /// HPBase.baseProps.Tick (work/hp1/src/HPBase/baseProps.uc), with Harry's side in baseHarry.Levitate.cs.
    ///
    /// A hit by spellLev on a bCanLevitate prop starts it: the prop rises 2 uu per tick (PHYS_Projectile, spinning at a
    /// random yaw rate) to orgloc.Z + levHeight while the first BaseCam goes to its cut state looking at it and rises
    /// with it; Harry is held in state wingspell. Then for levTime seconds the prop is steered on a circle around the
    /// camera: forward/back (mouse Y beyond ±10 or the move keys) changes the distance by 4 (60..400), left/right turns it
    /// by 100 yaw units; it wobbles more and more; a blocked trace bounces it back for 0.4 s (five bounces end the
    /// levitation). Time out, the cast or jump keys or the skip key end it: the prop sinks 4 uu per tick (towards a
    /// trigger it touches), Harry walks again, the camera returns to its standard state, and once it is at or below its
    /// start height (or no longer sinking) it falls.
    /// </summary>
    public partial class baseProps
    {
        /// <summary>
        /// Not the original (co-op, owner decision 2026-11-19, docs/specs/coop-rules.md §7 — replaces the AD1
        /// "Levitation" player-1-only section): the Harry who cast this levitation and controls it. Any player may
        /// levitate; the first caster owns the prop until it is down (another Harry's Wingardium does not take), steers it
        /// with his own input and camera, and the other players neither spectate nor collide with it. With one player it
        /// is always the original's playerHarry, so nothing changes. Null while the prop does not levitate.
        /// </summary>
        public baseHarry LevCaster;

        /// <summary>The Harry the levitation code addresses: the original's playerHarry, or the co-op caster.</summary>
        baseHarry LevHarry => LevCaster ?? PlayerHarry;

        /// <summary>A co-op partner (not player 1) controls this levitation (co-op 2026-11-19).</summary>
        bool CoopPartnerLevitates => LevCaster != null && LevCaster != PlayerHarry && LevCaster.PlayerIndex >= 1;

        /// <summary>
        /// The centre the prop is steered around: the original's camera (the first BaseCam, or the partner's own camera);
        /// co-op only: a partner without a camera of his own steers around himself rather than taking player 1's camera.
        /// </summary>
        Actor LevPivot => Cam != null ? Cam : (CoopPartnerLevitates ? LevCaster : null);

        /// <summary>
        /// Co-op (not the original, 2026-11-19): the Harry a Wingardium hit acts for — a co-op partner (PlayerIndex ≥ 1)
        /// who cast it, otherwise the original's playerHarry.
        /// </summary>
        baseHarry LevCasterOf(baseSpell spell) =>
            spell?.Instigator is baseHarry h && h != PlayerHarry && h.PlayerIndex >= 1 ? h : PlayerHarry;

        /// <summary>
        /// Co-op (not the original, 2026-11-19): while levitating, the prop and every player pawn other than its caster
        /// pass through each other (no block, no touch, no trace hit). With one player there is no other player pawn.
        /// </summary>
        public override bool CoopIgnoresCollision(Actor other) =>
            bIsLevitating && LevCaster != null && other != LevCaster && other is PlayerPawn p && p.PlayerIndex >= 0;

        /// <summary>
        /// HPBase.baseProps.startLevitate (see the class summary). Accessed-none cases of the original (no camera, no
        /// cast spell) are no-ops here.
        /// </summary>
        public virtual void startLevitate()
        {
            if (bIsLevitating) return; // already levitating
            if (LevCaster == null) LevCaster = PlayerHarry; // co-op 2026-11-19 (TakeSpellEffect sets a partner caster)
            var harry = LevHarry;
            stoppedLev = false;
            if (harry != null) harry.bSkipKeyPressed = false;
            levDestZ = orgloc.Z + levHeight;
            wingwobble = 0f;
            wobblePlus = 15f / levTime;
            Cam = null;
            if (CoopPartnerLevitates)
            {
                // Not the original (co-op 2026-11-19): a partner's levitation drives his own camera (the Unity host's
                // per-player BaseCam, P = him); without one, none (LevPivot) — player 1's camera is left alone.
                if (harry.Cam != null && !harry.Cam.bDeleteMe && harry.Cam.P == harry) Cam = harry.Cam;
            }
            else foreach (var c in AllActors<BaseCam>()) { Cam = c; break; }
            SetPhysics(EPhysics.PHYS_Projectile);
            var rr = RotationRate;
            rr.Yaw = Int(7500f * FRand());
            RotationRate = rr;
            bFixedRotationDir = true;
            bIsLevitating = true;
            if (Cam != null)
            {
                Cam.GotoState("cutstate");
                Cam.PositionActor = null;
                Cam.DirectionActor = this;
            }
            Vector vect = Location; vect.Z = 0f;
            Vector vect2 = LocationOf(LevPivot); vect2.Z = 0f;
            Vector dir = Normal(vect - vect2);
            rotv = ToRotator(dir);
            rotv.Yaw = -rotv.Yaw;
            Dist = VSize(LocationOf(LevPivot) - Location);
            curlevTime = levTime;
            // Co-op (owner 2026-11-19): no player-1-only section any more — the other players keep playing.
            harry?.forceHarrywing(this);
            eVulnerableToSpell = ESpellType.SPELL_WingSustain;
            var fly = LastSpellFlyFX();
            levParSize = fly != null ? fly.SizeWidth.Base : 0f;
            wingYaw = 50f;
            PlaySound("HPSounds.magic_sfx.levitate_loop", SoundSlot.Interact);
            harry?.ClientMessage("starting sound");
            if (ShadowClass != null) Shadow = Spawn(ShadowClass, this);
        }

        /// <summary>basewand(playerharry.weapon).lastcastedspell.flyParticleEffect (null where the original reads None; co-op: the caster's wand).</summary>
        HP.Game.HP1.Engine.ParticleFX LastSpellFlyFX()
        {
            var spell = (LevHarry?.Weapon as baseWand)?.LastCastedSpell;
            if (spell == null || spell.bDeleteMe) return null;
            var fx = spell.flyParticleEffect;
            return fx != null && !fx.bDeleteMe ? fx : null;
        }

        /// <summary>The levitating branch of HPBase.baseProps.Tick (called last in Tick while bIsLevitating).</summary>
        void LevitateTick(float delta)
        {
            Vector vect, vect2, dir, oldloc;
            Rotator trot;
            var cam = Cam;
            var harry = LevHarry; // co-op 2026-11-19: the caster (one player: playerHarry)
            var pivot = LevPivot; // the camera (co-op partner without one: himself)
            if (CoopPartnerLevitates && harry.bDeleteMe)
            {
                // Co-op (not the original): the caster left the session — the prop comes down on its own.
                harry = null;
                pivot = Cam;
                bStopLevitating = true;
            }
            if (curlevTime > 0f && !bStopLevitating && Location.Z < levDestZ)
            {
                // Rising: straight up 2 per tick (normal(0,0,0.4)); stuck (moved < 0.3) → this is the top.
                vect = Normal(new Vector(0f, 0f, 0.4f));
                vect2 = Location;
                Move(vect * 2f);
                if (VSize(vect2 - Location) < 0.3f) levDestZ = Location.Z;
                if (cam != null)
                {
                    vect2 = cam.Location;
                    vect2.Z = vect2.Z + 3.0f;
                    cam.SetLocation(vect2);
                }
                return;
            }

            vect = Vector.Zero;
            if (bouncetime > 0f)
            {
                Dist = Dist + olddist;
                rotv.Yaw = Int(rotv.Yaw + prevYawdir);
                bouncetime = bouncetime - delta;
            }
            else if (harry != null)
            {
                if (harry.SmoothMouseY > 10f || harry.aForMove > 0f)
                {
                    olddist = -4f;
                    Dist = Dist + 4f;
                }
                if (harry.SmoothMouseY < -10f || harry.aForMove < 0f)
                {
                    olddist = +4f;
                    Dist = Dist - 4f;
                }
                wingYaw = 100f;
                if (harry.SmoothMouseX > 10f || harry.aSideMove > 0f)
                {
                    oldYaw = rotv.Yaw;
                    rotv.Yaw = Int(rotv.Yaw - wingYaw);
                    prevYawdir = 20f;
                }
                if (harry.SmoothMouseX < -10f || harry.aSideMove < 0f)
                {
                    oldYaw = rotv.Yaw;
                    rotv.Yaw = Int(rotv.Yaw + wingYaw);
                    prevYawdir = -20f;
                }
            }
            var fly = LastSpellFlyFX();
            if (fly != null)
            {
                fly.SizeWidth.Base = levParSize * (curlevTime / levTime);
                fly.SizeLength.Base = levParSize * (curlevTime / levTime);
            }
            if (Dist < 60f) Dist = 60f;
            if (Dist > 400f) Dist = 400f;

            dir = Rot(new Vector(Dist, 0f, 0f), rotv);
            Vector camLoc = LocationOf(pivot);
            dir.X = camLoc.X + dir.X;
            dir.Y = camLoc.Y - dir.Y;
            dir.Z = Location.Z;
            vect = dir - Location;
            curlevTime = curlevTime - delta;

            if (bStopLevitating)
            {
                if (!stoppedLev)
                {
                    stoppedLev = true;
                    StopSound("HPSounds.magic_sfx.levitate_loop", SoundSlot.Interact);
                    PlaySound("HPSounds.magic_sfx.levitate_end");
                }
                harry?.freeHarry();
                cam?.GotoState("standardstate");
                vect = new Vector(0f, 0f, -0.40f);
                trot = Rotation;
                if (trot.Pitch < 0)
                {
                    trot.Pitch = trot.Pitch + 1000;
                    if (trot.Pitch > 0) trot.Pitch = 0;
                }
                if (trot.Pitch > 0)
                {
                    trot.Pitch = trot.Pitch - 1000;
                    if (trot.Pitch < 0) trot.Pitch = 0;
                }
                trot.Roll = trot.Pitch;
                SetRotation(trot);
                if (touchingAct != null && !touchingAct.bDeleteMe && touchingAct.IsA("trigger"))
                    vect = touchingAct.Location - Location;
                oldloc = Location;
                Move(Normal(vect) * 4f);
                if ((Location.Z <= orgloc.Z) || (oldloc.Z - Location.Z < 2f))
                {
                    eVulnerableToSpell = ESpellType.SPELL_WingardiumLeviosa;
                    bIsLevitating = false;
                    bStopLevitating = false;
                    SetPhysics(EPhysics.PHYS_Falling);
                    if (Shadow != null && !Shadow.bDeleteMe) Shadow.Destroy();
                }
                return;
            }
            if (curlevTime < 0f)
            {
                bStopLevitating = true;
                return;
            }

            float wob = wingwobble * MagicNatives.Sin(8.0f * Level.TimeSeconds);
            trot = Rotation;
            trot.Pitch = Int(wob * 100f);
            trot.Roll = Int(wob * 100f);
            SetRotation(trot);
            wingwobble = wingwobble + (wobblePlus * delta);

            if (bouncetime > 0f)
            {
                Move(vect * delta);
                return;
            }
            if (Trace(out vect2, out oldloc, Location + ((vect * delta) * 50f)) == null)
            {
                Move(vect * delta);
                if ((VSize(vect) * delta) > 20f)
                {
                    harry?.ClientMessage("stuck " + VSize(vect).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture));
                    vect = Location; vect.Z = 0f;
                    vect2 = camLoc; vect2.Z = 0f;
                    dir = Normal(vect - vect2);
                    rotv = ToRotator(dir);
                    rotv.Yaw = -rotv.Yaw;
                    Dist = VSize(camLoc - Location);
                }
                realmove = 0;
            }
            else
            {
                if (realmove != 0)
                {
                    if (realmove == 1) prevYawdir = -prevYawdir;
                    if (realmove == 2)
                    {
                        olddist = -olddist;
                        prevYawdir = -prevYawdir;
                    }
                    if (realmove == 3) prevYawdir = -prevYawdir;
                    if (realmove == 4)
                    {
                        vect = Location; vect.Z = 0f;
                        vect2 = camLoc; vect2.Z = 0f;
                        dir = Normal(vect - vect2);
                        rotv = ToRotator(dir);
                        rotv.Yaw = -rotv.Yaw;
                        Dist = VSize(camLoc - Location);
                        bouncetime = 0f;
                    }
                    if (realmove > 4)
                    {
                        bStopLevitating = true;
                        realmove = 0;
                    }
                }
                bouncetime = 0.4f;
                realmove = realmove + 1;
            }
        }

        /// <summary>Not the original (co-op 2026-11-19): forgets the caster once the prop no longer levitates.</summary>
        void EndLevitationCoop()
        {
            if (LevCaster != null && !bIsLevitating) LevCaster = null;
        }
    }
}
