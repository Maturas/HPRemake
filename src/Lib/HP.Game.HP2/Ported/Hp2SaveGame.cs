using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Game.HP2
{
    /// <summary>
    /// HP2 saves (H2 "UI and saves", agent hp2ui). What the original does: <c>harry.SaveGame</c> (Engine.PlayerPawn: sets
    /// bQueuedToSaveGame) is called by SavePoint.OnSaveGame (the floating book), by harry.TravelPostAccept at a SmartStart
    /// with bDoLevelSave (entering a level) and by the CutScript command "SaveGame"; the engine writes the level save on
    /// its next tick (events PreSaveGame / PostSaveGame around the write), and <c>ConsoleCommand("LoadGame 0")</c>
    /// (harry.stateDead, SleepingGoyle) loads it. The write itself is native (no script); this pre-release build's
    /// FEBook.SaveSelectedSlot / LoadSelectedSlot are empty and it has no load page.
    /// <para>Here: the queued save is settled by the host between ticks (<see cref="SettleQueuedSave"/>, the engine's
    /// part); the save is the HP.Sim world snapshot (the whole level, as the original's .usa) plus <see cref="Hp2GameState"/>:
    /// the map, the travel properties the level was entered with (so "LoadGame 0" after a load still re-enters it as it
    /// was entered) and a summary of the game state for slot lists (house points, beans, cards, spells, story state).
    /// **Not the original (labelled):** the file format (Unity SaveStore), the slot page (the remake's), and that the
    /// remake writes a slot only when its session saves automatically.</para>
    /// </summary>
    public static class Hp2SaveFlow
    {
        /// <summary>Player 1's Harry (Level.PlayerHarryActor).</summary>
        public static harry Player(World w) => w?.Level?.PlayerHarryActor as harry;

        /// <summary>A save is queued (harry.SaveGame → bQueuedToSaveGame) and not yet written.</summary>
        public static bool QueuedSave(World w) => Player(w)?.bQueuedToSaveGame == true;

        /// <summary>
        /// The engine's part of a queued save, run between ticks: PreSaveGame on Harry (no previous level in a save, SloMo 1,
        /// counters into the travel arrays — every actor's PreSaveGame: Characters drop the vendor manager), the flag is
        /// cleared, then PostSaveGame. The caller writes the save after this. False when none is queued.
        /// </summary>
        public static bool SettleQueuedSave(World w)
        {
            var h = Player(w);
            if (h == null || !h.bQueuedToSaveGame) return false;
            foreach (var a in w.Actors.ToArray())
                if (a != null && !a.bDeleteMe) a.PreSaveGame();
            h.bQueuedToSaveGame = false;
            foreach (var a in w.Actors.ToArray())
                if (a != null && !a.bDeleteMe) a.PostSaveGame();
            return true;
        }

        /// <summary>The game state of <paramref name="w"/> to keep with its snapshot.</summary>
        public static Hp2GameState Capture(World w)
        {
            var st = new Hp2GameState { Map = w?.LevelId ?? "" };
            st.EntryTravel = Hp2LevelFlow.EntryTravel(w);
            var h = Player(w);
            if (h == null) return st;
            st.CurrentGameState = h.CurrentGameState ?? "";
            st.PreviousLevelName = h.PreviousLevelName ?? "";
            st.HousePoints = FrontEnd.Hp2FrontEnd.HousePoints(h);
            var mgr = h.managerStatus;
            foreach (var a in w.Actors)
            {
                if (mgr == null || !(a is StatusItem si) || si.bDeleteMe || si.sgParent == null || si.sgParent.smParent != mgr) continue;
                switch (si)
                {
                    case StatusItemJellybeans _: st.Beans = si.nCount; break;
                    case StatusItemBronzeCards _: st.BronzeCards = si.nCount; break;
                    case StatusItemSilverCards _: st.SilverCards = si.nCount; break;
                    case StatusItemGoldCards _: st.GoldCards = si.nCount; break;
                    case StatusItemHealth _: st.Health = si.nCount; break;
                }
            }
            var spells = new List<string>();
            if (h.SpellBook != null) foreach (var t in h.SpellBook) if (t != null) spells.Add(t.Name);
            st.Spells = spells.ToArray();
            if (h.ChallengeScores != null)
                for (int i = 0; i < 4 && i < h.ChallengeScores.Length; i++) st.ChallengeHighScores[i] = h.ChallengeScores[i].nHighScore;
            return st;
        }

        /// <summary>
        /// Loads a save: the map with its entry travel (<see cref="Hp2LevelFlow.LoadWithTravel"/>: content and BeginPlay as
        /// when it was entered), then the snapshot over it (every actor as saved), the entry travel kept for "LoadGame 0".
        /// </summary>
        public static World Load(GameData game, ClassRegistry reg, Hp2GameState st, byte[] snapshot)
        {
            if (st == null) throw new ArgumentNullException(nameof(st));
            var w = Hp2LevelFlow.LoadWithTravel(game, reg, st.Map, st.EntryTravel);
            if (snapshot != null && snapshot.Length > 0) Snapshot.Restore(w, snapshot);
            Hp2LevelFlow.SetEntryTravel(w, st.EntryTravel);
            return w;
        }
    }

    /// <summary>
    /// The HP2 game state of a save (with the world snapshot): the level, the travel properties it was entered with and a
    /// summary for slot lists and checks — the four houses' points, beans, wizard cards, health, spells learned (harry
    /// .SpellBook), the story state (CurrentGameState, PreviousLevelName) and the challenge high scores. Versioned binary;
    /// travel values in the HP.Sim value encoding (<see cref="Snapshot.SaveValues"/>). Not the original's format.
    /// </summary>
    public sealed class Hp2GameState
    {
        public const int Version = 1;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("HP2STATE");

        public string Map = "";
        public string CurrentGameState = "", PreviousLevelName = "";
        /// <summary>Gryffindor, Hufflepuff, Ravenclaw, Slytherin.</summary>
        public int[] HousePoints = new int[4];
        public int Beans, BronzeCards, SilverCards, GoldCards, Health;
        public string[] Spells = Array.Empty<string>();
        /// <summary>Rictusempra, Skurge, Diffindo, Spongify (harry.ChallengeScores[i].nHighScore).</summary>
        public int[] ChallengeHighScores = new int[4];
        /// <summary>The travel properties the level was entered with (null: none).</summary>
        public Dictionary<string, object> EntryTravel;

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                w.Write(Magic);
                w.Write(Version);
                w.Write(Map ?? "");
                w.Write(CurrentGameState ?? "");
                w.Write(PreviousLevelName ?? "");
                for (int i = 0; i < 4; i++) w.Write(HousePoints != null && i < HousePoints.Length ? HousePoints[i] : 0);
                w.Write(Beans); w.Write(BronzeCards); w.Write(SilverCards); w.Write(GoldCards); w.Write(Health);
                w.Write(Spells?.Length ?? 0);
                if (Spells != null) foreach (var s in Spells) w.Write(s ?? "");
                for (int i = 0; i < 4; i++) w.Write(ChallengeHighScores != null && i < ChallengeHighScores.Length ? ChallengeHighScores[i] : 0);
                w.Write(EntryTravel != null);
                if (EntryTravel != null)
                {
                    var b = Snapshot.SaveValues(EntryTravel);
                    w.Write(b.Length);
                    w.Write(b);
                }
            }
            return ms.ToArray();
        }

        public static Hp2GameState FromBytes(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            var m = r.ReadBytes(Magic.Length);
            for (int i = 0; i < Magic.Length; i++) if (i >= m.Length || m[i] != Magic[i]) throw new InvalidDataException("not an HP2 game state");
            int ver = r.ReadInt32();
            if (ver != Version) throw new InvalidDataException($"HP2 game state version {ver} (expected {Version})");
            var s = new Hp2GameState { Map = r.ReadString(), CurrentGameState = r.ReadString(), PreviousLevelName = r.ReadString() };
            for (int i = 0; i < 4; i++) s.HousePoints[i] = r.ReadInt32();
            s.Beans = r.ReadInt32(); s.BronzeCards = r.ReadInt32(); s.SilverCards = r.ReadInt32(); s.GoldCards = r.ReadInt32(); s.Health = r.ReadInt32();
            int n = r.ReadInt32();
            s.Spells = new string[n];
            for (int i = 0; i < n; i++) s.Spells[i] = r.ReadString();
            for (int i = 0; i < 4; i++) s.ChallengeHighScores[i] = r.ReadInt32();
            if (r.ReadBoolean()) s.EntryTravel = Snapshot.RestoreValues(r.ReadBytes(r.ReadInt32()));
            return s;
        }
    }
}
