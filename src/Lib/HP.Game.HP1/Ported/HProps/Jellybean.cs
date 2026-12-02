using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.Jellybean (work/hp1/src/HProps/Jellybean.uc), the base of the five Bertie Bott's bean kinds
    /// (Blue, Green, Spotted, GreenPurpleChecker, RedBlackStripe: mesh/skin only). A bean spins (state beano) until Harry
    /// touches it or comes within 60 units; then (killbean) it plays the pickup sound, adds one bean and flies for 0.25 s
    /// towards the top right of Harry's view (CameraToWorld(0.75, 0.75, 150)) before it is destroyed.
    /// </summary>
    public partial class Jellybean
    {
        /// <summary>
        /// The Harry collecting this bean. Not the original (co-op): the original only reacts to the first player
        /// Harry (baseProps.PlayerHarry); here any player Harry collects, gets the bean, and the bean flies to his view.
        /// With one player this is always PlayerHarry.
        /// </summary>
        public baseHarry Collector;

        static bool IsPlayerHarry(Actor a) => a is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0;

        /// <summary>HProps.Jellybean.PreBeginPlay: Super (the glow particle is commented out in the original).</summary>
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>HProps.Jellybean.Spawned: dropped beans fall.</summary>
        public override void Global_Spawned()
        {
            SetPhysics(EPhysics.PHYS_Falling);
            bTiming = false;
        }

        /// <summary>HProps.Jellybean.Touch: a Tut1Gnome eats the bean; Harry starts the pickup.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other.IsA("Tut1Gnome"))
            {
                PlaySound("HPSounds.magic_sfx.pickups.pickup11");
                Destroy();
            }
            if ((Other == PlayerHarry || IsPlayerHarry(Other)) && GetStateName() != "killbean")
            {
                Collector = (baseHarry)Other;
                GotoState("killbean");
            }
        }

        /// <summary>HProps.Jellybean state deadbean: hidden, no collision, idle loop.</summary>
        public partial class deadbean
        {
            static readonly string[] _labels = { "Begin", "beanloop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Jellybean)a;
                switch (pc)
                {
                    case 0:
                        self.bHidden = true;
                        self.SetCollision(false, false, false);
                        goto case 1;
                    case 1:
                        self.Sleep(1f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>HProps.Jellybean auto state beano.</summary>
        public partial class beano
        {
            /// <summary>HProps.Jellybean.beano.BeginState.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Jellybean)a;
                self.bTiming = false;
                self.fTimeout = 5.0f;
            }

            /// <summary>
            /// HProps.Jellybean.beano.Tick: spin 30000 yaw/s (wrapped to 0..65535), collect when Harry is within 60.
            /// Co-op: the nearest player Harry within 60 (see <see cref="Collector"/>).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Jellybean)a;
                var NewRotation = self.Rotation;
                NewRotation.Yaw += Int(30000f * DeltaTime);
                NewRotation.Yaw &= 0xffff;
                self.SetRotation(NewRotation);
                var near = self.NearestPlayerWithin(60f);
                if (near != null)
                {
                    self.Collector = near;
                    self.GotoState("killbean");
                }
                if (self.bTiming) self.fTimeout -= DeltaTime;
            }

            /// <summary>HProps.Jellybean.beano.HitWall: halve and mirror the velocity, bounce sound while |Vz| &gt; 5 in the first 5 s.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (Jellybean)a;
                self.Velocity = self.Velocity * 0.5f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                self.bTiming = true;
                if (self.bTiming && self.fTimeout >= 0f)
                    if (Abs(self.Velocity.Z) > 5f) self.PlaySound("HPSounds.magic_sfx.bean_bounce");
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc) { case 0: case 1: a.Sleep(1f); return 1; }
                return Stop;
            }
        }

        /// <summary>HProps.Jellybean state killbean.</summary>
        public partial class killbean
        {
            /// <summary>
            /// HProps.Jellybean.killbean.Tick: fly the remaining fraction of the way to the HUD point in front of the
            /// camera: Move((target - Location) / (fPickupFlyTime / dt)).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Jellybean)a;
                self.fPickupFlyTime -= DeltaTime;
                var h = self.Collector ?? self.PlayerHarry;
                if (h == null) return;
                var target = MagicNatives.CameraToWorld(h, new Vector(0.75f, 0.75f, 150f));
                self.Move((target - self.Location) / (self.fPickupFlyTime / DeltaTime));
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HProps.Jellybean.killbean code: sound, no world collision, +1 bean, wait out the 0.25 s flight, destroy.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Jellybean)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySound("HPSounds.magic_sfx.pickups.pickup11");
                        self.bCollideWorld = false;
                        self.fPickupFlyTime = 0.25f;
                        (self.Collector ?? self.PlayerHarry)?.AddBeans(1);
                        goto case 1;
                    case 1:
                        if (self.fPickupFlyTime > 0f) { self.Sleep(0.1f); return 1; }
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// The nearest player Harry closer than <paramref name="r"/> (single player: PlayerHarry within r). The other
        /// player Harrys are visited in actor-list order (the order of AllActors, so ties resolve as before); the list
        /// of player Harrys is gathered once per tick and world (<see cref="PlayerHarrys"/>) instead of every bean
        /// scanning all ~2000 actors every tick (M3 finish; identical results, M3PerfTests).
        /// </summary>
        public baseHarry NearestPlayerWithin(float r)
        {
            baseHarry best = null;
            float bd = 0f;
            if (PlayerHarry != null && VSize(Location - PlayerHarry.Location) < r) { best = PlayerHarry; bd = VSize(Location - PlayerHarry.Location); }
            var list = PlayerHarrys(XLevel);
            for (int i = 0; i < list.Count; i++)
            {
                var h = list[i];
                if (h.bDeleteMe || h == PlayerHarry || !IsPlayerHarry(h)) continue;
                float d = VSize(Location - h.Location);
                if (d < r && (best == null || d < bd)) { best = h; bd = d; }
            }
            return best;
        }

        sealed class HarryCache { public long Frame = -1; public int Count = -1; public bool InTick; public readonly List<baseHarry> List = new List<baseHarry>(); }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, HarryCache> _harrys = new System.Runtime.CompilerServices.ConditionalWeakTable<World, HarryCache>();

        /// <summary>
        /// Every baseHarry of the world in actor-list order (a presentation-free cache, not snapshotted): rebuilt when
        /// the frame, the actor count or the in-tick flag changed, so a Harry spawned or added since is seen.
        /// </summary>
        internal static List<baseHarry> PlayerHarrys(World w)
        {
            var c = _harrys.GetOrCreateValue(w);
            if (c.Frame != w.FrameCount || c.Count != w.Actors.Count || c.InTick != w.InTick)
            {
                c.List.Clear();
                var actors = w.Actors;
                for (int i = 0; i < actors.Count; i++) if (actors[i] is baseHarry h) c.List.Add(h);
                c.Frame = w.FrameCount; c.Count = actors.Count; c.InTick = w.InTick;
            }
            return c.List;
        }

        /// <summary>Core.Object.MirrorVectorByNormal: v - 2·(v·n)·n.</summary>
        static Vector MirrorVectorByNormal(Vector v, Vector n) => v - n * (2f * Dot(v, n));
    }
}
