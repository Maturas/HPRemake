using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// H3.CHK round 3: the secret areas.
// * HGame.SecretAreaMarker (work/hp3/src/HGame/SecretAreaMarker.uc): the first activation plays FoundSound and tells the
//   game's SecretManager; its found flag is kept in the persistent store under Level.ID + Name.
// * HGame.SecretManager (SecretManager.uc): the secrets found per level (FoundStatus: the level ID, the number of
//   markers, the number found, a linked level — Ch1/Ch1B, Ch2/Ch2B, Glacius/GlaciusB count together), the HUD's secrets
//   item (HudItemSecrets, item 12: GetSecretCountForLevel, faded in when one is found).
// **Not the original (labelled):** HGame.PostBeginPlay spawns the SecretManager with the game info at every level start;
// the simulation has no game info, so it is spawned on first use (a secret found, travel data restored) — until then the
// HUD's count is the one an unused manager gives (no entry found: 0). The persistent store (SavePersistentData /
// RestorePersistentData "SM_*" and the markers' Level.ID $ Name) is the travel data's "sm" value (Hp3Simulation
// CaptureTravel / ApplyTravel) and the world snapshot, as for the shields, cards and portrait passwords.
namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>HGame(Level.Game).SecretManager: the world's manager, spawned on first use (see the file note).</summary>
        public static HP.Game.HP3.HGame.SecretManager SecretManagerOf(World w, bool spawn = true)
        {
            if (w?.Level == null) return null;
            foreach (var a in w.Actors)
                if (a is HP.Game.HP3.HGame.SecretManager m && !m.bDeleteMe) return m;
            return spawn ? w.Level.Spawn<HP.Game.HP3.HGame.SecretManager>() : null;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class SecretAreaMarker
    {
        /// <summary>SecretAreaMarker.PreBeginPlay: no collision unless bUseCollision.</summary>
        public override void Global_PreBeginPlay()
        {
            if (!bUseCollision) SetCollision(false, false, false);
        }

        /// <summary>SecretAreaMarker.Activate: once — FoundSound (SLOT_None) and SecretManager.SecretFound.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (!bFound)
            {
                if (!FoundSound.IsNone) PlaySound(FoundSound, SoundSlot.None);
                Hp3Game.SecretManagerOf(XLevel)?.SecretFound();
            }
            bFound = true;
        }

        /// <summary>The persistent store's key of this marker (SavePersistentData: Level.ID $ string(Name)).</summary>
        public string PersistentKey => (Level?.ID ?? "") + ObjectName.Text;
    }

    public partial class SecretManager
    {
        /// <summary>The persistent store's found markers (SecretAreaMarker.SavePersistentData's Level.ID $ Name keys) carried
        /// from earlier levels, comma separated (see the file note).</summary>
        public string FoundMarkerKeys = "";

        int IndexOfLevel()
        {
            string id = Level?.ID ?? "";
            for (int i = 0; i < NumValidEntries; i++)
                if (string.Equals(FoundStatus[i].LevelID, id, StringComparison.OrdinalIgnoreCase)) return i;
            return NumValidEntries;
        }

        /// <summary>SecretManager.SecretFound: the level's entry (added when missing) counts one more; the HUD's secrets item
        /// (12) fades in and out.</summary>
        public virtual void SecretFound()
        {
            int i = IndexOfLevel();
            if (i == NumValidEntries) AddLevel();
            if (i >= MAXLEVELS) return;
            FoundStatus[i].NumFound++;
            if (Level?.PlayerHeroActor?.Controller is PlayerController pc) Hp3Game.HudOf(pc)?.FadeHudItem(12);
        }

        /// <summary>SecretManager.GetSecretCountForLevel: found in this level plus its linked level.</summary>
        public virtual int GetSecretCountForLevel()
        {
            int Count = 0;
            string id = Level?.ID ?? "";
            for (int i = 0; i < NumValidEntries; i++)
                if (string.Equals(FoundStatus[i].LevelID, id, StringComparison.OrdinalIgnoreCase))
                    Count = FoundStatus[i].LinkedLevel == -1 ? FoundStatus[i].NumFound : FoundStatus[i].NumFound + FoundStatus[FoundStatus[i].LinkedLevel].NumFound;
            return Count;
        }

        /// <summary>SecretManager.GetTotalSecretsForLevel: the markers of this level plus its linked level's (the level is
        /// added when it has no entry).</summary>
        public virtual int GetTotalSecretsForLevel()
        {
            int Count = 0;
            int i = IndexOfLevel();
            if (i < NumValidEntries)
                Count = FoundStatus[i].LinkedLevel == -1 ? FoundStatus[i].NumInLevel : FoundStatus[i].NumInLevel + FoundStatus[FoundStatus[i].LinkedLevel].NumInLevel;
            else
            {
                AddLevel();
                if (i < MAXLEVELS) Count = FoundStatus[i].NumInLevel;
            }
            return Count;
        }

        /// <summary>SecretManager.AddLevel: an entry for this level — its SecretAreaMarkers counted, none found, no link.</summary>
        public virtual void AddLevel()
        {
            if (NumValidEntries >= MAXLEVELS) return;
            int n = 0;
            foreach (var _ in AllActors<SecretAreaMarker>()) n++;
            FoundStatus[NumValidEntries] = new LevelSecretStatus { LevelID = Level?.ID ?? "", LinkedLevel = -1, NumInLevel = n, NumFound = 0 };
            NumValidEntries++;
        }

        /// <summary>SavePersistentData ("SM_ValidEntries", "SM_LevelID/NumFound/NumInLevel/LinkedLevel" i) plus the
        /// markers' found flags, as one travel string: "entries|markers", entries "id:found:inLevel:linked;…".</summary>
        public string SaveFound()
        {
            var entries = Enumerable.Range(0, NumValidEntries).Select(i => $"{FoundStatus[i].LevelID}:{FoundStatus[i].NumFound}:{FoundStatus[i].NumInLevel}:{FoundStatus[i].LinkedLevel}");
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var k in (FoundMarkerKeys ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) keys.Add(k);
            foreach (var m in AllActors<SecretAreaMarker>()) if (m.bFound) keys.Add(m.PersistentKey);
            return string.Join(";", entries) + "|" + string.Join(",", keys);
        }

        /// <summary>RestorePersistentData from <see cref="SaveFound"/>'s string; the markers of this level found before are
        /// found again (SecretAreaMarker.RestorePersistentData).</summary>
        public void RestoreFound(string saved)
        {
            if (string.IsNullOrEmpty(saved)) return;
            int bar = saved.IndexOf('|');
            string entries = bar >= 0 ? saved.Substring(0, bar) : saved, keys = bar >= 0 ? saved.Substring(bar + 1) : "";
            var list = entries.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            NumValidEntries = 0;
            foreach (var e in list)
            {
                var p = e.Split(':');
                if (p.Length < 4 || NumValidEntries >= MAXLEVELS) continue;
                FoundStatus[NumValidEntries++] = new LevelSecretStatus
                {
                    LevelID = p[0], NumFound = int.TryParse(p[1], out int f) ? f : 0,
                    NumInLevel = int.TryParse(p[2], out int n) ? n : 0, LinkedLevel = int.TryParse(p[3], out int l) ? l : -1,
                };
            }
            FoundMarkerKeys = keys;
            var set = new HashSet<string>(keys.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            foreach (var m in AllActors<SecretAreaMarker>()) if (set.Contains(m.PersistentKey)) m.bFound = true;
        }
    }

    /// <summary>HudItemSecrets.GetCount: SecretManager.GetSecretCountForLevel (no manager yet: 0, see the file note).</summary>
    public partial class HudItemSecrets
    {
        public override void Global_PreBeginPlay() { }
        public override int GetCount() => Hp3Game.SecretManagerOf(XLevel, spawn: false)?.GetSecretCountForLevel() ?? 0;
    }
}
