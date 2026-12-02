using HP.Sim;
using HP.Sim.Engine;

// H2.8 (Adv7SlythComRoom): Polyjuice — HarryToGoyleTrigger turns Harry into Goyle (and back), harry.SetNewMesh.
// Sources: work/hp2/src/hgame/HarryToGoyleTrigger.uc, hgame.harry.SetNewMesh / SpawnParticles.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.HarryToGoyleTrigger: sending its event (triggered with bSendEventOnEvent) instead
    /// plays the magic: particles on Harry, bIsGoyle set (or cleared with bChangeToHarry), after ParticlesWaitingTime
    /// the mesh changes.</summary>
    public partial class HarryToGoyleTrigger
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>hgame.HarryToGoyleTrigger.PostBeginPlay (no Super call in the original): the first harry.</summary>
        public override void Global_PostBeginPlay()
        {
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
        }

        /// <summary>hgame.HarryToGoyleTrigger.TriggerEvent: the magic instead of the event.</summary>
        public override void TriggerEvent(Name EventName, Actor Other, Pawn EventInstigator) => GotoState("stateMagic");

        /// <summary>
        /// Not the original (co-op, AD1 of M4 / H2.8 §2 step 6): every Harry turns into Goyle (or back) — the original has
        /// one Harry; single player is unchanged (the list is player 1's Harry alone).
        /// </summary>
        System.Collections.Generic.IEnumerable<harry> Harrys()
        {
            yield return PlayerHarry;
            foreach (var h in AllActors<harry>()) if (h != PlayerHarry && h.PlayerIndex > 0) yield return h;
        }

        public partial class stateMagic
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (HarryToGoyleTrigger)a;
                switch (pc)
                {
                    case 0:
                        if (self.PlayerHarry == null) return Stop;
                        foreach (var h in self.Harrys())
                        {
                            h.SpawnParticles(self.Particles);
                            h.bIsGoyle = !self.bChangeToHarry;
                        }
                        self.Sleep(self.ParticlesWaitingTime);
                        return 1;
                    case 1:
                        foreach (var h in self.Harrys()) h.SetNewMesh();
                        self.GotoState("NormalTrigger");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class harry
    {
        /// <summary>hgame.harry.SetNewMesh: Harry's mesh ↔ Goyle's (DrawScale 1.15).</summary>
        public virtual void SetNewMesh()
        {
            var harryMesh = new ObjRef("HPModels.skharryMesh");
            var goyleMesh = new ObjRef("HPModels.skGoyleMesh");
            if (bIsGoyle && Mesh == harryMesh)
            {
                Mesh = goyleMesh;
                DrawScale = 1.15f;
            }
            if (!bIsGoyle && Mesh == goyleMesh)
            {
                Mesh = harryMesh;
                DrawScale = 1.0f;
            }
        }

        /// <summary>hgame.harry.SpawnParticles: at Harry, unrotated.</summary>
        public virtual void SpawnParticles(System.Type Particles) => Spawn(Particles, null, default, Location, new Rotator(0, 0, 0));
    }

    /// <summary>Hand port of hgame.TriggerTurnOnAllSpells (Ch7Gryffindor): touched by Harry or triggered → every spell
    /// usable in this level (bNoSpellBookCheck).</summary>
    public partial class TriggerTurnOnAllSpells
    {
        public virtual void ProcessTrigger()
        {
            if (Level.PlayerHarryActor is harry h) h.bNoSpellBookCheck = true;
            foreach (var partner in AllActors<harry>())
                if (partner.PlayerIndex > 0) partner.bNoSpellBookCheck = true;
        }

        public partial class Waiting
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((TriggerTurnOnAllSpells)a).ProcessTrigger();

            public override void Touch(Actor a, Actor Other)
            {
                a.Global_Touch(Other);
                if (Other == a.Level.PlayerHarryActor) ((TriggerTurnOnAllSpells)a).ProcessTrigger();
            }
        }
    }
}
