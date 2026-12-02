using HPRemake.Game;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>hp1net (owner feedback on HP1 online co-op, 2026-11-19): items 2 and 3 at the table/rule level.</summary>
    public sealed class Hp1NetFeedbackTests
    {
        /// <summary>Item 2: no "Waiting for other players" notice; the spectator notice stays.</summary>
        [Test]
        public void PartyNotice_OnlyWhileSpectating()
        {
            Assert.That(GameUi.PartyNotice(false), Is.Null, "no notice outside a player-1-only section (no waiting label)");
            Assert.That(GameUi.PartyNotice(true), Is.EqualTo("Watching player 1"));
        }

        /// <summary>Item 3: co-op Ron/Hermione (Harry pawns) strafe with HP2 Harry's strafes first, not the duel side-steps.</summary>
        [Test]
        public void CoopPartners_StrafeWithHarrysStrafes()
        {
            foreach (var c in new[] { Hp2Characters.Ron, Hp2Characters.Hermione })
            {
                Assert.That(c.BorrowHarry, $"{c.Name} borrows HP2 Harry's set");
                Assert.That(c.Sequences["StrafeRight"][0], Is.EqualTo("harry:StrafeRight"), c.Name);
                Assert.That(c.Sequences["StrafeLeft"][0], Is.EqualTo("harry:StrafeLeft"), c.Name);
            }
        }
    }
}
