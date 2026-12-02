using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Ch3Diffindo's spiky plants — hgame.SpikyPlant (shoots a ring of spikes when Harry comes within SightRadius, grows
// them back; Diffindo or a bump makes it shoot once more and wilt), hgame.SpikyPlantSpike (a lifted projectile that hurts
// Harry), hgame.SpikyBushNoThorns (the wilted bush), hgame.SpikyPlantHeadSpikes / SpikyPlantStem (the carried head and
// stem). The plants' idle loop sleeps Rand(2) seconds, so the shot frames follow the random stream (H2.5 open item).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.SpikyPlant.</summary>
    public partial class SpikyPlant
    {
        public override void PlayerCutCapture() => GotoState("CutIdle");
        public override void PlayerCutRelease() => GotoState("ReadyAndWaiting");

        static readonly string[] _begin = { "Begin" };

        /// <summary>The ring of NumberOfSpikes spikes, pitched up from the line to Harry's head (+3/4 turn), evenly round the
        /// yaw, from DrawScale × 3 uu above the plant; a random shoot sound.</summary>
        internal static void ShootRing(Actor self, harry h, int numSpikes, int damage, int lift, int speed)
        {
            var head = h.Location;
            head.Z += h.CollisionHeight / 2f;
            var rot = (head - self.Location).Rotation();
            rot.Roll = 0;
            rot.Pitch += 65536 * 3 / 4;
            self.PlaySound(new ObjRef(self.Rand(2) == 0 ? "HPSounds.Critters_sfx.spiky_bush_shoot1" : "HPSounds.Critters_sfx.spiky_bush_shoot2"));
            for (int i = 0; i < numSpikes; i++)
            {
                rot.Yaw = 65536 / numSpikes * i;
                var loc = self.Location;
                loc.Z += self.DrawScale * 3f;
                var s = self.Spawn(typeof(SpikyPlantSpike), self, default, loc, rot) as SpikyPlantSpike;
                if (s == null) continue;
                s.iDamage = damage;
                s.Lift = lift;
                s.Speed = speed;
                s.DrawScale = self.DrawScale;
            }
        }

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        public partial class ReadyAndWaiting
        {
            public override void ShootSpikes(SpikyPlant self) =>
                ShootRing(self, self.PlayerHarry, self.NumberOfSpikes, self.SpikeDamage, self.SpikeLift, self.SpikeSpeed);

            /// <summary>Spell-proof and hidden; a wilted bush of the same size takes its place; destroyed.</summary>
            public override void KillMaimDestroy(SpikyPlant self)
            {
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.bHidden = true;
                var b = self.Spawn(typeof(SpikyBushNoThorns), null, default, self.Location, self.Rotation) as SpikyBushNoThorns;
                if (b != null)
                {
                    b.SetCollisionSize(self.CollisionRadius, self.CollisionHeight);
                    b.DrawScale = self.DrawScale;
                }
                self.Destroy();
            }

            public override bool HandleSpellDiffindo(HPawn a, baseSpell spell, Vector vHitLocation)
            {
                var self = (SpikyPlant)a;
                self.ShootSpikes();
                self.KillMaimDestroy();
                return true;
            }

            public override void Bump(Actor a, Actor Other)
            {
                if (!(Other is harry)) return;
                var self = (SpikyPlant)a;
                Other.Acceleration = Vector.Zero;
                Other.Velocity = Vector.Zero;
                self.ShootSpikes();
                self.KillMaimDestroy();
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            /// <summary>Begin/Loop: sleep 0 or 1 s, the idle anim; outside cut scenes Harry within SightRadius → shoot, grow back.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpikyPlant)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(self.Rand(2));
                        return 2;
                    case 2:
                        self.PlayAnim("Idle");
                        self.FinishAnim();
                        return 3;
                    case 3:
                        if (!((self.PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false)
                            && Abs(VSize(self.Location - self.PlayerHarry.Location)) < self.SightRadius)
                        {
                            self.ShootSpikes();
                            self.GotoState("GrowBack");
                            return Stop;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }

        public partial class Wilted
        {
            public override void AnimEnd(Actor a)
            {
                a.SetCollision(true, false, false);
                a.SetCollisionSize(0f, 0f);
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                if (pc != 0) return Stop;
                a.bProjTarget = false;
                a.PlayAnim("wither");
                a.Sleep(1.0f);
                return 1;
            }
        }

        public partial class GrowBack
        {
            /// <summary>Not colliding, hidden, spell-proof; a thornless head of the same size shows instead.</summary>
            public override void ShowNoThorns(SpikyPlant self)
            {
                self.SetCollision(false, false, false);
                self.bHidden = true;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.noSpikesBush = self.Spawn(typeof(SpikyHeadnoSpikes), null, default, self.Location, self.Rotation) as SpikyHeadnoSpikes;
                if (self.noSpikesBush != null)
                {
                    self.noSpikesBush.SetCollisionSize(self.CollisionRadius, self.CollisionHeight);
                    self.noSpikesBush.DrawScale = self.DrawScale;
                }
            }

            public override void ShowThorns(SpikyPlant self)
            {
                self.bHidden = false;
                self.noSpikesBush?.Destroy();
                self.SetCollision(true, true, true);
                self.eVulnerableToSpell = ESpellType.SPELL_Diffindo;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpikyPlant)a;
                switch (pc)
                {
                    case 0:
                        self.ShowNoThorns();
                        self.Sleep(self.durationNoSpikes);
                        return 1;
                    case 1:
                        self.ShowThorns();
                        self.Sleep(0.05f);
                        return 2;
                    case 2:
                        self.GotoState("ReadyAndWaiting");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SpikyPlantSpike: flies (falling physics, lifted by Lift uu/s²), turns along its path,
    /// hurts Harry on touch ('Spiked'), gone on landing or hitting a wall. Its smoke trail is presentation (spawned, follows).</summary>
    public partial class SpikyPlantSpike
    {
        public partial class Flying
        {
            public override void Disintegrate(SpikyPlantSpike self) => self.Destroy();

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpikyPlantSpike)a;
                if (self.Physics != EPhysics.PHYS_Falling) return;
                var d = self.Location - self.prev_location;
                if (VSize2D(d) > 0.5f)
                {
                    var r = d.Rotation();
                    r.Pitch += self.start_pitch;
                    self.SetRotation(r);
                    self.prev_location = self.Location;
                }
                self.Velocity.Z += self.Lift * DeltaTime;
                self.Smoke?.Move(self.Location - self.Smoke.Location);
            }

            public override void Touch(Actor a, Actor Other)
            {
                var self = (SpikyPlantSpike)a;
                if (!(Other is harry)) return;
                Other.TakeDamage(self.iDamage, self.Owner as Pawn, self.Location, self.Velocity * 1f, "Spiked");
                self.Disintegrate();
            }

            public override void Landed(Actor a, Vector HitNormal) => ((SpikyPlantSpike)a).Disintegrate();
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => ((SpikyPlantSpike)a).Disintegrate();

            /// <summary>Speed along the rotation turned back down by 3/4 of a pitch turn; the smoke trail.</summary>
            public override void BeginState(Actor a)
            {
                var self = (SpikyPlantSpike)a;
                self.start_location = self.Location;
                self.prev_location = self.Location;
                self.flight_direction = self.Rotation;
                self.flight_direction.Pitch -= 65536 * 3 / 4;
                self.Velocity.X = self.Speed;
                self.Velocity = Rot(self.Velocity, self.flight_direction);
                self.start_pitch = self.Rotation.Pitch + 16384;
                self.Smoke = self.Spawn(typeof(SpikyBushSmoke), null, default, self.Location) as SpikyBushSmoke;
                self.Smoke?.SetPhysics(EPhysics.PHYS_Trailer);
            }
        }
    }

    /// <summary>Hand port of hgame.SpikyBushNoThorns (the wilted bush: wither, the wilt sound; collision off after the anim).</summary>
    public partial class SpikyBushNoThorns
    {
        public partial class Wilted
        {
            public override void AnimEnd(Actor a)
            {
                a.SetCollision(false, false, false);
                a.SetCollisionSize(0f, 0f);
            }

            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.PlayAnim("wither");
                        a.Sleep(1.0f);
                        return 1;
                    case 1:
                        a.PlaySound(new ObjRef("HPSounds.Critters_sfx.spiky_bush_wilt"), SoundSlot.None);
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SpikyPlantStem: shrinks to 0.75 by 0.1 per tick.</summary>
    public partial class SpikyPlantStem
    {
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (DrawScale > 0.75f) DrawScale -= scaleIncrement;
            else if (DrawScale < 0.75f) DrawScale = 0.75f;
        }
    }
}
