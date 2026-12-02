using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub5
{
    /// <summary>
    /// Hand port of Hub5.Fluffy (work/hp1/src/Hub5/Fluffy.uc), the three-headed dog on Lev5_fluffy (M4.5): three head
    /// controllers (aux animation channels on the head bones) with shuffled listen/sleep times; the flute played at a
    /// head puts it to sleep; heads bite a Harry in reach every fAttackTimerStart seconds; with all three asleep Fluffy
    /// falls over, the BlockPlayers go and 'FluffySleep' starts the exit cut scene.
    /// Co-op (M4.5 §0.1, labelled at each place): each player Harry plays its own flute and can be bitten; with one
    /// player every check is the original's on playerHarry.
    /// </summary>
    public partial class Fluffy
    {
        // ------------------------------------------------------------------------------------------- co-op helpers

        /// <summary>The player Harrys Fluffy deals with (player 1 first; the original: playerHarry only).</summary>
        internal IEnumerable<baseHarry> Harrys()
        {
            bool any = false;
            foreach (var h in CoopTargets.PlayerHarrys(this)) { any = true; yield return h; }
            if (!any && PlayerHarry != null) yield return PlayerHarry;
        }

        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265) as Fluffy uses it: spawn the channel actor (owner Fluffy, at its
        /// location and rotation, same mesh, DT_None) animating the bones from <paramref name="RootBone"/> down.
        /// **uncertain**: the native's spawn details; the head classes' own collision defaults are kept (radius 30,
        /// height 150, bCollideActors).
        /// </summary>
        public HP.Game.HP1.Engine.AnimChannel CreateAnimChannel(System.Type NewClass, EAnimType Type, Name RootBone)
        {
            var ch = (HP.Game.HP1.Engine.AnimChannel)Spawn(NewClass, this, default, Location, Rotation);
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.ChannelType = Type;
            ch.ChannelRootBone = RootBone;
            return ch;
        }

        // ------------------------------------------------------------------------------------------- functions

        /// <summary>
        /// Hub5.Fluffy.PostBeginPlay (no Super): the three head channels at the Dummy18/09/22 bones, each with Fluffy's
        /// listen/sleep times, shuffled over the heads (Rand(3) until a free slot), PrePivot 10 lower, the flute wind
        /// spawned by the first head.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            Heads[0] = (fluffyHead)CreateAnimChannel(typeof(FluffyHeadL), EAnimType.AT_Replace, "bone_headL01");
            Heads[0]?.SetLocation(BonePos("Dummy18"));
            Heads[1] = (fluffyHead)CreateAnimChannel(typeof(FluffyHeadM), EAnimType.AT_Replace, "bone_headM01");
            Heads[1]?.SetLocation(BonePos("Dummy09"));
            Heads[2] = (fluffyHead)CreateAnimChannel(typeof(FluffyHeadR), EAnimType.AT_Replace, "bone_headR01");
            Heads[2]?.SetLocation(BonePos("Dummy22"));

            Heads[0].ListenTime = ListenTimeL; Heads[0].SleepTime = SleepTimeL;
            Heads[1].ListenTime = ListenTimeM; Heads[1].SleepTime = SleepTimeM;
            Heads[2].ListenTime = ListenTimeR; Heads[2].SleepTime = SleepTimeR;

            var listen = new float[3];
            var sleep = new float[3];
            for (int i = 0; i < 3; i++)
            {
                int j;
                do { j = Rand(3); } while (listen[j] != 0f);
                listen[j] = Heads[i].ListenTime;
                sleep[j] = Heads[i].SleepTime;
            }
            for (int i = 0; i < 3; i++)
            {
                Heads[i].ListenTime = listen[i];
                Heads[i].SleepTime = sleep[i];
            }

            PrePivot.Z -= 10f;
            FluteWind = (HP.Game.HP1.Engine.Wind)Heads[0].Spawn(typeof(FluteWind));
        }

        /// <summary>
        /// Hub5.Fluffy.Trigger: from a PlayerPawn instigator, the flute started (Other = the flute) or stopped (None).
        /// Not the original (co-op): the instigating Harry is the one playing.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (EventInstigator is PlayerPawn) PlayFlute(Other, EventInstigator as baseHarry);
        }

        /// <summary>Hub5.Fluffy.PlayFlute (player 1's Harry plays).</summary>
        public virtual bool PlayFlute(Actor flute) => PlayFlute(flute, PlayerHarry);

        /// <summary>
        /// Hub5.Fluffy.PlayFlute: stop the old flute particles and Harry's talk sound; playing: the head closest to Harry,
        /// if Harry is in its reach, starts sleeping, gets FluteSleepFX (on the flute, pointing up), the flute wind moves
        /// to it and Harry plays FluffyFlute — true; otherwise FluteNoteFX trails the flute and Harry plays the miss
        /// sound. Stopped: every head stops sleeping.
        /// Not the original (co-op, M4.5 §0.1): <paramref name="harry"/> is the playing Harry (head choice, reach, its
        /// own particles: player 1's in FluteFX, the others' in HarryL502.CoopFluteFX); the heads stop listening only
        /// when no other Harry is still playing.
        /// </summary>
        public bool PlayFlute(Actor flute, baseHarry harry)
        {
            harry ??= PlayerHarry;
            bool coop = harry != PlayerHarry && harry is HarryL502;
            var fx = coop ? ((HarryL502)harry).CoopFluteFX : FluteFX;
            if (fx != null)
            {
                fx.Shutdown();
                fx = null;
                SetFluteFX(harry, coop, null);
            }
            harry?.StopSound(default, Hp1Slot.Talk);

            if (flute != null)
            {
                var faced = FindClosestHead(harry);
                for (int h = 0; h < 3; h++)
                {
                    if (Heads[h] == faced && Heads[h].PlayerAttackableByHead(harry))
                    {
                        Heads[h].StartSleeping();
                        fx = (HP.Game.HP1.Engine.ParticleFX)flute.Spawn(typeof(FluteSleepFX), flute, default, null, new Rotator(16384, 0, 0));
                        SetFluteFX(harry, coop, fx);
                        if (flute is HP.Game.HP1.HProps.Flute fl) fl.FluteFX = fx;
                        FluteWind?.SetLocation(Heads[h].Location);
                        harry?.PlaySound("HPSounds.Hub5_sfx.FluffyFlute", Hp1Slot.Talk);
                        return true;
                    }
                }
                fx = (HP.Game.HP1.Engine.ParticleFX)flute.Spawn(typeof(FluteNoteFX), flute, default, null, new Rotator(16384, 0, 0));
                SetFluteFX(harry, coop, fx);
                fx?.SetPhysics(EPhysics.PHYS_Trailer);   // AttachToOwner (KW native): follows the flute
                harry?.PlaySound("HPSounds.Hub5_sfx.Flute_song_miss", Hp1Slot.Talk);
            }
            else
            {
                // Not the original (co-op): another Harry still playing keeps the heads listening.
                foreach (var other in Harrys())
                    if (other != harry && other.IsInState("FlutePlay")) return false;
                for (int h = 0; h < 3; h++) Heads[h].StopSleeping();
            }
            return false;
        }

        void SetFluteFX(baseHarry harry, bool coop, HP.Game.HP1.Engine.ParticleFX fx)
        {
            if (coop) ((HarryL502)harry).CoopFluteFX = fx;
            else FluteFX = fx;
        }

        /// <summary>Hub5.Fluffy.GetSpecialHealth: head iVar (clamped 0..2): its timer fraction, iOutVar = 1 when asleep.</summary>
        public override float GetSpecialHealth(int iVar, ref int iOutVar)
        {
            iVar = iVar < 0 ? 0 : iVar > 2 ? 2 : iVar;
            return Heads[iVar].GetSpecialHealth(ref iOutVar);
        }

        /// <summary>Hub5.Fluffy.PlayerAttackable: playerHarry (player 1) in Fluffy's reach.</summary>
        public virtual bool PlayerAttackable() => PlayerAttackable(PlayerHarry);

        /// <summary>
        /// Hub5.Fluffy.PlayerAttackable for one Harry: within 1000 (2D) and no farther in front of Fluffy (along its
        /// facing) than Harry's radius + AttackDist + 5.
        /// </summary>
        public bool PlayerAttackable(Pawn h)
        {
            if (h == null) return false;
            return VSize2D(Location - h.Location) < 1000f
                && Dot(ToVector(Rotation), h.Location - Location) < h.CollisionRadius + AttackDist + 5f;
        }

        /// <summary>Hub5.Fluffy.FindClosestHead (to player 1's Harry).</summary>
        public virtual fluffyHead FindClosestHead() => FindClosestHead(PlayerHarry);

        /// <summary>
        /// Hub5.Fluffy.FindClosestHead: the head whose location, projected onto the plane through Fluffy across its
        /// facing, is nearest (2D) to Harry (the loop counter is Fluffy's class variable h).
        /// </summary>
        public fluffyHead FindClosestHead(Actor harry)
        {
            fluffyHead a = null;
            Vector vDir = ToVector(Rotation);
            float closest = 100000f;
            Vector hl = LocationOf(harry);
            for (H = 0; H < 3; H++)
            {
                Vector v = Heads[H].Location;
                v = v - vDir * Dot(v - Location, vDir);
                float d = VSize2D(v - hl);
                if (d < closest)
                {
                    closest = d;
                    a = Heads[H];
                }
            }
            return a;
        }

        /// <summary>Hub5.Fluffy.TurnOffBlockPlayers: destroy every BlockPlayer tagged BlockPlayerFluffyTag.</summary>
        public virtual void TurnOffBlockPlayers()
        {
            var list = new List<Actor>();
            foreach (var a in AllActors<Actor>())
                if (a.Tag == "BlockPlayerFluffyTag" && a.IsA("BlockPlayer")) list.Add(a);
            foreach (var a in list) a.Destroy();
        }

        // ------------------------------------------------------------------------------------------- states

        /// <summary>state Hub5.Fluffy.awake (auto).</summary>
        public partial class awake
        {
            /// <summary>
            /// Hub5.Fluffy.awake.Tick: the attack timer runs down while Harry is in reach; at 0 the head closest to Harry
            /// attacks (timer reset, a third of it when the head could not); all three heads asleep → asleep.
            /// Not the original (co-op): the timer runs while any Harry is in reach; the attacking head is the one
            /// closest to the first Harry in reach (player 1's when none).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Fluffy)a;
                baseHarry target = null;
                foreach (var h in self.Harrys())
                    if (self.PlayerAttackable(h)) { target = h; break; }
                if (target != null) self.fAttackTimer -= DeltaTime;

                if (self.fAttackTimer <= 0f)
                {
                    var head = self.FindClosestHead(target ?? self.PlayerHarry);
                    if (head != null && head.AttackHarry(target ?? self.PlayerHarry)) self.fAttackTimer = self.fAttackTimerStart;
                    else self.fAttackTimer = self.fAttackTimerStart / 3f;
                }

                if (self.Heads[0].bSleeping && self.Heads[1].bSleeping && self.Heads[2].bSleeping)
                    self.GotoState("asleep");
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.Fluffy.awake code: loop 'bodybreath' (combined).</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.LoopAnim("bodybreath", 1f, -1f, 0f, EAnimType.AT_Combine);
                return Stop;
            }
        }

        /// <summary>state Hub5.Fluffy.attacking (entered from fluffyHead.Attack).</summary>
        public partial class attacking
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.Fluffy.attacking code: no head may attack until the body's attack anim ends; back to awake.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Fluffy)a;
                switch (pc)
                {
                    case 0:
                        for (self.H = 0; self.H < 3; self.H++) self.Heads[self.H].bCanAttack = false;
                        self.FinishAnim();
                        return 1;
                    case 1:
                        for (self.H = 0; self.H < 3; self.H++) self.Heads[self.H].bCanAttack = true;
                        self.GotoState("awake");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.Fluffy.asleep (ignores TakeSpellEffect).</summary>
        public partial class asleep
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.Fluffy.asleep code: heads all_asleep, shake Harry's view (1.5, 150, 100), the fall sound, 'fullfall'
            /// to its end, then lie on the ground without collision, remove the BlockPlayers and trigger FluffySleep.
            /// Not the original (co-op): every player Harry's view shakes.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Fluffy)a;
                switch (pc)
                {
                    case 0:
                        for (self.H = 0; self.H < 3; self.H++) self.Heads[self.H].GotoState("all_asleep");
                        foreach (var h in self.Harrys()) h.ShakeView(1.5f, 150f, 100f);
                        self.PlaySound("HPSounds.fluffy_sfx.Fluffy_falls_over2");
                        self.PlayAnim("fullfall", 1f, -1f, EAnimType.AT_Replace);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim("fullonground", 1f, -1f, 0f, EAnimType.AT_Replace);
                        self.SetCollision(false, false, false);
                        self.bCollideWorld = false;
                        self.TurnOffBlockPlayers();
                        self.TriggerEvent("FluffySleep", self, self);
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.fluffyHead (work/hp1/src/Hub5/fluffyHead.uc): the invisible controller of one of Fluffy's
    /// heads (an aux animation channel). Awake it pants, barks, growls and blinks at random; played to, it listens
    /// (ListenTime counts down) and falls asleep for SleepTime (refilled while Harry keeps playing to it); it bites the
    /// Harry in its cone for 5. Co-op (M4.5 §0.1): the reach, "played to" and bite checks cover every player Harry.
    /// </summary>
    public partial class fluffyHead
    {
        Fluffy Dog => Owner as Fluffy;

        /// <summary>Hub5.fluffyHead.PostBeginPlay: Super, P = the owner's playerHarry, timer = ListenTime (the class default at this point).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            P = (Owner as baseChar)?.PlayerHarry;
            _Timer = ListenTime;
        }

        /// <summary>Hub5.fluffyHead.PlayerAttackableByHead (P, player 1's Harry).</summary>
        public virtual bool PlayerAttackableByHead() => PlayerAttackableByHead(P);

        /// <summary>
        /// Hub5.fluffyHead.PlayerAttackableByHead: the head location projected across Fluffy's facing; Harry within
        /// his radius + AttackDist (2D) of it and inside HeadAttackCone degrees of the facing, seen from 40 behind it.
        /// </summary>
        public bool PlayerAttackableByHead(Pawn p)
        {
            if (p == null || Owner == null) return false;
            float d = p.CollisionRadius + (Dog != null ? Dog.AttackDist : 0f);
            Vector vDir = ToVector(Owner.Rotation);
            Vector vHeadLoc = Location - vDir * Dot(Location - Owner.Location, vDir);
            Vector v2 = vHeadLoc - vDir * 40f;
            Vector v = p.Location - vHeadLoc;
            Vector flat = p.Location - v2; flat.Z = 0f;
            return Dot(Normal(flat), vDir) > (float)System.Math.Cos(HeadAttackCone * 2.0f * (float)System.Math.PI / 360.0f)
                && VSize2D(v) < d;
        }

        /// <summary>Hub5.fluffyHead.GetSpecialHealth: asleep → 1 and the sleep fraction, else 0 and the listen fraction.</summary>
        public virtual float GetSpecialHealth(ref int iOutVar)
        {
            if (bSleeping)
            {
                iOutVar = 1;
                return _Timer / SleepTime;
            }
            iOutVar = 0;
            return _Timer / ListenTime;
        }

        /// <summary>Hub5.fluffyHead.Attack (at P, player 1's Harry).</summary>
        public virtual bool Attack() => AttackHarry(P);

        /// <summary>
        /// Hub5.fluffyHead.Attack: not while asleep; the left or right attack by Harry's side in the head's frame, on
        /// the body (combined, at fAttackRearAnimRate; Fluffy → attacking) and on this head (for its notifies); the head
        /// → stateAttack. Not the original (co-op): the side is chosen for <paramref name="target"/> (the Harry in reach).
        /// </summary>
        public bool AttackHarry(Pawn target)
        {
            if (bSleeping) return false;
            Vector pv = Unrot(LocationOf(target) - Location, Rotation);
            Name anim = pv.Y < 0f ? AttackAnimL : AttackAnimR;
            float rate = Dog != null ? Dog.fAttackRearAnimRate : 0f;
            Owner?.PlayAnim(anim, rate, -1f, EAnimType.AT_Combine);
            Owner?.GotoState("attacking");
            PlayAnim(anim, rate);
            GotoState("stateAttack");
            return true;
        }

        /// <summary>Hub5.fluffyHead.SoundBark (anim notify).</summary>
        public virtual void SoundBark() => PlaySound(BarkSound);

        /// <summary>Hub5.fluffyHead.SoundGrowl (anim notify).</summary>
        public virtual void SoundGrowl() => PlaySound(SnarlSound);

        /// <summary>
        /// Hub5.fluffyHead.AttackDamage (anim notify): the bite sound; Harry in the head's reach takes 5 ('FluffyBite').
        /// Not the original (co-op): every player Harry in reach is bitten.
        /// </summary>
        public virtual void AttackDamage()
        {
            PlaySound(BiteSound);
            if (Dog == null)
            {
                if (PlayerAttackableByHead(P)) P.TakeDamage(5, null, Location, Vector.Zero, "FluffyBite");
                return;
            }
            foreach (var h in new List<baseHarry>(Dog.Harrys()))
                if (PlayerAttackableByHead(h)) h.TakeDamage(5, null, Location, Vector.Zero, "FluffyBite");
        }

        /// <summary>Hub5.fluffyHead.StartSleeping (overridden in awake).</summary>
        public virtual void Global_StartSleeping() { }

        /// <summary>Hub5.fluffyHead.StopSleeping (overridden in listening).</summary>
        public virtual void Global_StopSleeping() { }

        /// <summary>
        /// Hub5.fluffyHead.HarryPlayingToMe: this is the head closest to Harry, Harry is in Fluffy's reach and plays the
        /// flute. Not the original (co-op): true when any player Harry does.
        /// </summary>
        public virtual bool HarryPlayingToMe()
        {
            var dog = Dog;
            if (dog == null) return false;
            foreach (var h in dog.Harrys())
                if (dog.FindClosestHead(h) == this && dog.PlayerAttackable(h) && h.IsInState("FlutePlay")) return true;
            return false;
        }

        /// <summary>state Hub5.fluffyHead.awake (auto).</summary>
        public partial class awake
        {
            /// <summary>Hub5.fluffyHead.awake.PlayPantSound: one of fluffypant1..4 (Rand(4)).</summary>
            public override void PlayPantSound(fluffyHead self)
            {
                switch (self.Rand(4))
                {
                    case 0: self.PlaySound("HPSounds.fluffy_sfx.fluffypant1"); break;
                    case 1: self.PlaySound("HPSounds.fluffy_sfx.fluffypant2"); break;
                    case 2: self.PlaySound("HPSounds.fluffy_sfx.fluffypant3"); break;
                    case 3: self.PlaySound("HPSounds.fluffy_sfx.fluffypant4"); break;
                }
            }

            /// <summary>Hub5.fluffyHead.awake.StartSleeping: start listening.</summary>
            public override void StartSleeping(fluffyHead self) => self.GotoState("listening");

            /// <summary>Hub5.fluffyHead.awake.Tick: the timer refills at a quarter speed up to ListenTime.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (fluffyHead)a;
                self._Timer += dtime / 4f;
                if (self._Timer >= self.ListenTime) self._Timer = self.ListenTime;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.fluffyHead.awake code: pant, loop 'bodybreath'; every 0.25 s maybe bark (6.66 %), growl (10 %) or
            /// blink (25 %), each an FRand draw only when the one before failed, then wait for the anim.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (fluffyHead)a;
                switch (pc)
                {
                    case 0:
                        self.PlayPantSound();
                        self.LoopAnim("bodybreath");
                        goto case 1;
                    case 1:
                        self.Sleep(0.25f);
                        return 100;
                    case 100:
                        if (self.FRand() < 0.0666f) self.PlayAnim("fullbark");
                        else if (self.FRand() < 0.1f) self.PlayAnim("fullgrowl");
                        else if (self.FRand() < 0.25f) self.PlayAnim("fullblink");
                        self.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.fluffyHead.listening.</summary>
        public partial class listening
        {
            /// <summary>Hub5.fluffyHead.listening.BeginState: empty (the HUD countdown is commented out).</summary>
            public override void BeginState(Actor a) { }

            /// <summary>Hub5.fluffyHead.listening.EndState: empty.</summary>
            public override void EndState(Actor a) { }

            /// <summary>Hub5.fluffyHead.listening.StopSleeping: back to awake.</summary>
            public override void StopSleeping(fluffyHead self) => self.GotoState("awake");

            /// <summary>Hub5.fluffyHead.listening.Tick: the timer runs down; at 0 the head falls asleep.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (fluffyHead)a;
                self._Timer -= dtime;
                if (self._Timer <= 0f)
                {
                    self._Timer = 0f;
                    self.GotoState("fall_asleep");
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.fluffyHead.listening code: every 0.25 s blink at 25 %, wait for the anim.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (fluffyHead)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(0.25f);
                        return 100;
                    case 100:
                        if (self.FRand() < 0.25f) self.PlayAnim("fullblink");
                        self.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.fluffyHead.stateAttack.</summary>
        public partial class stateAttack
        {
            /// <summary>Hub5.fluffyHead.stateAttack.AttackRearFinish (anim notify): body and head lunge at fAttackLungeAnimRate.</summary>
            public override void AttackRearFinish(fluffyHead self)
            {
                var dog = self.Dog;
                if (dog == null) return;
                dog.AnimRate = dog.fAttackLungeAnimRate;
                self.AnimRate = dog.fAttackLungeAnimRate;
            }

            /// <summary>Hub5.fluffyHead.stateAttack.Tick: Harry still playing to this head counts the listen timer down (0 → fall asleep).</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (fluffyHead)a;
                if (self.HarryPlayingToMe())
                {
                    self._Timer -= dtime;
                    if (self._Timer <= 0f)
                    {
                        self._Timer = 0f;
                        self.GotoState("fall_asleep");
                    }
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.fluffyHead.stateAttack code: wait for the attack anim; listening if Harry plays to it, else awake.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (fluffyHead)a;
                switch (pc)
                {
                    case 0:
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.HarryPlayingToMe()) self.GotoState("listening");
                        else self.GotoState("awake");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.fluffyHead.fall_asleep.</summary>
        public partial class fall_asleep
        {
            /// <summary>Hub5.fluffyHead.fall_asleep.BeginState: sleeping (not yet counting), timer 0.</summary>
            public override void BeginState(Actor a)
            {
                var self = (fluffyHead)a;
                self.bSleeping = true;
                self.bActuallySleeping = false;
                self._Timer = 0f;
            }

            /// <summary>Hub5.fluffyHead.fall_asleep.EndState: awake flags.</summary>
            public override void EndState(Actor a)
            {
                var self = (fluffyHead)a;
                self.bSleeping = false;
                self.bActuallySleeping = false;
            }

            /// <summary>Hub5.fluffyHead.fall_asleep.AnimEnd: loop 'fullSleep'.</summary>
            public override void AnimEnd(Actor a) => a.LoopAnim("fullSleep");

            /// <summary>
            /// Hub5.fluffyHead.fall_asleep.Tick: once really asleep, Harry playing to it pushes the timer back toward 0,
            /// otherwise it fills toward SleepTime.
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (fluffyHead)a;
                if (!self.bActuallySleeping) return;
                if (self.HarryPlayingToMe())
                {
                    self._Timer -= dtime;
                    if (self._Timer < 0f) self._Timer = 0f;
                }
                else
                {
                    self._Timer += dtime;
                    if (self._Timer >= self.SleepTime) self._Timer = self.SleepTime;
                }
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.fluffyHead.fall_asleep code: 'headLFallasleep' (tween 0.5), StartSleepTime later loop 'fullSleep' and
            /// count; when the timer reaches SleepTime 'fullWake', 1.5 s, awake with a full listen timer.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (fluffyHead)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("headLFallasleep", 1.0f, 0.5f);
                        self.Sleep(self.StartSleepTime);
                        return 1;
                    case 1:
                        self.LoopAnim("fullSleep");
                        self.bActuallySleeping = true;
                        goto case 2;
                    case 2:
                        if (self._Timer < self.SleepTime)
                        {
                            self.Sleep(0.001f);
                            return 2;
                        }
                        self.PlayAnim("fullWake");
                        self.Sleep(1.5f);
                        return 3;
                    case 3:
                        self.bSleeping = false;
                        self._Timer = self.ListenTime;
                        self.GotoState("awake");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
