using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.CHK2: KWAction_ShowHUDItem (work/hp3/src/kwGame/KWAction_ShowHUDItem.uc) — the first player controller's HUD
    /// shows the HUD item of that tag (1080PortShort: "ShowHUDItem Hermione"); was unported.
    /// </summary>
    public partial class KWAction_ShowHUDItem
    {
        public override bool InitActionFor(KWCutController C)
        {
            foreach (var CP in C.AllActors<PlayerController>())
            {
                Hp3Game.HudOf(CP)?.ShowHUDItem(ActorTag);
                return false;
            }
            return false;
        }

        public override void SerializeFrom(string args)
        {
            string TS = KWHelper.ParseDelimitedString(args, " ", 1, true);
            if (TS != "") ActorTag = TS;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.CHK2: HPAction_GiveMap (work/hp3/src/HGame/HPAction_GiveMap.uc) — 1005TaskedShop: the twins give Harry the
    /// Marauder's Map: a MaraudersMap inventory item on the level's inventory carrier unless it has one (the map screen,
    /// Tab_Maps / HPHeroController.ShowMap, looks for it); was unported.
    /// </summary>
    public partial class HPAction_GiveMap
    {
        public override bool InitActionFor(KWCutController C)
        {
            var carrier = C.Level.InventoryCarrierPawn as KWPawn;
            if (carrier == null) return false;   // Accessed None in the original
            if (carrier.FindInventoryType(typeof(MaraudersMap)) != null) return false;
            var mm = C.Spawn<MaraudersMap>();
            carrier.AddInventory(mm);
            return false;
        }

        public override string GetActionString() => ActionString;
    }

    // HPAction_GivePortShortcuts and PortraitPasswordManager.EnablePortraitShortcuts: ported in PortraitPasswords.cs (hp3content17).
}
