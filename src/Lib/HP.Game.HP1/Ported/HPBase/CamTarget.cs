using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.CamTarget (work/hp1/src/HPBase/CamTarget.uc) state seeking: the point the follow camera
    /// keeps Harry between (spawned by Harry.makeCamTarget). BossFollow/Free are generated stubs.
    /// </summary>
    public partial class CamTarget
    {
        /// <summary>auto state HPBase.CamTarget.seeking.</summary>
        public partial class seeking
        {
            /// <summary>HPBase.CamTarget.seeking.startup: find the player; default offset (100,0,50).</summary>
            public override void startup(CamTarget self)
            {
                // foreach AllActors(class'baseHarry', p) { if (p.bIsPlayer && p != Self) break; } — None if no break.
                self.P = null;
                // Not the original (co-op): a camera target spawned by a player Harry (Harry.makeCamTarget, Owner = that
                // Harry) follows its own Harry; the original takes the first player Harry, i.e. player 1's. With one player
                // both are the same Harry.
                if (self.Owner is baseHarry own && own.bIsPlayer && own.PlayerIndex > 0) { self.P = own; }
                else
                foreach (var h in self.AllActors<baseHarry>())
                    if (h.bIsPlayer && h != (Actor)self) { self.P = h; break; }
                self.TargetOffset = new Vector(100f, 0f, 50f);
                self.OldRecTargetLocation = Vector.Zero;
                self.bInPlayerAiming = false;
            }

            /// <summary>HPBase.CamTarget.seeking.Touch: empty.</summary>
            public override void Touch(Actor self, Actor Other) { }

            /// <summary>HPBase.CamTarget.seeking.HitWall: empty.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            /// <summary>HPBase.CamTarget.seeking.Tick: setTarget(DeltaTime).</summary>
            public override void Tick(Actor a, float DeltaTime) => ((CamTarget)a).setTarget(DeltaTime);

            /// <summary>HPBase.CamTarget.seeking.TakeDamage: empty.</summary>
            public override void TakeDamage(Actor self, int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

            /// <summary>
            /// HPBase.CamTarget.seeking.setTarget: offset height eases back to 50 while Harry moves (mouse look raises or
            /// lowers it while he stands), then the target is placed at Harry + offset turned by his ViewRotation.
            /// </summary>
            public override void setTarget(CamTarget self, float deltatime)
            {
                var p = self.P;
                if (self.bInPlayerAiming) self.bInPlayerAiming = false;
                if (p.bStationary)
                {
                    if (p.SmoothMouseY < -256f && self.TargetOffset.Z > 0f)
                    {
                        self.TargetOffset.Z = self.TargetOffset.Z - 4f;
                        if (self.TargetOffset.Z < 0f) self.TargetOffset.Z = 0f;
                    }
                    if (p.SmoothMouseY > 256f && self.TargetOffset.Z < 150f)
                    {
                        self.TargetOffset.Z = self.TargetOffset.Z + 4f;
                        if (self.TargetOffset.Z > 150f) self.TargetOffset.Z = 150f;
                    }
                }
                else
                {
                    if (self.TargetOffset.Z < 50f) self.TargetOffset.Z = self.TargetOffset.Z + 2f;
                    else if (self.TargetOffset.Z > 50f) self.TargetOffset.Z = self.TargetOffset.Z - 2f;
                }
                Vector offset = Rot(self.TargetOffset, p.ViewRotation);
                Vector tloc = p.Location;
                tloc = tloc + offset;
                if (tloc.Z < p.Location.Z) self.TargetOffset.Z = self.TargetOffset.Z + 2f;
                if (tloc.Z > p.Location.Z + 150f) self.TargetOffset.Z = self.TargetOffset.Z - 2f;

                offset = tloc - self.Location;
                if (p.IsInState("PlayerAiming"))
                {
                    if (VSize(offset) > 30f)
                    {
                        offset = (VSize(offset) - 30f) * Normal(offset);
                        self.SetLocation(offset + self.Location);
                    }
                }
                else self.SetLocation(offset + self.Location);
                // BaseHUD(p.MyHUD).DebugVal*: debug overlay only.
            }

            static readonly string[] _labels = { "Begin", "SeekLoop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.CamTarget.seeking state code: Begin: startup(); SeekLoop: Sleep(0.001); goto SeekLoop.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CamTarget)a;
                switch (pc)
                {
                    case 0:
                        self.startup();
                        goto case 1;
                    case 1:
                        self.Sleep(0.001f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
