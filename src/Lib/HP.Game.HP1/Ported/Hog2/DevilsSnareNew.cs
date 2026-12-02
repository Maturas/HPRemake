using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.DevilsSnareNew (work/hp1/src/Hog2/DevilsSnareNew.uc), the Devil's Snare tendrils on Lev5_Snare
    /// (M4.5): triggered they grow and recede in a loop (a growth fast or slow by GrowFast's draws), four tendril bones
    /// hurt Harry every ~0.2 s while the plant is out, the plant turns toward Harry within ±DegreeRotateRange, Incendio
    /// on the head target makes a growing snare recede. Sound names follow the shipped package's imports
    /// (HPSounds.Hub5_sfx; the source's critters_sfx paths do not exist in Hog2.u).
    /// Co-op (M4.5 §0.1): the tendrils hurt any player Harry and the plant turns toward the nearest one.
    /// </summary>
    public partial class DevilsSnareNew
    {
        /// <summary>
        /// Hog2.DevilsSnareNew.PreBeginPlay: baseChar's, a repeating timer of 0.19–0.21 s, the four tendril bone names,
        /// the yaw range, the original yaw, the head target (owned by the snare), the first ambient sound in 1–8 s.
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetTimer(RandRange(0.19f, 0.21f), true);
            BoneNames[0] = "TENT_Bone17";
            BoneNames[1] = "TENT_Bone21";
            BoneNames[2] = "TENT_Bone25";
            BoneNames[3] = "TENT_Bone27";
            RotateRange = DegreeRotateRange * 65536 / 360;
            OriginalYaw = Rotation.Yaw;
            if (bUseHeadTarget) _DevilsSnareHead = (DevilsSnareHead)Spawn(typeof(DevilsSnareHead), this);
            fAmbientSoundTimer = RandRange(1f, 8f);
        }

        /// <summary>
        /// Hog2.DevilsSnareNew.Timer: while growing past 0.4 or receding before 0.6 and not just after a hit, a tendril
        /// bone within 200 in height and Harry's radius + 20 (2D) of Harry hurts him (fDamageHarryAmount), 1.75 s without
        /// damage, the hit sounds, and the plant recedes. Not the original (co-op): each bone is tested against every
        /// player Harry (player 1 first); the first hit ends the check as in the original.
        /// </summary>
        public override void Global_Timer()
        {
            if (((IsInState("stateGrowing") && AnimFrame > 0.4f) || (IsInState("stateReceding") && AnimFrame < 1.0f - 0.4f))
                && NoDamageTimer == 0f)
            {
                var harrys = new List<baseHarry>(CoopTargets.PlayerHarrys(this));
                if (harrys.Count == 0 && PlayerHarry != null) harrys.Add(PlayerHarry);
                for (int i = 0; i < 4; i++)
                {
                    Vector v = BonePos(BoneNames[i]);
                    foreach (var h in harrys)
                    {
                        if (Abs(v.Z - h.Location.Z) < 200f && VSize2D(v - h.Location) < h.CollisionRadius + 20f)
                        {
                            h.TakeDamage(UMath.Ftol(fDamageHarryAmount), null, v, Vector.Zero, Name.None);
                            NoDamageTimer = 1.75f;
                            PlayHitHarrySfx();
                            if (!IsInState("stateReceding")) GotoState("stateReceding");
                            return;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Hog2.DevilsSnareNew.Tick: the no-damage timer runs down; the head target follows TENT_Bone25; growing: no
        /// blocking (and no projectile target) in the first quarter of the anim, then the head (or the plant) blocks and
        /// is a target; the plant turns toward Harry within ±RotateRange of its original yaw; an ambient grow sound every
        /// 4–12 s. Not the original (co-op): it turns toward the nearest player Harry.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            NoDamageTimer -= dtime;
            if (NoDamageTimer < 0f) NoDamageTimer = 0f;

            if (_DevilsSnareHead != null && !_DevilsSnareHead.bDeleteMe) _DevilsSnareHead.SetLocation(BonePos("TENT_Bone25"));

            if (IsInState("stateGrowing"))
            {
                if (AnimFrame < 0.25f)
                {
                    bProjTarget = false;
                    SetCollision(true, false, false);
                    if (bUseHeadTarget && _DevilsSnareHead != null)
                    {
                        _DevilsSnareHead.bProjTarget = false;
                        _DevilsSnareHead.SetCollision(true, false, false);
                    }
                }
                else
                {
                    if (bUseHeadTarget)
                    {
                        if (_DevilsSnareHead != null)
                        {
                            _DevilsSnareHead.bProjTarget = true;
                            _DevilsSnareHead.SetCollision(true, true, false);
                        }
                    }
                    else
                    {
                        bProjTarget = true;
                        SetCollision(true, true, false);
                    }
                }

                var target = CoopTargets.Nearest(this) ?? PlayerHarry;
                Rotator r = ToRotator(LocationOf(target) - Location);
                r.Pitch = 0;
                r.Roll = 0;
                int YawDiff = (r.Yaw - OriginalYaw) & 0xFFFF;
                if (YawDiff < 32768)
                {
                    if (YawDiff > RotateRange) r.Yaw = OriginalYaw + RotateRange;
                }
                else
                {
                    if (YawDiff < 0xFFFF - RotateRange) r.Yaw = OriginalYaw - RotateRange;
                }
                DesiredRotation = r;
            }

            fAmbientSoundTimer -= dtime;
            if (fAmbientSoundTimer <= 0f)
            {
                fAmbientSoundTimer = RandRange(4f, 12f);
                ObjRef snd = default;
                switch (Rand(2))
                {
                    case 0: snd = "HPSounds.Hub5_sfx.DS_grows1"; break;
                    case 1: snd = "HPSounds.Hub5_sfx.DS_grows2"; break;
                }
                float vol = RandRange(0.3f, 0.5f);
                PlaySound(snd, Hp1Slot.None, vol, false, null, RandRange(0.75f, 1.0f));
            }
        }

        /// <summary>Hog2.DevilsSnareNew.Trigger: inactive → active and growing; active → inactive, recede and freeze.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!bActive)
            {
                bActive = true;
                GotoState("stateGrowing");
            }
            else
            {
                bActive = false;
                bFreezeWhenDoneReceding = true;
                GotoState("stateReceding");
            }
        }

        /// <summary>
        /// Hog2.DevilsSnareNew.GrowFast: never the first time; else, when another snare with this tag (or this one) is
        /// growing fast, only at FRand &lt; 0.1; otherwise fast.
        /// </summary>
        public virtual bool GrowFast()
        {
            if (!bIgnoredFirstFastGrow)
            {
                bIgnoredFirstFastGrow = true;
                return false;
            }
            foreach (var a in AllActors<DevilsSnareNew>(Tag))
                if (a.bGrowingFast) return FRand() < 0.1f;
            return true;
        }

        /// <summary>Hog2.DevilsSnareNew.PlayHitSfx: one of DS_Hit_01..04 not equal to the last (Rand(4) until different).</summary>
        public virtual void PlayHitSfx()
        {
            int i;
            do { i = Rand(4); } while (i == iCurrentHitSfx);
            iCurrentHitSfx = i;
            ObjRef snd = default;
            switch (iCurrentHitSfx)
            {
                case 0: snd = "HPSounds.Hub5_sfx.DS_Hit_01"; break;
                case 1: snd = "HPSounds.Hub5_sfx.DS_Hit_02"; break;
                case 2: snd = "HPSounds.Hub5_sfx.DS_Hit_03"; break;
                case 3: snd = "HPSounds.Hub5_sfx.DS_Hit_04"; break;
            }
            float vol = RandRange(0.7f, 1.0f);
            PlaySound(snd, Hp1Slot.None, vol, false, null, RandRange(0.75f, 1.1f));
        }

        /// <summary>Hog2.DevilsSnareNew.PlayRecedeSfx: a muffled grow sound (Rand(2)), low pitch.</summary>
        public virtual void PlayRecedeSfx()
        {
            ObjRef snd = default;
            switch (Rand(2))
            {
                case 0: snd = "HPSounds.Hub5_sfx.DS_grows1"; break;
                case 1: snd = "HPSounds.Hub5_sfx.DS_grows2"; break;
            }
            float vol = RandRange(0.4f, 0.5f);
            PlaySound(snd, Hp1Slot.None, vol, false, null, RandRange(0.6f, 0.7f));
        }

        /// <summary>Hog2.DevilsSnareNew.PlayHitHarrySfx: DS_Hit_06/07 (Rand(2)) and DS_Hit_05_Long.</summary>
        public virtual void PlayHitHarrySfx()
        {
            ObjRef snd = default;
            switch (Rand(2))
            {
                case 0: snd = "HPSounds.Hub5_sfx.DS_Hit_06"; break;
                case 1: snd = "HPSounds.Hub5_sfx.DS_Hit_07"; break;
            }
            float vol = RandRange(0.8f, 1.0f);
            PlaySound(snd, Hp1Slot.None, vol, false, null, RandRange(0.9f, 1.1f));
            vol = RandRange(0.4f, 0.5f);
            PlaySound("HPSounds.Hub5_sfx.DS_Hit_05_Long", Hp1Slot.None, vol, false, null, RandRange(0.8f, 1.0f));
        }

        /// <summary>auto state Hog2.DevilsSnareNew.stateIdle.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.DevilsSnareNew.stateIdle code: 'grow' held at its first frame (AnimRate 0).</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0)
                {
                    a.PlayAnim("grow");
                    a.AnimRate = 0f;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.DevilsSnareNew.stateGrowing.</summary>
        public partial class stateGrowing
        {
            /// <summary>Hog2.DevilsSnareNew.stateGrowing.PlayHitSound: one of six hit sounds (Rand(6)).</summary>
            public override void PlayHitSound(DevilsSnareNew self)
            {
                switch (self.Rand(6))
                {
                    case 0: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_01"); break;
                    case 1: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_02"); break;
                    case 2: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_03"); break;
                    case 3: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_04"); break;
                    case 4: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_06"); break;
                    case 5: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_07"); break;
                }
            }

            /// <summary>Hog2.DevilsSnareNew.stateGrowing.HandleIncendioSpell: a hit sound, recede.</summary>
            public override void HandleIncendioSpell(baseChar self)
            {
                var s = (DevilsSnareNew)self;
                s.PlayHitSound();
                s.GotoState("stateReceding");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.DevilsSnareNew.stateGrowing code: fast or slow (GrowFast), 'grow' at that speed × RandRange(0.8, 1.2) ×
            /// the overall speed (tween 0.1), to its end, then recede.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DevilsSnareNew)a;
                switch (pc)
                {
                    case 0:
                        self.bGrowingFast = self.GrowFast();
                        if (self.bGrowingFast) self.PlayAnim("grow", self.fFastGrowSpeed * self.RandRange(0.8f, 1.2f) * self.fOverAllSnareSpeed, 0.1f);
                        else self.PlayAnim("grow", self.fSlowGrowSpeed * self.RandRange(0.8f, 1.2f) * self.fOverAllSnareSpeed, 0.1f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("stateReceding");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.DevilsSnareNew.stateReceding.</summary>
        public partial class stateReceding
        {
            /// <summary>Hog2.DevilsSnareNew.stateReceding.HandleIncendioSpell: only the hit sound.</summary>
            public override void HandleIncendioSpell(baseChar self) => ((DevilsSnareNew)self).PlayHitSfx();

            /// <summary>
            /// Hog2.DevilsSnareNew.stateReceding.PlayRecedingAnim: 'retract' at fRecedeSpeed × RandRange(0.8, 1.2) × the
            /// overall speed (tween 0.2), starting at the mirrored frame of the grow (1 − AnimFrame).
            /// </summary>
            public override void PlayRecedingAnim(DevilsSnareNew self)
            {
                float t = self.AnimFrame;
                self.PlayAnim("retract", self.fRecedeSpeed * self.RandRange(0.8f, 1.2f) * self.fOverAllSnareSpeed, 0.2f);
                self.AnimFrame = 1.0f - t;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.DevilsSnareNew.stateReceding code: the recede sound, not fast any more, not a target, no blocking (the
            /// head too), retract to the end; then idle when frozen, else grow again.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DevilsSnareNew)a;
                switch (pc)
                {
                    case 0:
                        self.PlayRecedeSfx();
                        self.bGrowingFast = false;
                        self.bProjTarget = false;
                        self.SetCollision(true, false, false);
                        if (self.bUseHeadTarget && self._DevilsSnareHead != null)
                        {
                            self._DevilsSnareHead.bProjTarget = false;
                            self._DevilsSnareHead.SetCollision(true, false, false);
                        }
                        self.PlayRecedingAnim();
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.bFreezeWhenDoneReceding) self.GotoState("stateIdle");
                        else self.GotoState("stateGrowing");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hog2.DevilsSnareHead: the Incendio target on a snare's tendril; passes the spell to its snare.</summary>
    public partial class DevilsSnareHead
    {
        /// <summary>Hog2.DevilsSnareHead.HandleIncendioSpell: the owner snare's.</summary>
        public override void Global_HandleIncendioSpell() => (Owner as DevilsSnareNew)?.HandleIncendioSpell();
    }

    /// <summary>
    /// Hand port of Hog2.SausageRollKidOnAStick (work/hp1/src/Hog2/SausageRollKidOnAStick.uc): Ron or Hermione caught in
    /// the snare on Lev5_Snare. Each Incendio on the head target moves the kid one idle anim along (Idle2..Idle6); at
    /// Idle6 the head target goes; when both kids are at Idle6 their Event fires (the exit) and the snares are told.
    /// </summary>
    public partial class SausageRollKidOnAStick
    {
        /// <summary>
        /// Hog2.SausageRollKidOnAStick.PostBeginPlay (no Super): the first kid with this tag that finds no referee is the
        /// referee; the head bone by mesh (Ron / Hermione); the Incendio head target; not a projectile target itself.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            SausageRollKidOnAStick found = null;
            foreach (var a in AllActors<SausageRollKidOnAStick>(Tag))
                if (a.bIsReferee) { found = a; break; }
            if (found == null) bIsReferee = true;
            HeadBoneName = MeshNameIs(Mesh, "skDevilRonMesh") ? "Ron" : "Hermione";
            _DevilKidHead = (DevilKidHead)Spawn(typeof(DevilKidHead), this);
            bProjTarget = false;
        }

        static bool MeshNameIs(ObjRef mesh, string name)
        {
            var p = mesh.Path ?? "";
            int dot = p.LastIndexOf('.');
            return string.Equals(dot >= 0 ? p.Substring(dot + 1) : p, name, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Hog2.SausageRollKidOnAStick.Tick: the head target follows the head bone.</summary>
        public override void Global_Tick(float dtime)
        {
            if (_DevilKidHead != null && !_DevilKidHead.bDeleteMe) _DevilKidHead.SetLocation(BonePos(HeadBoneName));
        }

        /// <summary>
        /// Hog2.SausageRollKidOnAStick.AnimEnd: active at Idle6 with the other kid at Idle6 too: both fire their Event
        /// (instigator this kid), both inactive, TriggerSnares.
        /// </summary>
        public override void Global_AnimEnd()
        {
            if (bActive && _iCurrentIdleAnim == 6)
            {
                foreach (var a in AllActors<SausageRollKidOnAStick>(Tag))
                {
                    if (a != this && a._iCurrentIdleAnim == 6)
                    {
                        a.TriggerEvent(a.Event, a, this);
                        TriggerEvent(Event, a, this);
                        a.bActive = false;
                        bActive = false;
                        TriggerSnares();
                    }
                }
            }
        }

        /// <summary>
        /// Hog2.SausageRollKidOnAStick.TriggerSnares: once per DevilsSnareNew in the level it triggers itself (the
        /// original calls Trigger on the kid, not on the snare — faithful).
        /// </summary>
        public virtual void TriggerSnares()
        {
            foreach (var a in AllActors<DevilsSnareNew>()) Trigger(this, this);
        }

        /// <summary>
        /// Hog2.SausageRollKidOnAStick.HandleIncendioSpell: below Idle6, a pod hit sound (Rand(2)) and the next idle anim
        /// (tween 1.5); reaching Idle6 the long release sound and the head target is destroyed.
        /// </summary>
        public override void Global_HandleIncendioSpell()
        {
            if (_iCurrentIdleAnim == 6) return;
            ObjRef snd = default;
            switch (Rand(2))
            {
                case 0: snd = "HPSounds.Hub5_sfx.DS_pod_hit1"; break;
                case 1: snd = "HPSounds.Hub5_sfx.DS_pod_hit2"; break;
            }
            float vol = RandRange(0.95f, 1.0f);
            PlaySound(snd, Hp1Slot.None, vol, false, null, RandRange(0.8f, 1.0f));
            _iCurrentIdleAnim++;
            switch (_iCurrentIdleAnim)
            {
                case 2: LoopAnim("Idle2", 1.0f, 1.5f); break;
                case 3: LoopAnim("Idle3", 1.0f, 1.5f); break;
                case 4: LoopAnim("Idle4", 1.0f, 1.5f); break;
                case 5: LoopAnim("Idle5", 1.0f, 1.5f); break;
                case 6: LoopAnim("Idle6", 1.0f, 1.5f); break;
            }
            if (_iCurrentIdleAnim == 6)
            {
                PlaySound("HPSounds.Hub5_sfx.DS_Hit_05_Long");
                _DevilKidHead?.Destroy();
            }
        }

        /// <summary>auto state Hog2.SausageRollKidOnAStick.stateIdle.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.SausageRollKidOnAStick.stateIdle code: loop 'idle1'.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.LoopAnim("idle1");
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hog2.DevilKidHead: the Incendio target on a kid's head; passes the spell to its kid.</summary>
    public partial class DevilKidHead
    {
        /// <summary>Hog2.DevilKidHead.HandleIncendioSpell: the owner kid's.</summary>
        public override void Global_HandleIncendioSpell() => (Owner as SausageRollKidOnAStick)?.HandleIncendioSpell();
    }
}
