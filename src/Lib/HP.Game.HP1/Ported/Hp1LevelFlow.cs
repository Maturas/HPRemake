using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Game.HP1
{
    /// <summary>One HP1 map in play order: its Dobby.int level index (<c>n_&lt;map&gt;=NN</c>) and map name.</summary>
    public sealed class Hp1Level
    {
        public int Index { get; internal set; }
        /// <summary>Map name as the map file is named (HP1\Maps\&lt;Map&gt;.unr), e.g. "Lev_Tut1b".</summary>
        public string Map { get; internal set; }
        /// <summary>A broom level (BroomHarry: flying lesson, chases, story Quidditch matches; chunks 4.8–4.10).</summary>
        public bool IsBroom { get; internal set; }
        /// <summary>A story Quidditch match (Lev2_Quid1, Lev3_Quid2; chunk 4.10).</summary>
        public bool IsQuidditch { get; internal set; }
        /// <summary>A post-game Quidditch league map (Quid_*; Dobby.int index ≥ 40), not part of the story.</summary>
        public bool IsLeague => Index >= 40;
        public override string ToString() => $"{Index:00} {Map}";
    }

    /// <summary>
    /// HP1 level flow (docs/milestones/M4.0.md §2): the play order and the level-change requests of the game.
    ///
    /// • Play order = System\Dobby.int <c>[text] n_&lt;map&gt;=NN</c> (HPMenu.HPConsole turns a map into its level index
    ///   with it; docs/analysis/HP1.md §5.1), story maps 01–38, league maps 40–48.
    /// • Every level change of the game goes through <see cref="ChangeLevel"/> (HPMenu.HPConsole.ChangeLevel ←
    ///   CutScene CHANGELEVEL, HPBase.TriggerChangeLevel): Level.ServerTravel(url, bItems) plus the custom event
    ///   "ChangeLevel:&lt;url&gt;" for the host.
    /// • **Broom-level skip** (owner decision AD4; **not the original, temporary** until chunks 4.8–4.10): with
    ///   <see cref="SkipBroomLevels"/> on, a change to a broom level (Lev_Tut2, Lev2_RemChase, Lev2_Quid1, Lev3_Quid2,
    ///   Lev5_FlyKeys) goes to the next story map in play order instead (each one's own exit leads there too), and the
    ///   event "BroomSkip:&lt;skipped&gt;&gt;&lt;target&gt;" tells presentation to show the notice. Since M4.8–4.10 the broom
    ///   levels are ported; which of them are skipped is decided by <see cref="IsSkipped(Hp1Level)"/>: the flying lesson and
    ///   the two chases with <see cref="PlayBroomFlights"/> off, the two story Quidditch matches with
    ///   <see cref="SkipQuidditchLevels"/> on (both temporary, until the Unity broom/Quidditch presentation exists).
    /// • **Restart** (Engine.GameInfo.RestartGame → ServerTravel("?Restart")): a travel URL without a map name and with the
    ///   Restart option reloads the current map (<see cref="ChangeLevel"/>).
    /// • **Storybook skip** (not the original, temporary until chunk 4.6): with <see cref="SkipStoryBooks"/> on,
    ///   HarryPotter.TriggerGotoStoryBook sends its done-event at once (event "StoryBook:&lt;idx&gt;:&lt;event&gt;").
    /// Travel variables are carried by the host as before (UE1 travel with bItems).
    /// One instance per installed game (<see cref="For"/>); worlds loaded by <see cref="Hp1Classes.LoadLevel"/> use it.
    /// </summary>
    public sealed class Hp1LevelFlow
    {
        /// <summary>Custom event data prefix for a level change request ("ChangeLevel:&lt;url&gt;").</summary>
        public const string ChangeLevelEvent = StoryEngine.ChangeLevelEvent;
        /// <summary>Custom event data prefix when a broom level was skipped ("BroomSkip:&lt;skipped&gt;&gt;&lt;target&gt;").</summary>
        public const string BroomSkipEvent = "BroomSkip";
        /// <summary>Custom event data prefix of a storybook interlude ("StoryBook:&lt;idx&gt;:&lt;done event&gt;").</summary>
        public const string StoryBookEvent = "StoryBook";

        /// <summary>The broom levels of the story (owner decision AD4 lists them; each one's player pawn is a BroomHarry).</summary>
        public static readonly string[] BroomLevels = { "Lev_Tut2", "Lev2_RemChase", "Lev2_Quid1", "Lev3_Quid2", "Lev5_FlyKeys" };

        /// <summary>
        /// AD4 switch (not the original, temporary): a level change into a broom level continues to the next story map.
        /// Default on until the broom chunks (4.8–4.10) remove it.
        /// </summary>
        public bool SkipBroomLevels = true;

        /// <summary>The broom levels played since chunks 4.8/4.9 (the flying lesson and the two chases).</summary>
        public static readonly string[] BroomFlightLevels = { "Lev_Tut2", "Lev2_RemChase", "Lev5_FlyKeys" };

        /// <summary>The two story Quidditch matches (chunk 4.10).</summary>
        public static readonly string[] QuidditchLevels = { "Lev2_Quid1", "Lev3_Quid2" };

        /// <summary>
        /// M4.8/4.9 setting: on = the original flow (Lev_Tut2, Lev2_RemChase and Lev5_FlyKeys are played); off = they are
        /// skipped with <see cref="SkipBroomLevels"/>.
        /// </summary>
        public bool PlayBroomFlights = true;

        /// <summary>
        /// M4.10 setting: on = the two story Quidditch matches are skipped (to the next story map); off = the original flow
        /// (the matches are played). <see cref="SkipBroomLevels"/> does not apply to them.
        /// </summary>
        public bool SkipQuidditchLevels = false;

        /// <summary>
        /// Whether a level change to this level is skipped: league maps and non-broom maps never; a story Quidditch match
        /// with <see cref="SkipQuidditchLevels"/>; the other broom levels with <see cref="SkipBroomLevels"/> unless
        /// <see cref="PlayBroomFlights"/>.
        /// </summary>
        public bool IsSkipped(Hp1Level l)
        {
            if (l == null || l.IsLeague || !l.IsBroom) return false;
            if (l.IsQuidditch) return SkipQuidditchLevels;
            return SkipBroomLevels && !PlayBroomFlights;
        }

        /// <summary>Whether a level change into the map of <paramref name="url"/> is skipped (see <see cref="IsSkipped(Hp1Level)"/>).</summary>
        public bool IsSkipped(string url) => IsSkipped(Find(MapOfUrl(url)));

        /// <summary>Not the original, temporary until chunk 4.6 (FEBook storybook pages): storybook interludes are skipped.</summary>
        public bool SkipStoryBooks = true;

        readonly List<Hp1Level> _all = new List<Hp1Level>();
        readonly Dictionary<string, Hp1Level> _byMap = new Dictionary<string, Hp1Level>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every map of Dobby.int in index order (story then league).</summary>
        public IReadOnlyList<Hp1Level> Levels => _all;

        /// <summary>The story maps (index &lt; 40) in play order.</summary>
        public IEnumerable<Hp1Level> Story { get { foreach (var l in _all) if (!l.IsLeague) yield return l; } }

        /// <summary>
        /// Builds the play order from System\Dobby.int; map names take the case of the map files in Maps\ when present.
        /// </summary>
        public static Hp1LevelFlow Load(GameData game)
        {
            var flow = new Hp1LevelFlow();
            string sys = game.SystemDir;
            string file = sys != null ? Path.Combine(sys, "Dobby.int") : null;
            if (file == null || !File.Exists(file)) return flow;
            var ini = new IniFile(file);
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string maps = PackageSet.FindDirIgnoreCase(game.Root, "Maps");
            if (maps != null)
                foreach (var f in Directory.GetFiles(maps, "*.unr")) files[Path.GetFileNameWithoutExtension(f)] = Path.GetFileNameWithoutExtension(f);
            var broom = new HashSet<string>(BroomLevels, StringComparer.OrdinalIgnoreCase);
            var flights = new HashSet<string>(BroomFlightLevels, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ini.SectionOrdered("text"))
            {
                if (!kv.Key.StartsWith("n_", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(kv.Value.Trim(), out int idx)) continue;
                string map = kv.Key.Substring(2);
                if (files.TryGetValue(map, out var real)) map = real;
                if (flow._byMap.ContainsKey(map)) continue;
                var l = new Hp1Level { Index = idx, Map = map, IsBroom = broom.Contains(map), IsQuidditch = broom.Contains(map) && !flights.Contains(map) };
                flow._all.Add(l);
                flow._byMap[map] = l;
            }
            flow._all.Sort((a, b) => a.Index.CompareTo(b.Index));
            return flow;
        }

        static readonly ConditionalWeakTable<GameData, Hp1LevelFlow> _perGame = new ConditionalWeakTable<GameData, Hp1LevelFlow>();
        static readonly ConditionalWeakTable<World, Hp1LevelFlow> _perWorld = new ConditionalWeakTable<World, Hp1LevelFlow>();

        /// <summary>The shared level flow of an installed game (Dobby.int read once).</summary>
        public static Hp1LevelFlow For(GameData game)
        {
            lock (_perGame) return _perGame.GetValue(game, Load);
        }

        /// <summary>Attaches the flow a world's level changes use (<see cref="Hp1Classes.LoadLevel"/> does it).</summary>
        public static void Attach(World w, Hp1LevelFlow flow)
        {
            lock (_perWorld)
            {
                _perWorld.Remove(w);
                if (flow != null) _perWorld.Add(w, flow);
            }
        }

        /// <summary>The flow attached to a world (null: level changes are passed on unchanged).</summary>
        public static Hp1LevelFlow Of(World w)
        {
            if (w == null) return null;
            lock (_perWorld) return _perWorld.TryGetValue(w, out var f) ? f : null;
        }

        public Hp1Level Find(string map) => map != null && _byMap.TryGetValue(map, out var l) ? l : null;

        /// <summary>Dobby.int level index of a map (−1 when it has none: startup, Entry).</summary>
        public int IndexOf(string map) => Find(MapOfUrl(map))?.Index ?? -1;

        public bool IsBroomLevel(string map) => Find(MapOfUrl(map))?.IsBroom ?? false;

        /// <summary>The story map after <paramref name="map"/> in play order (null after the last one, for league maps and unknown maps).</summary>
        public string NextStoryMap(string map)
        {
            var l = Find(MapOfUrl(map));
            if (l == null || l.IsLeague) return null;
            bool found = false;
            foreach (var s in Story)
            {
                if (found) return s.Map;
                if (s == l) found = true;
            }
            return null;
        }

        /// <summary>
        /// The map a level change to <paramref name="url"/> really goes to: with <see cref="SkipBroomLevels"/>, a story
        /// broom level becomes the next story map not skipped (the story Quidditch matches only with
        /// <see cref="SkipQuidditchLevels"/>); <paramref name="skipped"/> lists the maps skipped.
        /// Options after the map name ("?…") are kept.
        /// </summary>
        public string Resolve(string url, List<string> skipped = null)
        {
            string map = MapOfUrl(url);
            if (string.IsNullOrEmpty(map) || !IsSkipped(map)) return url;
            string target = map;
            int guard = 0;
            while (target != null && IsSkipped(target) && guard++ < 64)
            {
                skipped?.Add(Find(target).Map);
                target = NextStoryMap(target);
            }
            if (target == null) return url;
            int q = url.IndexOfAny(new[] { '?', '#' });
            return q >= 0 ? target + url.Substring(q) : target;
        }

        /// <summary>Map name of a travel URL: "Lev_tut1b.unr?…" → "Lev_tut1b".</summary>
        public static string MapOfUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return url;
            string m = url;
            int q = m.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) m = m.Substring(0, q);
            if (m.EndsWith(".unr", StringComparison.OrdinalIgnoreCase)) m = m.Substring(0, m.Length - 4);
            return m.Trim();
        }

        /// <summary>
        /// HPMenu.HPConsole.ChangeLevel(lev, flag) as the game calls it through baseConsole(harry.player.console):
        /// Level.ServerTravel(lev, flag). The URL is first resolved (broom-level skip, see the class summary); the host
        /// is told by the event "ChangeLevel:&lt;url&gt;" (and "BroomSkip:…" when a level was skipped) and by Level.NextURL.
        /// </summary>
        public static void ChangeLevel(Actor source, string url, bool bItems)
        {
            var w = source?.XLevel;
            if (w == null) return;
            // "?Restart" (GameInfo.RestartGame): the current map again — a reload, never skipped.
            bool restart = IsRestart(url);
            string target = restart ? w.LevelId : url;
            var flow = Of(w);
            if (flow != null && !restart)
            {
                var skipped = new List<string>();
                target = flow.Resolve(target, skipped);
                if (skipped.Count > 0)
                    w.Emit(new SimEvent(SimEventKind.Custom, source, BroomSkipEvent + ":" + string.Join(",", skipped) + ">" + MapOfUrl(target), 0f));
            }
            w.Level?.ServerTravel(target, bItems);
            w.Emit(new SimEvent(SimEventKind.Custom, source, ChangeLevelEvent + ":" + target, bItems ? 1f : 0f));
        }

        /// <summary>
        /// Engine.GameInfo.RestartGame's travel URL "?Restart": no map name, the Restart option. UGameEngine::Browse keeps
        /// the current map for a URL without one, so this is the current map again.
        /// </summary>
        public static bool IsRestart(string url) =>
            !string.IsNullOrEmpty(url) && string.IsNullOrEmpty(MapOfUrl(url)) && url.IndexOf("?Restart", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The level change a world has requested (Level.NextURL; null when none).</summary>
        public static string PendingTravel(World w)
        {
            var u = w?.Level?.NextURL;
            return string.IsNullOrEmpty(u) ? null : u;
        }

        /// <summary>UE1 travel with bItems: see <see cref="HP.Sim.Levels.Travel.Capture"/> (moved to HP.Sim in H2.2, shared with HP2).</summary>
        public static Dictionary<string, object> CaptureTravel(PlayerPawn p, ClassRegistry reg) => HP.Sim.Levels.Travel.Capture(p, reg);

        /// <summary>Sets captured travel properties on the pawn of the next level (fields of matching type only).</summary>
        public static void ApplyTravel(PlayerPawn p, Dictionary<string, object> values)
        {
            if (p == null || values == null) return;
            int defaultHealth = p.Health;   // the fresh pawn's Health = its class default (Default.Health)
            float defaultLife = (p as HPBase.baseHarry)?.lifePotions ?? 0f;
            foreach (var kv in values)
            {
                var f = FieldOf(p.GetType(), kv.Key);
                if (f == null || f.IsInitOnly) continue;
                if (typeof(Actor).IsAssignableFrom(f.FieldType)) continue;   // see CaptureTravel
                var v = kv.Value is Array a ? a.Clone() : kv.Value;
                if (v == null ? f.FieldType.IsValueType : !f.FieldType.IsInstanceOfType(v)) continue;
                f.SetValue(p, v);
            }
            // Engine.PlayerPawn.TravelPostAccept: a pawn that travelled dead starts with its default Health.
            if (p.Health <= 0) p.Health = defaultHealth;
            // Not the original (M4.11, consequence of the restart deviation in GameReferee.RestartGame, which keeps travel
            // items): HP1's Harry is dead when lifePotions <= 0 (HarryPotter.Harry.HarryIsDead; baseHarry.TakeDamage kills at 0), not by Health. A Harry who travels dead —
            // a broom game or Quidditch match lost by dying, restarted with "?Restart" — starts with his default
            // lifePotions, the same rule as TravelPostAccept above; otherwise he died again at once on the restarted map
            // and on every later one (found by M411WholeGameFlowTests: Lev3_Quid2 lost → Lev4_Sneak Harry in stateDead).
            if (p is HPBase.baseHarry bh && bh.lifePotions <= 0f && defaultLife > 0f) bh.lifePotions = defaultLife;
        }

        static FieldInfo FieldOf(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            {
                var f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>
        /// HPMenu.FEStoryBookPage: when the storybook page is closed, the viewport player triggers the event it was given
        /// (<c>root.console.Viewport.Actor.TriggerEvent(_EventWhenDone, none, none)</c>). For the host's storybook UI.
        /// </summary>
        public static void StoryBookDone(World w, Name eventWhenDone)
        {
            if (w == null || eventWhenDone.IsNone) return;
            Actor viewer = w.PlayerOne();
            if (viewer == null) foreach (var h in w.AllActors<HPBase.baseHarry>()) { viewer = h; break; }
            viewer?.TriggerEvent(eventWhenDone, null, null);
        }
    }
}
