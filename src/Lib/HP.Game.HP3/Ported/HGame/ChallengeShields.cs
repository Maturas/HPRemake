using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

// H3.5 (hp3dev5): the challenge shields (work/hp3/src/HGame/ChallengeStar.uc, ChallengeStarInvItem.uc,
// ChallengeStarManager.uc, EndChallengeTrigger.uc; HPHeroPawn.AddInventory/GetInventoryCount). A shield picked up gives a
// ChallengeStarInvItem named after the shield's Tag ("CR_01"), which the hero hands to the game's ChallengeStarManager
// (found flags per level id, linked A/B levels); the HUD's stars counter reads NumFound; the challenge's end trigger
// sends its win event when every shield of the level pair was found.
// Not the original (labelled): HGame.InitGame spawns the manager — the port has no GameInfo, so it is spawned on first use
// per world (Hp3Game.ChallengeStarManagerOf); the persistent store is not ported — the found flags travel with the party
// (Hp3Simulation.CaptureTravel) and the end trigger's bAlreadyWon is not kept.
namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>HGame(Level.Game).ChallengeStarManager: the world's manager (spawned on first use, see the file note).</summary>
        public static HP.Game.HP3.HGame.ChallengeStarManager ChallengeStarManagerOf(World w)
        {
            if (w?.Level == null) return null;
            foreach (var a in w.Actors)
                if (a is HP.Game.HP3.HGame.ChallengeStarManager m && !m.bDeleteMe) return m;
            return w.Level.Spawn<HP.Game.HP3.HGame.ChallengeStarManager>();
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class ChallengeStarManager
    {
        static string LevelOf(string StarName) => StarName.Length >= 3 ? StarName.Substring(0, StarName.Length - 3) : "";
        static int IndexOf(string StarName)
        {
            string r = StarName.Length >= 2 ? StarName.Substring(StarName.Length - 2) : "";
            return int.TryParse(r, out int n) ? n - 1 : -1;
        }

        int[] Found(int i) => FoundStatus[i].Found ??= new int[MAXSHIELDS];

        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }

        /// <summary>ChallengeStarManager.ChallengeStarFound: "CR_03" → level "CR", shield 2 found.</summary>
        public virtual void ChallengeStarFound(ChallengeStarInvItem item)
        {
            if (item?.StarName == null) return;
            string LevelID = LevelOf(item.StarName);
            int StarIdx = IndexOf(item.StarName);
            if (StarIdx < 0 || StarIdx >= MAXSHIELDS) return;   // out of bounds in the original
            for (int i = 0; i < MAXLEVELS; i++)
                if (string.Equals(LevelID, FoundStatus[i].LevelID, StringComparison.OrdinalIgnoreCase)) Found(i)[StarIdx] = 1;
        }

        public virtual bool HasChallengeStarBeenFound(string StarName)
        {
            string LevelID = LevelOf(StarName ?? "");
            int StarIdx = IndexOf(StarName ?? "");
            if (StarIdx < 0 || StarIdx >= MAXSHIELDS) return false;
            for (int i = 0; i < MAXLEVELS; i++)
                if (string.Equals(LevelID, FoundStatus[i].LevelID, StringComparison.OrdinalIgnoreCase)) return Found(i)[StarIdx] != 0;
            return false;
        }

        int PosOf(string LevelIDIn)
        {
            string LevelID = !string.IsNullOrEmpty(LevelIDIn) ? LevelIDIn : Level?.ID ?? "";
            for (int i = 0; i < MAXLEVELS; i++)
                if (string.Equals(LevelID, FoundStatus[i].LevelID, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>ChallengeStarManager.NumFound: the level's found shields plus its linked level's.</summary>
        public virtual int NumFound(string LevelIDIn = default)
        {
            int pos = PosOf(LevelIDIn), n = 0;
            if (pos == -1) return 0;
            for (int i = 0; i < MAXSHIELDS; i++) if (Found(pos)[i] != 0) n++;
            int linked = FoundStatus[pos].LinkedLevel;
            if (linked != -1) for (int i = 0; i < MAXSHIELDS; i++) if (Found(linked)[i] != 0) n++;
            return n;
        }

        /// <summary>ChallengeStarManager.TotalInLevel: the level's shields plus its linked level's.</summary>
        public virtual int TotalInLevel(string LevelIDIn = default)
        {
            int pos = PosOf(LevelIDIn);
            if (pos == -1) return 0;
            int n = FoundStatus[pos].NumInLevel;
            if (FoundStatus[pos].LinkedLevel != -1) n += FoundStatus[FoundStatus[pos].LinkedLevel].NumInLevel;
            return n;
        }

        public virtual void FindAll()
        {
            for (int i = 0; i < MAXLEVELS; i++)
                for (int j = 0; j < FoundStatus[i].NumInLevel && j < MAXSHIELDS; j++) Found(i)[j] = 1;
        }

        /// <summary>The found flags as text (travel; see the file note).</summary>
        public string SaveFound()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < MAXLEVELS; i++) for (int j = 0; j < MAXSHIELDS; j++) sb.Append(Found(i)[j] != 0 ? '1' : '0');
            return sb.ToString();
        }

        public void RestoreFound(string s)
        {
            if (s == null) return;
            for (int i = 0; i < MAXLEVELS; i++) for (int j = 0; j < MAXSHIELDS; j++) { int k = i * MAXSHIELDS + j; if (k < s.Length) Found(i)[j] = s[k] == '1' ? 1 : 0; }
        }
    }

    public partial class ChallengeStar
    {
        /// <summary>ChallengeStar.SpawnCopy: unless a found final shield's ghost, a ChallengeStarInvItem named after the
        /// shield's Tag is given to the hero; no inventory is kept.</summary>
        public override HP.Game.HP3.Engine.Inventory SpawnCopy(Pawn Other)
        {
            if (!(bIsFinalShield && bIsGhost) && InventoryType != null)
            {
                var Copy = Spawn(InventoryType, Other, default, null, new Rotator(0, 0, 0)) as ChallengeStarInvItem;
                if (Copy != null)
                {
                    Copy.StarName = Tag.IsNone ? "" : Tag.Text;
                    Copy.GiveTo(Other);
                }
            }
            return null;
        }

        /// <summary>state HGame.ChallengeStar.Pickup: ValidTouch is Engine.Pickup's (Super(Pickup)).</summary>
        public partial class Pickup
        {
            public override bool ValidTouch(HP.Game.HP3.Engine.Pickup self, Actor Other) => self.PickupValidTouch(Other);
            // The rest of Engine.Pickup's Pickup state is inherited (the scaffold does not model cross-class state
            // extends: delegated here, as KWPickup.BounceIntoPlace does).
            public override void Touch(Actor self, Actor Other) => ((HP.Game.HP3.Engine.Pickup)self).PickupTouch(Other);
            public override void CheckTouching(HP.Game.HP3.Engine.Pickup self)
            {
                foreach (var t in (Actor[])self.Touching.Clone()) if (t is Pawn p && !self.bDeleteMe) self.Touch(p);
            }
            public override bool ReadyToPickup(HP.Game.HP3.Engine.Pickup self, float MaxWait) => true;
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) ((HP.Game.HP3.Engine.Pickup)a).CheckTouching();
                return Stop;
            }
        }

        /// <summary>ChallengeStar.PostPersistentDataRestored: a shield already found is a ghost.</summary>
        public override void PostPersistentDataRestored()
        {
            var CSMgr = Hp3Game.ChallengeStarManagerOf(XLevel);
            if (CSMgr != null && CSMgr.HasChallengeStarBeenFound(Tag.IsNone ? "" : Tag.Text)) MakeGhost();
        }

        /// <summary>ChallengeStar.MakeGhost: the blue shield skin, 80 % opacity, glow; a found final shield shows no HUD,
        /// other ghosts cannot be picked up.</summary>
        public override void MakeGhost()
        {
            bIsGhost = true;
            MultiSkins[0] = "HP3_Gameplay.GoldShield.GoldShieldBlue_SM";
            Opacity = 0.8f;
            AmbientGlow = 250;
            if (bIsFinalShield) bShowHUD = false;
            else SetCollision(false, false, false);
        }
    }

    public partial class HPHeroPawn
    {
        /// <summary>HGame.HPHeroPawn.AddInventory: shields and cards update the party's managers.</summary>
        public override bool AddInventory(HP.Game.HP3.Engine.Inventory NewItem)
        {
            if (NewItem is WizardCardInvItem card)
            {
                Hp3Game.WizardCardManagerOf(XLevel)?.WizardCardFound(card);
                return false;
            }
            if (NewItem is ChallengeStarInvItem cs)
            {
                Hp3Game.ChallengeStarManagerOf(XLevel)?.ChallengeStarFound(cs);
                return false;
            }
            return base.AddInventory(NewItem);
        }

        /// <summary>HGame.HPHeroPawn.GetInventoryCount: shields and cards are shared, 'Secret' 0, else Super.</summary>
        public override int GetInventoryCount(Name InventoryClassName)
        {
            if (InventoryClassName == "ChallengeStar") return Hp3Game.ChallengeStarManagerOf(XLevel)?.NumFound() ?? 0;
            if (InventoryClassName == "WizardCard") return Hp3Game.WizardCardManagerOf(XLevel)?.GetFoundCardCount() ?? 0;
            if (InventoryClassName == "Secret") return 0;
            return base.GetInventoryCount(InventoryClassName);
        }
    }

    public partial class EndChallengeTrigger
    {
        /// <summary>EndChallengeTrigger.PreBeginPlay: Event = LoseEvent, AlternateEvent = WinEvent.</summary>
        public override void Global_PreBeginPlay()
        {
            Event = LoseEvent;
            AlternateEvent = WinEvent;
        }

        /// <summary>EndChallengeTrigger.Activate: already won → AlreadyWonEvent; every shield of the level pair found →
        /// won, the win event; else the lose event (a possessed creature is released first).</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            var m = Hp3Game.ChallengeStarManagerOf(XLevel);
            bool bFinished = m != null && m.NumFound() == m.TotalInLevel();
            if (bAlreadyWon)
            {
                TriggerEvent(AlreadyWonEvent, this, null);
                return;
            }
            if (bFinished)
            {
                bAlreadyWon = true;
                bDoAlternateEvent = true;
            }
            else bDoAlternateEvent = false;
            if (Level.PlayerHeroActor is ControlCreature cc) cc.EndPossess(true);
            base.Activate(Other, Instigator);
        }
    }
}
