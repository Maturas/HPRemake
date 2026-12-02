using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.SpikyBush (work/hp1/src/Hub2/SpikyBush.uc) (M4.2): ReadyAndWaiting plays 'idle' after a
    /// Sleep(Rand(2)) and, out of cut scenes, shoots 8 spikes when Harry is within 200 uu; any spell hit or a Harry bump
    /// shoots the spikes and replaces the bush with a SpikyBushNoThorns (same size and DrawScale), which withers.
    /// Not the original (co-op, M4.2 §0): the range check and the aim use the nearest player Harry (the original: the
    /// first baseHarry / playerHarry); with one player it is the same Harry.
    /// </summary>
    public partial class SpikyBush
    {
        /// <summary>auto state Hub2.SpikyBush.ReadyAndWaiting.</summary>
        public partial class ReadyAndWaiting
        {
            /// <summary>
            /// Hub2.SpikyBush.ReadyAndWaiting.ShootSpikes: aim = rotator(Harry's location + half his height − bush), roll 0,
            /// pitch + 3/4 turn; a shoot sound (Rand(4)); 8 SpikeyPlantSpikes at yaw 0, 1/8, … of a turn from the bush
            /// (3·DrawScale up), owned by it.
            /// </summary>
            public override void ShootSpikes(SpikyBush self)
            {
                // Not the original (co-op): the nearest player Harry (original: the first baseHarry).
                baseHarry harry = CoopTargets.Nearest(self);
                if (harry == null) foreach (var h in self.AllActors<baseHarry>()) { harry = h; break; }
                Vector harrys_head = LocationOf(harry);
                harrys_head.Z += (harry != null ? harry.CollisionHeight : 0f) / 2f;
                int NumSpikes = 8;
                Rotator rotate_spike = ToRotator(harrys_head - self.Location);
                rotate_spike.Roll = 0;
                rotate_spike.Pitch += (65536 * 3) / 4;
                switch (self.Rand(4))
                {
                    case 0: self.PlaySound("HPSounds.Hub2_sfx.spiky_bush_shootlots1"); break;
                    case 1: self.PlaySound("HPSounds.Hub2_sfx.spiky_bush_shootlots2"); break;
                    case 2: self.PlaySound("HPSounds.Hub2_sfx.spiky_bush_shootlots3"); break;
                    case 3: self.PlaySound("HPSounds.Hub2_sfx.spiky_bush_shootlots4"); break;
                }
                for (int i = 0; i < NumSpikes; ++i)
                {
                    rotate_spike.Yaw = (65536 / NumSpikes) * i;
                    Vector spike_locn = self.Location;
                    spike_locn.Z += self.DrawScale * 3f;
                    self.Spawn(typeof(SpikeyPlantSpike), self, default, spike_locn, rotate_spike);
                }
            }

            /// <summary>
            /// Hub2.SpikyBush.ReadyAndWaiting.KillMaimDestroy: no longer a spell target; a SpikyBushNoThorns with this
            /// bush's collision size and DrawScale takes its place; destroy.
            /// </summary>
            public override void KillMaimDestroy(SpikyBush self)
            {
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                var replaceBush = (SpikyBushNoThorns)self.Spawn(typeof(SpikyBushNoThorns), null, default, self.Location, self.Rotation);
                if (replaceBush != null)
                {
                    replaceBush.SetCollisionSize(self.CollisionRadius, self.CollisionHeight);
                    replaceBush.DrawScale = self.DrawScale;
                }
                self.Destroy();
            }

            /// <summary>Hub2.SpikyBush.ReadyAndWaiting.TakeSpellEffect: any spell shoots the spikes and kills the bush (no return: false).</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell spell)
            {
                var self = (SpikyBush)a;
                self.ShootSpikes();
                self.KillMaimDestroy();
                return false;
            }

            /// <summary>Hub2.SpikyBush.ReadyAndWaiting.Bump: a baseHarry is stopped; the bush shoots and dies.</summary>
            public override void Bump(Actor a, Actor other)
            {
                var self = (SpikyBush)a;
                if (other.IsA("BaseHarry"))
                {
                    other.Acceleration = Vector.Zero;
                    other.Velocity = Vector.Zero;
                    self.ShootSpikes();
                    self.KillMaimDestroy();
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub2.SpikyBush.ReadyAndWaiting code: Sleep(Rand(2)); 'idle' to its end; out of cut-scene mode, shoot when
            /// Harry is closer than 200 uu; repeat. Not the original (co-op): the nearest player Harry's distance and HUD.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpikyBush)a;
                switch (pc)
                {
                    case 0:
                    case 1: // loop:
                        self.Sleep(self.Rand(2));
                        return 100;
                    case 100:
                        self.PlayAnim("idle");
                        self.FinishAnim();
                        return 101;
                    case 101:
                    {
                        var harry = CoopTargets.Nearest(self);
                        // baseHud(playerharry.myHud).bCutSceneMode on None reads false.
                        bool cut = (harry?.myHUD as baseHud)?.bCutSceneMode ?? false;
                        if (cut == false)
                        {
                            if (System.Math.Abs(VSize(self.Location - LocationOf(harry))) < 200f)
                            {
                                self.ShootSpikes();
                                if (self.bDeleteMe || !self.IsInState("ReadyAndWaiting")) return Stop;
                            }
                        }
                        goto case 1;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.SpikyBush.Wilted (no script enters it; kept for completeness).</summary>
        public partial class Wilted
        {
            /// <summary>Hub2.SpikyBush.Wilted.AnimEnd: players walk over it; collision size 0.</summary>
            public override void AnimEnd(Actor self)
            {
                self.bBlockPlayers = false;
                self.SetCollisionSize(0f, 0f);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub2.SpikyBush.Wilted code: not a projectile target; 'wither'; after 1 s the wilt sound.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.bProjTarget = false; a.PlayAnim("wither"); a.Sleep(1f); return 100;
                    case 100: a.PlaySound("HPSounds.Hub2_sfx.spiky_bush_wilt", SoundSlot.None); return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hub2.SpikyBushNoThorns (work/hp1/src/Hub2/SpikyBushNoThorns.uc): the withering bush left behind.</summary>
    public partial class SpikyBushNoThorns
    {
        /// <summary>auto state Hub2.SpikyBushNoThorns.Wilted.</summary>
        public partial class Wilted
        {
            /// <summary>Hub2.SpikyBushNoThorns.Wilted.AnimEnd: players walk over it; collision size 0.</summary>
            public override void AnimEnd(Actor self)
            {
                self.bBlockPlayers = false;
                self.SetCollisionSize(0f, 0f);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub2.SpikyBushNoThorns.Wilted code: 'wither'; after 1 s the wilt sound.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.PlayAnim("wither"); a.Sleep(1f); return 100;
                    case 100: a.PlaySound("HPSounds.Hub2_sfx.spiky_bush_wilt", SoundSlot.None); return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub2.SpikeyPlantSpike (work/hp1/src/Hub2/SpikeyPlantSpike.uc): a thorn shot by a spiky bush. It falls
    /// (PHYS_Falling) with an upward Lift, points along its path, trails a SpikyBushSmoke and hurts a Harry it touches by 1
    /// (out of cut scenes); it disappears on landing or hitting a wall.
    /// </summary>
    public partial class SpikeyPlantSpike
    {
        /// <summary>auto state Hub2.SpikeyPlantSpike.Flying.</summary>
        public partial class Flying
        {
            /// <summary>Hub2.SpikeyPlantSpike.Flying.disintegrate: destroy.</summary>
            public override void disintegrate(SpikeyPlantSpike self) => self.Destroy();

            /// <summary>
            /// Hub2.SpikeyPlantSpike.Flying.Tick: while falling, face the last step (when it is longer than 0.5 uu in 2D,
            /// pitch + start_pitch), add Lift·dt to the vertical speed and drag the smoke along.
            /// </summary>
            public override void Tick(Actor a, float deltaTime)
            {
                var self = (SpikeyPlantSpike)a;
                if (self.Physics == EPhysics.PHYS_Falling)
                {
                    Vector locn_diff = self.Location - self.prev_location;
                    if (VSize2D(locn_diff) > 0.5f)
                    {
                        Rotator locn_rot = ToRotator(locn_diff);
                        locn_rot.Pitch += self.start_pitch;
                        self.SetRotation(locn_rot);
                        self.prev_location = self.Location;
                    }
                    self.Velocity.Z += self.Lift * deltaTime;
                    if (self.Smoke != null) self.Smoke.Move(self.Location - self.Smoke.Location);
                }
            }

            /// <summary>Hub2.SpikeyPlantSpike.Flying.Touch: a baseHarry out of cut-scene mode takes 1 ('Spiked'); the spike goes.</summary>
            public override void Touch(Actor a, Actor other)
            {
                var self = (SpikeyPlantSpike)a;
                if (other.IsA("BaseHarry"))
                {
                    var hud = (other as baseHarry)?.myHUD as baseHud;
                    if ((hud?.bCutSceneMode ?? false) == false)
                    {
                        other.TakeDamage(1, self.Owner as Pawn, self.Location, self.Velocity * 1f, "Spiked");
                        self.disintegrate();
                    }
                }
            }

            /// <summary>Hub2.SpikeyPlantSpike.Flying.Landed: disintegrate.</summary>
            public override void Landed(Actor a, Vector HitNormal) => ((SpikeyPlantSpike)a).disintegrate();

            /// <summary>Hub2.SpikeyPlantSpike.Flying.HitWall: disintegrate.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => ((SpikeyPlantSpike)a).disintegrate();

            /// <summary>
            /// Hub2.SpikeyPlantSpike.Flying.BeginState: remember the start; flight direction = rotation − 3/4 turn of pitch;
            /// the default velocity (300, 0, 0) turned into it; spawn the smoke trail (PHYS_Trailer).
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (SpikeyPlantSpike)a;
                self.Disable("Tick");
                self.start_location = self.Location;
                self.prev_location = self.Location;
                self.flight_direction = self.Rotation;
                self.flight_direction.Pitch -= (65536 * 3) / 4;
                self.Velocity = Rot(self.Velocity, self.flight_direction);
                self.start_pitch = self.Rotation.Pitch;
                self.Smoke = (SpikyBushSmoke)self.Spawn(typeof(SpikyBushSmoke), null, default, self.Location);
                self.Smoke?.SetPhysics(EPhysics.PHYS_Trailer);
                self.Enable("Tick");
            }
        }
    }
}
