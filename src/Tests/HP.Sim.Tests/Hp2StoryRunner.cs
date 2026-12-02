using System.Globalization;
using System.Text;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// H2.13 (hp2story): a scripted story playthrough of HP2 in the simulation (single player, deterministic). The runner
/// follows the game's own level changes: each map is loaded with the travel properties the previous one left
/// (Hp2LevelFlow.CaptureTravel: GState, previous level, HUD counters, spells), so every hub is screened in the story's
/// GState as in play. What the player does is given per map and GState as <see cref="Beat"/> lists (the "hints" in
/// <see cref="Hp2Story"/>): the golden scripts' input (replayed relative to the arrival), teleports into a cut scene's
/// touch box, a level trigger fired as the launcher's callstate does, console sets, and test players (spell lessons,
/// duels, Quidditch). **Test help, not the original (labelled):** Harry takes no damage (the console's bFraserMode) so a
/// death does not reload; the skip key is held while a cut scene plays (the player's own skip) unless a beat replays a
/// golden script, which keeps the recorded timing; teleports stand in for walking between triggers.
/// Each leg records: arrival, the travel it ends in (or why it stopped: a stuck state, the budget), the GState in and
/// out, the unported functions first reached there, cut-script errors.
/// </summary>
internal sealed class Hp2StoryRunner
{
    /// <summary>A test player's tick: adds its input to <paramref name="din"/>; true when it acted.</summary>
    internal delegate bool BotThink(World w, harry h, int t, ref DeviceInput din);

    /// <summary>One thing the player does. Unless <see cref="Now"/>, it waits until Harry has had control for
    /// <see cref="Idle"/> ticks with no cut scene playing.</summary>
    internal sealed class Beat
    {
        public string Text;
        public Action<H22FlowTests.Run, harry> Do;
        public bool Now;
        public int Idle = 30;
        /// <summary>A golden script replayed from the arrival (frame = Arrival + leg tick); the skip key stays off.</summary>
        public LauncherScript Script;
        public int Arrival, Start;
        /// <summary>Test adaptation run at every script frame (after the script's own actions).</summary>
        public Action<H22FlowTests.Run, harry, int> Each;
        public int Until = int.MaxValue;
        /// <summary>A route the walking test player (<see cref="Hp2Autopilot"/>) runs; the beats after it wait until it is done.</summary>
        public List<Hp2Autopilot.Waypoint> Route;
        /// <summary>A test player started by this beat that thinks every tick after the walking test player; input it
        /// returns true for is used instead of the other players'.</summary>
        public BotThink Bot;
        public override string ToString() => Text;
    }

    internal sealed class LegResult
    {
        public int No;
        public string Map, GsIn, GsOut, Travel, Stop, Key;
        public int Ticks, GlobalStart;
        public List<string> NewUnported = new();
        public List<string> CutErrors = new();
        public List<string> Notes = new();
    }

    public readonly StringBuilder Log = new();
    public readonly List<LegResult> Legs = new();
    public bool PreventDamage { get; init; } = true;
    public bool CreditsShown;
    /// <summary>The last leg's world and host (for checks after a single-leg run).</summary>
    public World LastWorld;
    public SimHost LastHost;
    public int Global;
    readonly Dictionary<string, int> _visits = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _seen = new();

    static readonly Unreal.Formats.Core.GameData Game = TestData.RequireHP2();
    static ClassRegistry Reg => H22FlowTests.Registry(Game);

    static string Gs(Dictionary<string, object> t) => t != null && t.TryGetValue("CurrentGameState", out var v) ? ((string)v ?? "").ToUpperInvariant() : "(map)";

