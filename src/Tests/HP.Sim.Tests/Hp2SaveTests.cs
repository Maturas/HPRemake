using HP.Game.HP2;
using HP.Game.HP2.FrontEnd;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2 "UI and saves" (agent hp2ui): HP2 saves (Hp2SaveFlow / Hp2GameState: the world snapshot plus the game state) and
/// the data side of the book's pages (Hp2FrontEnd, Hp2MapPage, Hp2FolioPage).
/// </summary>
public class Hp2SaveTests
{
    readonly ITestOutputHelper _o;
    public Hp2SaveTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> Ch1Travel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };

    /// <summary>The scripted input of tick <paramref name="t"/>: walk forward, turn, jump now and then (the same for every run).</summary>
    static List<DeviceInput> Input(int t)
    {
        var d = new DeviceInput();
        if (t % 240 < 120) d.aForward = 1f;
        if (t % 360 >= 200 && t % 360 < 260) d.aTurn = 0.6f;
        if (t % 300 == 150) d.Buttons = DeviceButtons.Jump;
        return new List<DeviceInput> { d };
    }

    static void Step(SimHost host, int from, int count)
    {
        for (int t = from; t < from + count; t++) host.Step(host.Tick, Input(t));
    }

    /// <summary>
    /// Save → load → the same future: Ch1Rictusempra after its arrival scene with house points, beans, a card, Rictusempra
    /// learned and a challenge high score; harry.SaveGame queued and settled (PreSaveGame / PostSaveGame), the snapshot and
    /// game state written to bytes; the original world runs on 600 ticks of scripted input; the save is loaded into a new
    /// world (the map with the entry travel, then the snapshot) and runs the same input: both end byte-identical. The game
    /// state carries the values and the entry travel.
    /// </summary>
    [SkippableFact]
    public void SaveLoadRoundTripIsDeterministic()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        var w = Hp2LevelFlow.LoadWithTravel(game, reg, "Ch1Rictusempra", Ch1Travel);
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int t = 0; t < 2500; t++) host.Step(host.Tick, null);
        var h = Assert.IsType<harry>(host.PawnOf(0));
        h.AddToSpellBook(typeof(spellFlipendo));
        h.AddToSpellBook(typeof(spellRictusempra));
        h.managerStatus.AddHPointsG(25);
        h.managerStatus.AddHPointsS(10);
        h.managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), 17);
        var bronze = (StatusItemWizardCards)h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards));
        int cardId = 0;
        for (int id = 1; id < 120 && cardId == 0; id++)
        {
            var c = bronze.GetCardClassFromId(id);
            if (c != null && typeof(BronzeCards).IsAssignableFrom(c)) cardId = id;
        }
        Assert.NotEqual(0, cardId);
        h.managerStatus.GiveCardToHarry(cardId);
        h.ChallengeScores[0].nHighScore = 42;
        h.ChallengeScores[0].nMaxScore = 120;
        Step(host, 0, 30);

        h.SaveGame();
        Assert.True(Hp2SaveFlow.QueuedSave(w));
        Assert.True(Hp2SaveFlow.SettleQueuedSave(w));
        Assert.False(h.bQueuedToSaveGame);
        Assert.Equal("", h.PreviousLevelName);   // harry.PreSaveGame
        var snap = host.Snapshot();
        var stateBytes = Hp2SaveFlow.Capture(w).ToBytes();
        int savedTick = host.Tick;
        _o.WriteLine($"save at tick {savedTick}: snapshot {snap.Length} B, game state {stateBytes.Length} B");

        Step(host, 30, 600);
        var endA = host.Snapshot();
        var hA = (harry)host.PawnOf(0);
        var fieldsA = Fields(w);
        _o.WriteLine($"run A: tick {host.Tick}, Harry {hA.Location} {hA.GetStateName()}");

        var st = Hp2GameState.FromBytes(stateBytes);
        Assert.Equal("Ch1Rictusempra", st.Map, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("GSTATE030", st.CurrentGameState, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(25, st.HousePoints[0]);
        Assert.Equal(10, st.HousePoints[3]);
        Assert.Equal(17, st.Beans);
        Assert.Equal(1, st.BronzeCards);
        Assert.Contains("spellRictusempra", st.Spells);
        Assert.Contains("spellFlipendo", st.Spells);
        Assert.Equal(42, st.ChallengeHighScores[0]);
        Assert.NotNull(st.EntryTravel);
        Assert.Equal("GSTATE030", (string)st.EntryTravel["CurrentGameState"], StringComparer.OrdinalIgnoreCase);

        var w2 = Hp2SaveFlow.Load(game, reg, st, snap);
        var host2 = new SimHost(w2);
        Assert.Equal(savedTick, host2.Tick);
        Assert.Equal(snap, host2.Snapshot());
        var h2 = Assert.IsType<harry>(host2.PawnOf(0));
        Assert.Equal(25, Hp2FrontEnd.HousePoints(h2)[0]);
        Assert.True(h2.SpellBook.Contains(typeof(spellRictusempra)));
        Assert.Equal("GSTATE030", (string)Hp2LevelFlow.EntryTravel(w2)["CurrentGameState"], StringComparer.OrdinalIgnoreCase);
        Step(host2, 30, 600);
        var hB = (harry)host2.PawnOf(0);
        _o.WriteLine($"run B: tick {host2.Tick}, Harry {hB.Location} {hB.GetStateName()}");
        Assert.Equal(hA.Location, hB.Location);
        var fieldsB = Fields(w2);
        // CutScript's cue counter is process-wide (tests running in parallel advance it too): the generated cue names
        // ("_<n>UniqueCue") are compared as names only — they are matched among themselves, the number carries no state.
        static string Norm(string v) => v == null ? null : System.Text.RegularExpressions.Regex.Replace(v, @"_\d+UniqueCue", "_UniqueCue");
        int diffs = 0;
        foreach (var kv in fieldsA)
            if (!fieldsB.TryGetValue(kv.Key, out var vb) || Norm(vb) != Norm(kv.Value)) { if (diffs++ < 25) _o.WriteLine($"diff {kv.Key}: A={kv.Value} B={(vb ?? "<none>")}"); }
        foreach (var k in fieldsB.Keys) if (!fieldsA.ContainsKey(k) && diffs++ < 25) _o.WriteLine($"diff {k}: only in B");
        _o.WriteLine($"{diffs} differing fields; snapshots byte-identical: {endA.AsSpan().SequenceEqual(host2.Snapshot())}");
        Assert.Equal(0, diffs);
    }

    /// <summary>Every snapshot field of every actor as text ("index:class.field" → value), for diagnostics.</summary>
    static Dictionary<string, string> Fields(World w)
    {
        var d = new Dictionary<string, string>();
        int i = 0;
        foreach (var a in w.Actors)
        {
            if (a == null || a.bDeleteMe) continue;
            string p = $"{i++}:{a.ObjectName}({a.GetType().Name})";
            d[p + ".@state"] = a.GetStateName().ToString() + "/" + a.CodePC + "/" + a.LatentAction;
            foreach (var f in Snapshot.Layout.For(a.GetType()).Fields)
            {
                var v = f.GetValue(a);
                // a reference to a destroyed actor is written as none (Snapshot.ActorRef)
                string s = v is Actor ar ? (ar.bDeleteMe ? null : ar.ObjectName.ToString()) : v is Array arr ? string.Join(",", arr.Cast<object>().Select(x => x is Actor xa ? (xa.bDeleteMe ? "" : xa.ObjectName.ToString()) : x?.ToString())) : v?.ToString();
                d[p + "." + f.Name] = s;
            }
        }
        return d;
    }

    /// <summary>Travel values (Travel.Capture of a Harry with cards, spells, status arrays) survive the value encoding.</summary>
    [SkippableFact]
    public void TravelValuesRoundTrip()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        var w = Hp2LevelFlow.LoadWithTravel(game, reg, "Ch1Rictusempra", Ch1Travel);
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int t = 0; t < 60; t++) host.Step(host.Tick, null);
        var h = (harry)host.PawnOf(0);
        h.AddToSpellBook(typeof(spellRictusempra));
        h.managerStatus.AddHPointsG(5);
        h.PreClientTravel();
        var values = Hp2LevelFlow.CaptureTravel(h, reg);
        var back = Snapshot.RestoreValues(Snapshot.SaveValues(values));
        Assert.Equal(values.Count, back.Count);
        foreach (var kv in values)
        {
            Assert.True(back.ContainsKey(kv.Key), kv.Key);
            var b = back[kv.Key];
            if (kv.Value is Array a)
            {
                var ab = Assert.IsAssignableFrom<Array>(b);
                Assert.Equal(a.Length, ab.Length);
                for (int i = 0; i < a.Length; i++) Assert.Equal(a.GetValue(i), ab.GetValue(i));
            }
            else Assert.Equal(kv.Value, b);
        }
        _o.WriteLine($"{values.Count} travel values round-trip ({Snapshot.SaveValues(values).Length} B)");
    }

    /// <summary>
    /// The pages' data (FEHousepointsPage, FEChallengesPage, FEDuelPage, FEQuidPage, FEFolioPage, FEMapPage) read from a
    /// Harry in Grandstaircase_hub: house points, a won challenge, the duel ranking (GSTATE 145 unlocks every duelist), the
    /// Quidditch unlocks, the folio's bronze page with a card selected, and the map page of the level.
    /// </summary>
    [SkippableFact]
    public void BookPagesReadHarry()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        var w = Hp2LevelFlow.LoadWithTravel(game, reg, "Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" });
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int t = 0; t < 60; t++) host.Step(host.Tick, null);
        var h = (harry)host.PawnOf(0);

        h.managerStatus.AddHPointsG(30);
        h.managerStatus.AddHPointsH(20);
        h.managerStatus.AddHPointsR(15);
        h.managerStatus.AddHPointsS(40);
        Assert.Equal(new[] { 30, 20, 15, 40 }, Hp2FrontEnd.HousePoints(h));

        var ch = Hp2FrontEnd.Challenges(h, out bool any);
        Assert.False(any);
        h.ChallengeScores[2].nHighScore = 77; h.ChallengeScores[2].nMaxScore = 90;
        ch = Hp2FrontEnd.Challenges(h, out any);
        Assert.True(any);
        Assert.True(ch[2].Shown);
        Assert.Equal((77, 90), (ch[2].HighScore, ch[2].MaxScore));
        Assert.False(ch[0].Shown);

        var rows = Hp2FrontEnd.DuelRanking(h, out int harryRow);
        Assert.Equal(10, harryRow);   // harry.default.curWizardDuelRank: not on the ladder yet
        Assert.Equal(Enumerable.Range(0, 10), rows);
        h.curWizardDuelRank = 3;
        h.CurrentGameState = "GSTATE145";
        rows = Hp2FrontEnd.DuelRanking(h, out harryRow);
        Assert.Equal(3, harryRow);
        Assert.Equal(new[] { 0, 1, 2, 10, 3, 4, 5, 6, 7, 8 }, rows);
        Assert.Equal(0, h.lastUnlockedDuelist);

        h.CurrentGameState = "GSTATE080";
        var q = Hp2FrontEnd.QuidMatches(h, true, out bool fromMenu, out bool nimbus, out bool armour);
        Assert.True(fromMenu);
        Assert.Equal(new[] { false, false, false, true, true, true }, q.Select(m => m.Locked));
        Assert.False(nimbus);
        h.managerStatus.AddNimbus(1);
        Hp2FrontEnd.QuidMatches(h, false, out fromMenu, out nimbus, out armour);
        Assert.True(nimbus);
        Assert.False(fromMenu);

        var folio = new Hp2FolioPage();
        folio.Open(h);
        Assert.Equal("0/50", folio.strCardCountBronze);
        Assert.All(folio.SmallCard, c => Assert.Equal(Hp2FolioPage.MissingSmall, c));
        var bronze = (StatusItemWizardCards)h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards));
        var ids = new List<int>();
        for (int id = 1; id < 120 && ids.Count < 12; id++)
        {
            var c = bronze.GetCardClassFromId(id);
            if (c != null && typeof(BronzeCards).IsAssignableFrom(c)) ids.Add(id);
        }
        foreach (var id in ids) h.managerStatus.GiveCardToHarry(id);
        folio.Open(h);
        _o.WriteLine($"folio: {folio.strCardCountBronze} page {folio.nCurrPage} item {folio.nCurrItemOnPage} large {folio.LargeCard} desc {folio.DescriptionId}");
        Assert.Equal(Hp2FolioPage.ECardGroup.CardGroup_Bronze, folio.CurrCardGroup);
        Assert.Equal($"{ids.Count}/50", folio.strCardCountBronze);
        Assert.Equal(1, folio.nBronzeHealthBars);
        Assert.Equal(1, folio.nCurrPage);   // 12 cards: the second page, its last card selected
        Assert.Equal(1, folio.nCurrItemOnPage);
        Assert.NotEqual(Hp2FolioPage.MissingBig, folio.LargeCard);
        Assert.False(string.IsNullOrEmpty(folio.DescriptionId));
        Assert.True(folio.Click("back"));
        Assert.Equal(0, folio.nCurrPage);
        Assert.Equal("11 - 20", folio.NextPageLabel);
        Assert.True(folio.Click("card4"));
        Assert.NotEqual(Hp2FolioPage.MissingSmall, folio.SmallCard[4]);
        Assert.True(folio.Click("gold"));
        Assert.False(folio.ForwardShown);
        Assert.Equal("0/11", folio.strCardCountGold);

        var map = new Hp2MapPage();
        map.Open(h);
        _o.WriteLine($"map: {map.UnrName} marker {map.MarkerTag ?? "-"} page {map.CurrPage} Harry shown {map.HarryShown} at {map.HarryLocX},{map.HarryLocY}");
        Assert.Equal(2, map.CurrPage);   // Grandstaircase_hub: map 2
        Assert.Equal(33, map.Buttons.Count);   // 5 + 10 + 11 + 7 (FEMapPage.Created)
        Assert.Equal(11, map.PageButtons().Count());
        int down = Enumerable.Range(map.MapButtonIdx[2], map.NumMapButtons[2]).First(i => map.Buttons[i].MapLink == 1);
        Assert.True(map.Click(down));
        Assert.Equal(1, map.CurrPage);
        Assert.False(map.HarryShown);
    }
}
