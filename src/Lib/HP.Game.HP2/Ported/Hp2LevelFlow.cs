using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using HP.Game.HP2.hgame;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using static HP.Sim.UStr;

namespace HP.Game.HP2
{
    /// <summary>
    /// HP2 level flow (H2.2): level changes go through <c>Level.ServerTravel(map, true)</c> (hgame.harry.LoadLevel ←
    /// TriggerChangeLevel / cut scenes); the host reads <see cref="PendingTravel"/>, captures the player's travel properties
    /// (<see cref="Travel.Capture"/>) and loads the next map with <see cref="LoadWithTravel"/>, which applies them to the
    /// map's own Harry <b>before BeginPlay</b> — the GState screening of the next map (ULevel::ScreenActorsByGameState, run
    /// at the start of BeginPlay) reads that Harry's CurrentGameState, a travel property. This is how the original carries
    /// its GState (PrivetDr GSTATE000 → reload in GSTATE010; H2.1 deferred item). **uncertain**: the original applies
    /// travel to the spawned/possessed player in its own order; the screening result is what counts and matches the smoke
    /// trace (CutScene4 plays after the reload).
    /// </summary>
    public static class Hp2LevelFlow
    {
        /// <summary>The URL of a pending level change, or null.</summary>
        public static string PendingTravel(World w)
        {
            var u = w?.Level?.NextURL;
            return string.IsNullOrEmpty(u) ? null : u;
        }

        /// <summary>The map name of a travel URL ("PrivetDr.unr?x" → "PrivetDr").</summary>
        public static string MapOfUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOf('?');
            string m = q >= 0 ? url.Substring(0, q) : url;
            if (m.EndsWith(".unr", StringComparison.OrdinalIgnoreCase)) m = m.Substring(0, m.Length - 4);
            return m;
        }

        /// <summary>
        /// The travel properties of player 1 leaving the level (UGameEngine travel): a save still queued is settled first, then
        /// <c>harry.PreClientTravel</c> (previous level name, HUD counters into the travel arrays), then
        /// <see cref="Travel.Capture"/>. Not the original (the save writer is H2.8): the engine runs a queued save
        /// (PreSaveGame / write / PostSaveGame, flag cleared) on its next tick; here only its events run, at the latest when the
        /// level is left, so a save point's Harry still records the level he leaves (PreClientTravel skips that while a save
        /// is queued).
        /// </summary>
        public static Dictionary<string, object> CaptureTravel(PlayerPawn p, ClassRegistry reg)
        {
            // a "LoadGame 0" pending: the level is entered again as it was entered (RequestLoadGame)
            if (p?.XLevel != null && _reload.TryGetValue(p.XLevel, out var entry)) return entry.Travel == null ? null : new Dictionary<string, object>(entry.Travel);
            if (p is harry h)
            {
                if (h.bQueuedToSaveGame)
                {
                    h.PreSaveGame();
                    h.bQueuedToSaveGame = false;
                    h.PostSaveGame();
                }
                h.PreClientTravel();
            }
            var values = Travel.Capture(p, reg);
            if (p is harry player)
                values[nameof(harry.SpellBook)] = player.SpellBook.Clone();
            if (Hp2Persistence.TravelValue(p?.XLevel) is byte[] pa) values[Hp2Persistence.TravelKey] = pa;   // H2.13
            return values;
        }

        /// <summary>
        /// Loads <paramref name="map"/> (HP2 classes and content) and applies the travel properties to its player pawn before
        /// BeginPlay; then begins play. Without travel (a fresh start) the map's own defaults stay (PrivetDr: gstate000).
        /// </summary>
        public static World LoadWithTravel(GameData game, ClassRegistry reg, string map, Dictionary<string, object> travel)
        {
            var w = Hp2Classes.LoadLevel(game, reg, map);
            if (travel != null)
                foreach (var a in w.Actors)
                    if (a is PlayerPawn p && !SimHost.IsEditorCamera(p)) { Travel.Apply(p, travel); break; }
            Hp2Persistence.Enter(w, reg, travel);   // H2.13: ULevel::LoadPersistentActors, before the screening and BeginPlay
            _entry.AddOrUpdate(w, new Entry { Travel = travel == null ? null : new Dictionary<string, object>(travel) });
            w.BeginPlay();
            return w;
        }

        sealed class Entry { public Dictionary<string, object> Travel; }
        static readonly ConditionalWeakTable<World, Entry> _entry = new ConditionalWeakTable<World, Entry>();
        static readonly ConditionalWeakTable<World, Entry> _reload = new ConditionalWeakTable<World, Entry>();

        /// <summary>
        /// <c>ConsoleCommand("LoadGame 0")</c> (harry.stateDead, SleepingGoyle.stateBustHarry): slot 0 is the save the engine
        /// writes on entering a level, so loading it replays the level from its start (golden adv4_greenhouse: Save0 at
        /// 1923, every state change after it at the first entry's frame + 1883). Here a level change to the same map whose
        /// travel properties (<see cref="CaptureTravel"/>) are the ones the level was entered with. Not the original
        /// (the save file itself): saves made later in the level (SavePoint, spell-lesson saves) are not written, so slot 0
        /// is always the entry; a level loaded without <see cref="LoadWithTravel"/> reloads with no travel.
        /// </summary>
        public static void RequestLoadGame(World w, int slot)
        {
            if (w?.Level == null || PendingTravel(w) != null) return;
            _reload.AddOrUpdate(w, _entry.TryGetValue(w, out var e) ? e : new Entry());
            w.Level.NextURL = w.LevelId;
        }