    /// <summary>Runs from <paramref name="map"/> (fresh start: null travel) following the level changes, at most
    /// <paramref name="maxLegs"/> legs or until the credits.</summary>
    public void Play(string map, Dictionary<string, object> travel, Func<string, string, int, Hp2StoryRunner, List<Beat>> hints, int maxLegs = 200, int legBudget = 30000)
    {
        for (int n = 0; n < maxLegs && map != null; n++)
        {
            string gs = Gs(travel);
            string vkey = map + "@" + gs;
            _visits[vkey] = _visits.TryGetValue(vkey, out var c) ? c + 1 : 1;
            var beats = hints(map, gs, _visits[vkey], this) ?? new List<Beat>();
            LegResult r;
            Dictionary<string, object> next;
            try { r = RunLeg(n + 1, map, travel, beats, legBudget, out next); }
            catch (Exception e)
            {
                // No game data: the static data load throws SkipException (wrapped by the type initializer); let the test skip.
                if (e is Xunit.SkipException) throw;
                if (e.InnerException is Xunit.SkipException skip) throw new Xunit.SkipException(skip.Message);
                r = new LegResult { No = n + 1, Map = map, GsIn = gs, GsOut = "?", Stop = "EXCEPTION " + e.GetType().Name + ": " + e.Message + " @ " + e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("HP.Game.HP2"))?.Trim() };
                next = null;
            }
            r.Key = $"{vkey}#{_visits[vkey]}";
            Legs.Add(r);
            Log.AppendLine($"[{r.No:00}] {r.Map,-20} {r.GsIn,-10} → {r.GsOut,-10} {r.Ticks,6} ticks (global {r.GlobalStart}) {(r.Travel != null ? "travel " + r.Travel : "STOP " + r.Stop)}");
            foreach (var s in r.Notes) Log.AppendLine("       " + s);
            foreach (var s in r.NewUnported) Log.AppendLine("       unported " + s);
            foreach (var s in r.CutErrors.Take(8)) Log.AppendLine("       CutError " + s);
            if (CreditsShown || r.Travel == null) break;
            map = Hp2LevelFlow.MapOfUrl(r.Travel);
            travel = next;
        }
    }

    LegResult RunLeg(int no, string map, Dictionary<string, object> travel, List<Beat> beats, int budget, out Dictionary<string, object> next)
    {
        next = null;
        var r = new LegResult { No = no, Map = map, GsIn = Gs(travel), GlobalStart = Global };
        var w = Hp2LevelFlow.LoadWithTravel(Game, Reg, map, travel);
        var host = new SimHost(w);
        host.AddPlayer(0);
        var run = new H22FlowTests.Run { World = w, Host = host };
        int bi = 0, idle = 0, deaths = 0, sinceDone = 0;
        var playTicks = new Dictionary<CutScene, int>();
        Beat cur = null;
        var lesson = new LessonBot();
        var broom = map.Equals("Quidditch", StringComparison.OrdinalIgnoreCase) ? new H212QuidditchTests.BroomBot { From = 0 } : null;
        var duel = new DuelBot();
        var scripts = new List<Beat>();
        Hp2Autopilot pilot = null;
        BotThink bot = null;
        foreach (var b in beats) r.Notes.Add("beat: " + b.Text);
        r.Notes.Clear();
        for (int t = 1; t <= budget; t++)
        {
            var h = run.Host.PawnOf(0) as harry;
            if (h == null) { r.Stop = "no harry"; break; }
            if (PreventDamage) h.bFraserMode = true;   // whole-story run: no damage, no death reload
            foreach (var cs in w.AllActors<CutScene>()) { if (cs.bPlaying) playTicks[cs] = playTicks.TryGetValue(cs, out var pt) ? pt + 1 : 1; else playTicks.Remove(cs); }
            bool cutPlaying = playTicks.Count > 0;
            bool cutBusy = playTicks.Values.Any(v => v < 1500);   // a scene playing for 25 s with Harry free is taken as hung (see below)
            // control: Harry walks and no cut thread holds him (a level-start scene may keep "playing": e.g. Entryhall_hub GState070's
            // BaseCam FadeIn on an uncaptured camera never cues back, in the original too: hgame.TimedCue → BaseCam.CutCue → None)
            bool control = !cutBusy && h.GetStateName().ToString() == "PlayerWalking" && h.CutNotifyActor == null && !h.bInDuelingMode && !(h is BroomHarry);
            idle = control ? idle + 1 : 0;
            // beats: "now" beats and scripts start at once; others when Harry has had control long enough
            // a script runs from the tick it starts (its frame Arrival + 1 then) to its last action + 60; the beats after it wait
            bool walking = pilot != null && !pilot.Done && !pilot.Stuck;
            while (bi < beats.Count && !walking && !scripts.Any(s => s.Arrival + t - s.Start <= s.Until) && (beats[bi].Now || beats[bi].Script != null || idle >= beats[bi].Idle))
            {
                var b = beats[bi++];
                if (b.Script != null)
                {
                    b.Start = t - 1;
                    if (b.Until == int.MaxValue) b.Until = Math.Max(b.Script.LastFrame + 60, b.Script.ExitAfter);
                    scripts.Add(b);
                    r.Notes.Add($"{t}: script {b.Text} to {b.Until}");
                }
                else if (b.Route != null)
                {
                    r.Notes.Add($"{t}: walk {b.Text} ({b.Route.Count} waypoints)");
                    if (pilot != null) foreach (var l in pilot.Log) r.Notes.Add("       " + l);
                    pilot = new Hp2Autopilot(b.Route);
                    b.Do?.Invoke(run, h);
                }
                else if (b.Bot != null) { r.Notes.Add($"{t}: bot {b.Text}"); bot = b.Bot; }
                else { r.Notes.Add($"{t}: {b.Text}"); b.Do?.Invoke(run, h); }
                idle = 0;
                sinceDone = 0;
                if (!b.Now) break;
            }
            sinceDone = control || h.bInDuelingMode || h is BroomHarry || scripts.Any(s => s.Arrival + t - s.Start <= s.Until) ? 0 : sinceDone + 1;
            var inputs = new List<DeviceInput>();
            var din = new DeviceInput();
            bool scripted = false;
            foreach (var s in scripts)
            {
                int sf = s.Arrival + t - s.Start;
                if (sf > s.Until) continue;
                scripted = true;
                s.Script.Before(run, sf);
                s.Each?.Invoke(run, h, sf);
                din = s.Script.Input(sf);
            }
            if (!scripted)
            {
                if (cutPlaying && !control) din.Buttons |= DeviceButtons.SkipCutScene;
                if (cutPlaying && !control && t % 8 == 0) din.Pressed |= DeviceButtons.SkipCutScene;
                if (bot != null && bot(w, h, t, ref din)) { }
                else if (lesson.Think(w, t, ref din)) { }
                else if (pilot != null && !pilot.Stuck && pilot.Think(w, h, t, ref din)) { }
                else if (w.AllActors<VendorManager>().Any(m => m.GetStateName().ToString() == "VendorTransaction"))
                {
                    // the vendor bar (the duel vendor's offer): the pointer on Yes and a click (as golden hub_vendor)
                    h.VendorBarPointer = 1;
                    if (t % 20 == 0) { din.Buttons |= DeviceButtons.AltFire; din.Pressed |= DeviceButtons.AltFire; }
                }
                else if (broom != null) { var d = w.Actors.OfType<QuidditchDirector>().FirstOrDefault(); if (d != null && h is BroomHarry bh) { broom.Think(d, bh, t); var bi2 = broom.Input()[0]; din.aTurn = bi2.aTurn; din.aForward = bi2.aForward; din.Buttons |= bi2.Buttons; din.Pressed |= bi2.Pressed; } }
                else duel.Think(w, h, t, ref din);
            }
            inputs.Add(din);
            host.Step(host.Tick, inputs);
            r.Ticks = t;
            Global++;
            if (Hp2MenuRequests.Pending(w) && Hp2MenuRequests.Take(w, out var page))
            {
                r.Notes.Add($"{t}: menu request {page}");
                if (page == "CREDITS") { CreditsShown = true; r.Stop = "credits"; break; }
                // The menu book's pages as a player uses them (the host's front end; test stand-in, labelled): the Quidditch
                // page starts the next unlocked match (FEQuidPage: curQuidMatchNum, harry.LoadLevel("Quidditch.unr")), the
                // duel page the next duel (FEDuelPage.LaunchWizardDuel: curWizardDuel, LoadLevel).
                var hm = run.Host.PawnOf(0) as harry;
                if (page == "QUID" && hm != null && NextMatch(hm) is int m && m >= 0)
                {
                    _matchTries[m] = _matchTries.TryGetValue(m, out var mt) ? mt + 1 : 1;
                    hm.curQuidMatchNum = m;
                    r.Notes.Add($"{t}: Quidditch page → match {m} (try {_matchTries[m]})");
                    hm.LoadLevel("Quidditch.unr");
                }
                if (page == "DUEL" && hm != null && NextDuel(hm) is int dn && dn > 0)
                {
                    _duelTries[dn] = _duelTries.TryGetValue(dn, out var dt) ? dt + 1 : 1;
                    hm.curWizardDuel = dn - 1;
                    // Not the original: the page builds "Duel0" + (curWizardDuel + 1), which names the tenth "Duel010"; the map is Duel10
                    r.Notes.Add($"{t}: duel page → Duel{dn:00} (try {_duelTries[dn]})");
                    hm.LoadLevel($"Duel{dn:00}.unr");
                }
            }
            if (map.Equals("Quidditch", StringComparison.OrdinalIgnoreCase) && t == 2 && run.Host.PawnOf(0) is harry qh && qh.curQuidMatchNum == 5)
            {
                // the Nimbus 2001 and the Quidditch armour, bought in Fred and George's shop before the final (test stand-in, as
                // H212QuidditchTests.FinalTrenchRunWon: without them the test player's Harry dies in the trench)
                qh.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemNimbus)).IncrementCount(1);
                qh.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemQArmor)).IncrementCount(1);
            }
            foreach (var cs in w.AllActors<CutScene>())
                if (cs.bPlaying && _seen.Add(map + "/" + cs.ObjectName + "/" + r.GsIn + "/" + r.No)) r.Notes.Add($"{t}: cut {cs.ObjectName} {cs.FileName}");
            if (map.StartsWith("Duel", StringComparison.OrdinalIgnoreCase) && int.TryParse(map.Substring(4), out var duelNo)
                && w.AllActors<CutScene>().Any(cs => cs.bPlaying && (cs.FileName ?? "").Contains("HarryWins")) && DuelsWon.Add(duelNo))
                r.Notes.Add($"{t}: duel {duelNo} won");
            var tr = Hp2LevelFlow.PendingTravel(w);
            if (tr != null)
            {
                if (Hp2LevelFlow.IsReload(w))
                {
                    deaths++;
                    r.Notes.Add($"{t}: LoadGame reload requested (death or bust) #{deaths}");
                }
                r.Travel = tr;
                next = Hp2LevelFlow.CaptureTravel((PlayerPawn)run.Host.PawnOf(0), Reg);
                break;
            }
            if (bi >= beats.Count && scripts.Count == 0 && idle > 900 && bot == null && (pilot == null || pilot.Done || pilot.Stuck)) { r.Stop = $"stuck: control for {idle} ticks, no beat left, no travel"; break; }
            if (bi >= beats.Count && scripts.Count > 0 && scripts.All(s => s.Arrival + t - s.Start > s.Until) && idle > 900) { r.Stop = "stuck after the script"; break; }
            if (sinceDone > 9000 && !scripted) { r.Stop = $"stuck: {sinceDone} ticks without control/progress (harry {h.GetStateName()}, cut {string.Join(",", w.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName + ":" + c.FileName))})"; break; }
        }
        if (r.Travel == null && r.Stop == null) r.Stop = "budget";
        LastWorld = w;
        LastHost = host;
        if (pilot != null) { foreach (var l in pilot.Log) r.Notes.Add("       " + l); if (pilot.Stuck) r.Notes.Add("       walk: STUCK"); }
        var hh = run.Host.PawnOf(0) as harry;
        r.GsOut = hh != null ? (hh.CurrentGameState ?? "").ToUpperInvariant() : "?";
        if (hh != null && map.Equals("Quidditch", StringComparison.OrdinalIgnoreCase))
        {
            var q = hh.quidGameResults[hh.curQuidMatchNum];
            r.Notes.Add($"match {hh.curQuidMatchNum} ({q.Opponent}): {(q.bWon ? "won" : "lost")} {q.myScore}-{q.OpponentScore}");
        }
        if (r.Stop != null && hh != null)
            r.Notes.Add($"end: harry {hh.GetStateName()} at {F(hh.Location)} cuts[{string.Join(" ", w.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName + ":" + c.FileName + ":" + c.GetStateName()))}]");
        foreach (var kv in Unported.Calls())
            if (_unported.Add(kv.Key)) r.NewUnported.Add($"{kv.Key} x{kv.Value}");
        r.CutErrors.AddRange(CutDiagnostics.Errors(w));
        return r;
    }

    readonly HashSet<string> _unported = new();
    readonly Dictionary<int, int> _matchTries = new(), _duelTries = new();
    public readonly HashSet<int> DuelsWon = new();
    public int MaxTries = 2;

    /// <summary>The next Quidditch match the page offers and the player has not won (FEQuidPage.PreSwitchPage: match 0 from
    /// GState 40, 1 from 50, 2 from 80, 3 from 100, 4 from 130; the final from 145 once the five are won), −1: none.</summary>
    public int NextMatch(harry h)
    {
        int gs = h.ConvertGameStateToNumber();
        int[] from = { 40, 50, 80, 100, 130 };
        for (int m = 0; m < 5; m++)
            if (gs >= from[m] && !h.quidGameResults[m].bWon && (!_matchTries.TryGetValue(m, out var n) || n < MaxTries)) return m;
        bool all = Enumerable.Range(0, 5).All(m => h.quidGameResults[m].bWon);
        if (gs >= 145 && all && !h.quidGameResults[5].bWon && (!_matchTries.TryGetValue(5, out var n5) || n5 < MaxTries)) return 5;
        return -1;
    }

    /// <summary>The next duel (1–10) the duel page lets Harry take: FEDuelPage.PreSwitchPage unlocks the duellists down to
    /// rank lastUnlockedDuelist by GState (80 → 8, 90 → 7, 100 → 6, 110 → 5, 115 → 4, 130 → 3, 140 → 1, 145 → 0), taken here as
    /// that many duels in map order (**uncertain**: the rank ↔ map order); 0: none.</summary>
    public int NextDuel(harry h)
    {
        int gs = h.ConvertGameStateToNumber();
        // the duel maps' level-load scene (120000Duel01LevelLoad, which starts the duel) is grouped in GState 070–145 and 180
        // only: in 120, 150, 160, 170 a duel map would load without a duel (no exit either) — the player duels in between
        if (Array.IndexOf(new[] { 70, 80, 90, 95, 100, 110, 115, 130, 140, 145, 180 }, gs) < 0) return 0;
        int last = gs >= 145 ? 0 : gs >= 140 ? 1 : gs >= 130 ? 3 : gs >= 115 ? 4 : gs >= 110 ? 5 : gs >= 100 ? 6 : gs >= 90 ? 7 : gs >= 80 ? 8 : 10;
        for (int d = 1; d <= 10 - last; d++)
            if (!DuelsWon.Contains(d) && (!_duelTries.TryGetValue(d, out var n) || n < MaxTries)) return d;
        return 0;
    }
    static string F(Vector v) => FormattableString.Invariant($"({v.X:F0},{v.Y:F0},{v.Z:F0})");

    // ---- beats ----

    internal static Beat Touch(string name, float dz = 0f) => new Beat
    {
        Text = "touch " + name,
        Do = (run, h) =>
        {
            var a = run.World.FindActor(name) ?? h.FindByCutName(name);   // an actor name or a cut mark's CutName (a lead's end point)
            if (a == null) return;
            H23WillowTests.Teleport(h, a.Location.X, a.Location.Y, a.Location.Z + dz, h.Rotation.Yaw);
            if (a is CutScene cs && !cs.bPlaying) { a.Touch(h); a.Bump(h); }
            else a.Touch(h);
        },
    };

    /// <summary>A bump-start scene started by Harry touching it where he stands (its neighbour's box is not entered).</summary>
    internal static Beat Bump(string name) => new Beat
    {
        Text = "touch (in place) " + name,
        Do = (run, h) => { var a = run.World.FindActor(name); a?.Touch(h); if (a is CutScene cs && !cs.bPlaying) a.Bump(h); },
    };

    /// <summary>Harry walks up to a board (Quidditch, duelling club) and bumps it: the book's page (test stand-in: in place).</summary>
    internal static Beat Kiosk(string name, Func<harry, bool> when) => new Beat
    {
        Text = "bump " + name,
        Do = (run, h) => { if (when(h)) run.World.FindActor(name)?.Bump(h); },
    };

    /// <summary>
    /// A duel as the original starts it (H2.13 hp2story2): Harry walks up to a duel vendor (hgame.Characters with
    /// CharacterSells Sells_Duel, shown by SetEverythingForTheDuel for DuelRank ≤ DuelRankHarry in GState ≥ 80, not 120/150/
    /// 160/170) and bumps him; the vendor's offer is accepted on the vendor bar (the runner clicks Yes), MakePurchase pays
    /// DuelBeans and triggers the vendor's DuelLevelTrigger (→ DuelNN). The vendor whose duel is not won yet and has the
    /// highest DuelRank (the weakest) is taken. Test help (labelled): the teleport in front of the vendor stands in for the
    /// walk; beans short of the price are added (the player would have collected them in the story's side areas).
    /// </summary>
    internal static Beat DuelVendor(Hp2StoryRunner run) => new Beat
    {
        Text = "duel vendor",
        Do = (r, h) =>
        {
            var v = r.World.AllActors<Characters>().Where(c => !c.bDeleteMe && !c.bHidden && c.IsDuelVendor() && c.DuelLevelTrigger != null
                    && int.TryParse((c.DuelLevelTrigger.NewMapName ?? "").Replace("Duel", ""), out var n) && !run.DuelsWon.Contains(n))
                .OrderByDescending(c => c.DuelRank).FirstOrDefault();
            if (v == null) return;
            int price = v.DuelBeans;
            var beans = h.managerStatus.GetStatusItem(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans));
            if (beans.nCount < price) h.managerStatus.AddBeans(price - beans.nCount);
            float yaw = v.Rotation.Yaw * MathF.PI / 32768f;
            H23WillowTests.Teleport(h, v.Location.X + MathF.Cos(yaw) * 60f, v.Location.Y + MathF.Sin(yaw) * 60f, v.Location.Z, (v.Rotation.Yaw + 32768) & 65535);
            v.Bump(h);
        },
    };

    /// <summary>The beat only when <paramref name="when"/> holds (checked when it is due).</summary>
    internal static Beat When(Func<harry, bool> when, Beat b) => new Beat
    {
        Text = b.Text + " (if)",
        Do = (run, h) => { if (when(h)) b.Do(run, h); },
        Idle = b.Idle,
    };

    readonly HashSet<string> _once = new();
    /// <summary>True the first time for <paramref name="key"/>.</summary>
    public bool Once(string key) => _once.Add(key);

    /// <summary>A challenge's stars: Harry is put on every ChallengeStar in map order (one per 60 ticks, as the challenge
    /// goldens), then on the FinalStar (EndChallenge → the end scene → the tally → the exit).</summary>
    internal static List<Beat> Stars() => new()
    {
        new Beat { Text = "collect the challenge stars", Idle = 30, Do = (run, h) =>
        {
            foreach (var s in run.World.AllActors<ChallengeStar>().Where(s => !s.bDeleteMe && !s.bHidden).ToList())
            {
                H23WillowTests.Teleport(h, s.Location.X, s.Location.Y, s.Location.Z, h.Rotation.Yaw);
                s.Touch(h);
            }
        } },
        new Beat { Text = "touch the final star", Idle = 60, Do = (run, h) =>
        {
            var f = run.World.AllActors<FinalStar>().FirstOrDefault(s => !s.bDeleteMe);
            if (f == null) return;
            H23WillowTests.Teleport(h, f.Location.X, f.Location.Y, f.Location.Z, h.Rotation.Yaw);
            f.Touch(h);
        } },
    };

    /// <summary>Harry walks the route by input (the walking test player); <paramref name="before"/> runs when it starts.</summary>
    internal static Beat Walk(string text, IEnumerable<Hp2Autopilot.Waypoint> route, Action<H22FlowTests.Run, harry> before = null, int idle = 30) =>
        new Beat { Text = text, Route = route.ToList(), Do = before, Idle = idle };

    internal static Beat Trig(string name) => new Beat
    {
        Text = "trigger " + name,
        Do = (run, h) => run.World.FindActor(name)?.Trigger(h, h),
    };

    internal static Beat Tp(float x, float y, float z, int yaw) => new Beat
    {
        Text = FormattableString.Invariant($"teleport {x} {y} {z} {yaw}"),
        Do = (run, h) => H23WillowTests.Teleport(h, x, y, z, yaw),
    };

    /// <summary>Waits (Harry keeps control) up to <paramref name="ticks"/> ticks for the level's own flow (a timer).</summary>
    internal static Beat Wait(int ticks, string why) => new Beat { Text = $"wait {ticks} ({why})", Idle = ticks };

    internal static Beat Act(string text, Action<H22FlowTests.Run, harry> a, bool now = false, int idle = 30) => new Beat { Text = text, Do = a, Now = now, Idle = idle };

    internal static Beat Script(string name, int arrival, int until = int.MaxValue, Action<H22FlowTests.Run, harry, int> each = null) => new Beat { Text = $"{name} (arrival {arrival})", Script = LauncherScript.Load(name), Arrival = arrival, Until = until, Each = each };

    /// <summary>A spell lesson's test player: taps the arrow an active interpolation point shows one tick after the wand
    /// passes it (as the lesson goldens were made, H27DiagTests.ExploreLesson).</summary>
    sealed class LessonBot
    {
        readonly Dictionary<SpellLessonTrigger, int> _passed = new();
        readonly List<(int f, char k)> _taps = new();
        public bool Think(World w, int t, ref DeviceInput din)
        {
            bool any = false;
            foreach (var s in w.AllActors<SpellLessonTrigger>())
            {
                _passed.TryGetValue(s, out int p);
                if (s.nHitPointsPassed > p)
                {
                    SpellLessonInterpolationPoint ip = null;
                    for (int i = 2; i >= 0 && ip == null; i--) if (s.IPPassedArrow[i] != null) ip = s.IPPassedArrow[i];
                    if (ip != null && ip.IsActive(s.nLevel))
                        _taps.Add((t + 1, ip.IsDirectionArrowUp(s.nLevel) ? 'U' : ip.IsDirectionArrowDown(s.nLevel) ? 'D' : ip.IsDirectionArrowLeft(s.nLevel) ? 'L' : 'R'));
                }
                _passed[s] = s.nHitPointsPassed;
            }
            var tap = H25LessonTests.TapInput(t, _taps.ToArray());
            if (tap != null) { din.aForward = tap[0].aForward; din.aTurn = tap[0].aTurn; any = true; }
            return any;
        }
    }

    /// <summary>
    /// A duel's test player: while Harry is in duel mode it charges Rictusempra (key 1) with the cast button and releases
    /// it after a second; when one of the opponent's spells flies at Harry (within <see cref="Near"/>) it lets go, picks
    /// Expelliarmus (key 3) and casts it (the shield rebounds the spell), then picks Rictusempra again.
    /// </summary>
    internal sealed class DuelBot
    {
        public float Near = 260f;
        int _phase, _step, _cool = 600;   // 0 attack idle, 1 charging, 2 defending
        public int Defences, Casts;
        void Key(ref DeviceInput d, DeviceButtons b, bool press) { d.Buttons |= b; if (press) d.Pressed |= b; }
        public void Think(World w, harry h, int t, ref DeviceInput din)
        {
            if (!h.bInDuelingMode) { _phase = 0; _step = 0; return; }
            var flying = w.AllActors<baseSpell>().Where(s => !s.bDeleteMe && (s is spellDuelRictusempra || s is spellDuelMimblewimble)).ToList();
            bool incoming = flying.Any(s => s.Owner != h && VSize(s.Location - h.Location) < Near);
            if (incoming && _phase != 2) { _phase = 2; _step = 0; Defences++; }
            _step++;
            switch (_phase)
            {
                case 0:
                    // attack only when no spell is in the air (the opponent shields Harry's spells and they come back)
                    if (_step == 1) Key(ref din, DeviceButtons.DuelRictusempra, true);
                    else if (_step > 4 + _cool && flying.Count == 0) { _phase = 1; _step = 0; Key(ref din, DeviceButtons.AltFire, true); }
                    break;
                case 1:
                    if (_step < 60) Key(ref din, DeviceButtons.AltFire, false);
                    else { _phase = 0; _step = 0; _cool = 600; Casts++; }
                    break;
                case 2:
                    if (_step == 1) Key(ref din, DeviceButtons.DuelExpelliarmus, true);
                    else if (_step == 3) Key(ref din, DeviceButtons.AltFire, true);
                    else if (_step > 3 && _step < 8) Key(ref din, DeviceButtons.AltFire, false);
                    else if (_step > 40) { _phase = 0; _step = 0; _cool = 0; }
                    break;
            }
        }
    }
}
