using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Simulation;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>
    /// M3: the presentation views of the real simulation on Lev_Tut1 (ambient sounds, travel properties, level-flow
    /// parsing, HUD rendering through the Engine.Canvas port, save snapshot round trip). Skipped without the HP1 data.
    /// </summary>
    public sealed class M3SimPresentationTests
    {
        static HPSimulation LoadTut1()
        {
            var root = GameContentSource.FindHp1Root();
            if (root == null) Assert.Ignore("HP1 data not present");
            var sim = HPSimulation.Load(root, "Lev_Tut1");
            Assert.That(sim.AddPlayer(0), Is.True);
            return sim;
        }

        [Test]
        public void AmbientSounds_AreTheLevelsAmbientActors()
        {
            var sim = LoadTut1();
            var l = new List<AmbientSoundState>();
            sim.ReadAmbientSounds(l);
            // Lev_Tut1 places 8 AmbientSound actors (actors.json); other actors may carry an AmbientSound as well.
            Assert.That(l.Count, Is.GreaterThanOrEqualTo(8));
            var a5 = l.FirstOrDefault(a => a.Sound == "HPSounds.Hub1_sfx.AMB_busy_school" && a.SoundRadius == 32 && a.SoundVolume == 100 && a.SoundPitch == 55);
            Assert.That(a5.Sound, Is.Not.Null, "AmbientSound5/0 fields as placed");
        }

        [Test]
        public void TravelProperties_OfHarry_IncludeTheCounters()
        {
            var sim = LoadTut1();
            var t = sim.CaptureTravel(0);
            Assert.That(t, Is.Not.Null);
            // HPBase.baseHarry: var travel float lifePotions; var travel int numBeans, numStars; house points …
            Assert.That(t.Values.Keys.Any(k => string.Equals(k, "numBeans", System.StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(",", t.Values.Keys));
            // Round trip into a second simulation's Harry.
            var f = HPSimulation.Field(sim.Host.PawnOf(0).GetType(), "numBeans");
            f.SetValue(sim.Host.PawnOf(0), 17);
            t = sim.CaptureTravel(0);
            var next = LoadTut1();
            next.ApplyTravel(0, t);
            Assert.That(f.GetValue(next.Host.PawnOf(0)), Is.EqualTo(17));
        }

        [Test]
        public void LevelFlow_MapOfUrl()
        {
            Assert.That(HPSimulation.MapOfUrl("Lev_tut1b.unr"), Is.EqualTo("Lev_tut1b"));
            Assert.That(HPSimulation.MapOfUrl("Lev_Tut1b?load=1"), Is.EqualTo("Lev_Tut1b"));
            Assert.That(HPSimulation.MapOfUrl(" Lev2_HogFront.unr#x "), Is.EqualTo("Lev2_HogFront"));
        }

        [Test]
        public void SaveInfo_And_SnapshotRoundTrip()
        {
            var sim = LoadTut1();
            for (int i = 0; i < 30; i++) sim.Step(sim.Tick, new[] { PlayerInputFrame.Neutral, PlayerInputFrame.Neutral, PlayerInputFrame.Neutral });
            var info = sim.ReadSaveInfo();
            Assert.That(info.CurrentLevel, Is.EqualTo("Lev_Tut1"));
            var save = new SaveGame { Map = "Lev_Tut1", Tick = sim.Tick, Info = info, Snapshot = sim.Snapshot() };
            var back = SaveGame.FromBytes(save.ToBytes());
            var other = LoadTut1();
            other.Restore(back.Snapshot);
            Assert.That(other.Tick, Is.EqualTo(sim.Tick));
            Assert.That(other.Snapshot(), Is.EqualTo(sim.Snapshot()), "restored world = saved world");
        }
    }
}