        /// <summary>The pending level change is a "LoadGame" reload of the current level.</summary>
        public static bool IsReload(World w) => w != null && _reload.TryGetValue(w, out _);

        /// <summary>
        /// The travel properties <paramref name="w"/> was entered with (<see cref="LoadWithTravel"/>; null: none / a fresh
        /// start). A copy. The save (Hp2SaveFlow) keeps it so a loaded world reloads its level as it was entered.
        /// </summary>
        public static Dictionary<string, object> EntryTravel(World w)
            => w != null && _entry.TryGetValue(w, out var e) && e.Travel != null ? new Dictionary<string, object>(e.Travel, StringComparer.OrdinalIgnoreCase) : null;

        /// <summary>Sets the entry travel of a world (a world restored from a save: the entry of the saved one).</summary>
        public static void SetEntryTravel(World w, Dictionary<string, object> travel)
        {
            if (w == null) return;
            _entry.AddOrUpdate(w, new Entry { Travel = travel == null ? null : new Dictionary<string, object>(travel, StringComparer.OrdinalIgnoreCase) });
        }

        /// <summary>A "LoadGame" reload requested for <paramref name="w"/> is dropped (the host loads a saved slot instead).</summary>
        public static void CancelReload(World w)
        {
            if (w == null || !_reload.TryGetValue(w, out _)) return;
            _reload.Remove(w);
            if (w.Level != null && string.Equals(w.Level.NextURL, w.LevelId, StringComparison.Ordinal)) w.Level.NextURL = "";
        }
    }

    /// <summary>Per-game shared content services for HP2 worlds.</summary>
    public static class Hp2Content
    {
        static readonly ConditionalWeakTable<GameData, PackageGameText> _text = new ConditionalWeakTable<GameData, PackageGameText>();

        /// <summary>One text/sound source per installed game (packages and .int files parsed once).</summary>
        public static IGameText TextFor(GameData game)
        {
            lock (_text) return _text.GetValue(game, g => new PackageGameText(g));
        }
    }
}

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.TriggerChangeLevel: touched by (or triggering) player 1 → harry.LoadLevel(NewMapName).</summary>
    public partial class TriggerChangeLevel
    {
        public virtual void ProcessTrigger()
        {
            if (!(Level?.PlayerHarryActor is harry h)) return;
            h.LoadLevel(NewMapName);
        }

        public partial class Waiting
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => ((TriggerChangeLevel)self).ProcessTrigger();

            public override void Touch(Actor a, Actor Other)
            {
                a.Global_Touch(Other);
                var exit = (TriggerChangeLevel)a;
                // The party gate already checked presence. A partner may be the only pawn touching the exit.
                if (Other == exit.Level?.PlayerHarryActor
                    || (Other is harry && World.IsActivePartyMember(Other) && exit.IsRelevant(Other)))
                    exit.ProcessTrigger();
            }
        }
    }

    /// <summary>Hand port of hgame.SpawnThingy: a trigger that spawns an actor (FancySpawn), optionally thrown.</summary>
    public partial class SpawnThingy
    {
        public override void Global_Trigger(Actor Other, Pawn Instigator)
        {
            if (SpawnClass == null) return;
            var obj = FancySpawn(SpawnClass, null, SpawnTag, Location, default, bKeepingTryingSpawnZOnly);
            if (obj == null) return;   // Accessed None in the original
            if (!nameFirstPatrolPoint.IsNone && obj is HPawn hp)
            {
                hp.firstPatrolPointObjectName = nameFirstPatrolPoint;
                hp.bLoopPath = bLoopPatrolPath;
            }
            if (bThrowItem || (obj.IsA("Jellybean") && bDirectional))
            {
                var vel = new Vector(96f - 32f + Rand(64), 0f, 40f + fAdditionalZVelocity);
                vel = UScript.Rot(vel, Rotation);
                obj.Velocity = vel * fVelocityModifier;
                obj.SetPhysics(EPhysics.PHYS_Falling);
            }
        }
    }

}

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of Engine.MusicTrigger (HP2): Trigger plays its streamed song (fade in), a second trigger stops it (fade
    /// out); FadeOutAllSongs stops every song. Music goes through the instigator (Accessed None without one).
    /// </summary>
    public partial class MusicTrigger : Triggers
    {
        public string Song = "";
        public float FadeInTime;
        public float FadeOutTime;
        public bool FadeOutAllSongs;
        public bool Triggered;
        public int SongHandle;

        public MusicTrigger() { bCollideActors = false; }  // Engine.MusicTrigger.default.bCollideActors

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (EventInstigator == null) return;
            if (FadeOutAllSongs) EventInstigator.StopAllMusic(FadeOutTime);
            else if (!Triggered)
            {
                Triggered = true;
                SongHandle = EventInstigator.PlayMusic(Song, FadeInTime);
            }
            else
            {
                Triggered = false;
                if (SongHandle != 0) EventInstigator.StopMusic(SongHandle, FadeOutTime);
            }
        }
    }
}
