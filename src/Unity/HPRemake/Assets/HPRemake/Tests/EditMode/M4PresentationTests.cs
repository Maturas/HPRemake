using HPRemake.Simulation;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>M4.0 §3 presentation rules that need no level data.</summary>
    public sealed class M4PresentationTests
    {
        [Test]
        public void Player1OnlyFlag_RoundTripsToTheClient()
        {
            var f = new PresentationFrame();
            f.Slots[0] = new SlotPresentation { Present = true, Player1Only = true, PawnState = "SpellLearning" };
            f.Slots[1] = new SlotPresentation { Present = true, Player1Only = true };
            var sections = PresentationCodec.Encode(f);
            var all = new byte[sections.Length + 1][];
            all[0] = new byte[0];
            System.Array.Copy(sections, 0, all, 1, sections.Length);
            var rp = new RemotePresentation();
            rp.Store(10, all, 1);
            Assert.That(rp.Select(10));
            Assert.That(rp.InPlayer1OnlySection());
            Assert.That(rp.Current.Slots[1].Player1Only);
            Assert.That(rp.InCutScene(0), Is.False, "flags stay independent");

            f.Slots[0].Player1Only = false;
            f.Slots[1].Player1Only = false;
            sections = PresentationCodec.Encode(f);
            System.Array.Copy(sections, 0, all, 1, sections.Length);
            rp.Store(11, all, 1);
            Assert.That(rp.Select(11));
            Assert.That(rp.InPlayer1OnlySection(), Is.False);
        }

        [TestCase("Lev_Tut2", "Lev_Tut3")]
        [TestCase("lev_tut2.unr", "Lev_Tut3")]
        [TestCase("Lev2_RemChase", "Lev2_HogFront_3")]
        [TestCase("Lev2_Quid1", "Lev3_Intro")]
        [TestCase("Lev3_Quid2", "Lev4_Sneak")]
        [TestCase("Lev5_FlyKeys", "Lev5_Chess")]
        public void BroomLevels_ContinueToTheNextMapInPlayOrder(string url, string expected)
        {
            string map = HPSimulation.ResolveTravel(HPSimulation.MapOfUrl(url), out var skipped);
            Assert.That(map, Is.EqualTo(expected).IgnoreCase);
            Assert.That(skipped, Has.Count.EqualTo(1));
        }

        [Test]
        public void WalkingLevels_AreNotRedirected()
        {
            Assert.That(HPSimulation.ResolveTravel("Lev_Tut1b", out var skipped), Is.EqualTo("Lev_Tut1b"));
            Assert.That(skipped, Is.Null);
            bool old = HPSimulation.SkipBroomLevels;
            try
            {
                HPSimulation.SkipBroomLevels = false;
                Assert.That(HPSimulation.ResolveTravel("Lev_Tut2", out skipped), Is.EqualTo("Lev_Tut2"), "switch off: broom levels load");
            }
            finally { HPSimulation.SkipBroomLevels = old; }
        }
    }
}
