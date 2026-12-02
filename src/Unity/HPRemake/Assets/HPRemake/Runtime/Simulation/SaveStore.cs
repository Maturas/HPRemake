using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HPRemake.Simulation
{
    /// <summary>
    /// One saved game: the simulation snapshot plus the slot metadata the original kept in Engine.GameSaveInfo
    /// (HPMenu.HPConsole.SaveSelectedSlot: "SaveGame N" writes the level snapshot Save\SaveN.usa, then
    /// SaveGameSaveInfo("GameSaveInfo"$N) the numBeans/numStars/numPoints/savePointID/currentLevelString shown by the
    /// slot pages FESlotPage/FELoadPage). **Not the original format**: our file holds the HP.Sim snapshot (M2 snapshot
    /// path), the metadata and an optional thumbnail, versioned. Version 2 (HP2 saves, H2 "UI and saves") adds the game's
    /// own state (<see cref="GameState"/>: HP.Game.HP2.Hp2GameState); version 1 files still load.
    /// </summary>
    public sealed class SaveGame
    {
        public const int CurrentVersion = 2;
        public int Version = CurrentVersion;
        public string Map;
        public int Tick;
        public DateTime SavedUtc;
        /// <summary>What triggered it: "manual", "savepoint", "levelstart", "quick".</summary>
        public string Reason = "manual";
        public SaveInfo Info;
        /// <summary>Player slots that had a pawn when saving (co-op).</summary>
        public int Players = 1;
        public byte[] Snapshot = Array.Empty<byte>();
        /// <summary>PNG thumbnail (may be empty).</summary>
        public byte[] Thumbnail = Array.Empty<byte>();
        /// <summary>Version 2: the game's own state next to the snapshot (HP2: Hp2GameState — map, entry travel, summary); may be empty.</summary>
        public byte[] GameState = Array.Empty<byte>();

        static readonly byte[] Magic = Encoding.ASCII.GetBytes("HPRSAVE1");

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                w.Write(Magic);
                w.Write(Version);
                w.Write(Map ?? "");
                w.Write(Tick);
                w.Write(SavedUtc.ToBinary());
                w.Write(Reason ?? "");
                w.Write(Info.NumBeans); w.Write(Info.NumStars); w.Write(Info.NumPoints); w.Write(Info.SavePointId); w.Write(Info.CurrentLevel ?? "");
                w.Write(Players);
                w.Write(Snapshot.Length); w.Write(Snapshot);
                w.Write(Thumbnail.Length); w.Write(Thumbnail);
                w.Write(GameState.Length); w.Write(GameState);
            }
            return ms.ToArray();
        }

        /// <summary>Reads a save; <paramref name="headerOnly"/> skips the snapshot and thumbnail (slot lists; the game state is read).</summary>
        public static SaveGame FromBytes(byte[] data, bool headerOnly = false)
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            var m = r.ReadBytes(Magic.Length);
            for (int i = 0; i < Magic.Length; i++) if (i >= m.Length || m[i] != Magic[i]) throw new InvalidDataException("not a save file");
            var s = new SaveGame { Version = r.ReadInt32() };
            if (s.Version < 1 || s.Version > CurrentVersion) throw new InvalidDataException($"save version {s.Version} (expected 1..{CurrentVersion})");
            s.Map = r.ReadString();
            s.Tick = r.ReadInt32();
            s.SavedUtc = DateTime.FromBinary(r.ReadInt64());
            s.Reason = r.ReadString();
            s.Info = new SaveInfo { NumBeans = r.ReadInt32(), NumStars = r.ReadInt32(), NumPoints = r.ReadInt32(), SavePointId = r.ReadInt32(), CurrentLevel = r.ReadString() };
            s.Players = r.ReadInt32();
            if (headerOnly && s.Version < 2) return s;
            int n = r.ReadInt32();
            if (headerOnly) r.BaseStream.Seek(n, SeekOrigin.Current); else s.Snapshot = r.ReadBytes(n);
            n = r.ReadInt32();
            if (headerOnly) r.BaseStream.Seek(n, SeekOrigin.Current); else s.Thumbnail = r.ReadBytes(n);
            // Version 2: the game state (small; slot lists show it, so it is read with the header too).
            if (s.Version >= 2) s.GameState = r.ReadBytes(r.ReadInt32());
            return s;
        }
    }

    /// <summary>
    /// Save slots on disk (per machine, outside the simulation): slot N → "save{N}.hpsave" in <see cref="Directory"/>.
    /// HP1 has 6 slots (FESlotPage.SaveSlots[6], NUM_SAVE_SLOTS) and saves only into the selected slot, from savepoint
    /// books and on the first tick of every level (HPConsole.Tick → SaveSelectedSlot → FESlotPage.SaveSelectedSlot →
    /// HPConsole.DoLevelSave(slot), slot 99 when none is selected). We keep slots 0..5 for that, plus a quick-save slot
    /// (QoL, not the original).
    /// </summary>
    public sealed class SaveStore
    {
        public const int Slots = 6;
        /// <summary>Not the original (QoL): quick save/load (F5/F9) and the pause menu's "Save game".</summary>
        public const int QuickSlot = 98;
        /// <summary>HPConsole.DoLevelSave(99): the slot used when no slot is selected.</summary>
        public const int NoSelectionSlot = 99;

        public string Directory { get; }

        public SaveStore(string directory)
        {
            Directory = directory ?? throw new ArgumentNullException(nameof(directory));
        }

        public string PathOf(int slot) => System.IO.Path.Combine(Directory, $"save{slot}.hpsave");

        public void Write(int slot, SaveGame s)
        {
            System.IO.Directory.CreateDirectory(Directory);
            string path = PathOf(slot), tmp = path + ".tmp";
            File.WriteAllBytes(tmp, s.ToBytes());
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public SaveGame Read(int slot, bool headerOnly = false)
        {
            string p = PathOf(slot);
            if (!File.Exists(p)) return null;
            try { return SaveGame.FromBytes(File.ReadAllBytes(p), headerOnly); }
            catch (Exception) { return null; }
        }

        public bool Exists(int slot) => File.Exists(PathOf(slot));

        public void Delete(int slot) { if (File.Exists(PathOf(slot))) File.Delete(PathOf(slot)); }

        /// <summary>Headers of the game slots 0..5 (null for empty ones).</summary>
        public List<SaveGame> List()
        {
            var l = new List<SaveGame>();
            for (int i = 0; i < Slots; i++) l.Add(Read(i, true));
            return l;
        }
    }
}
