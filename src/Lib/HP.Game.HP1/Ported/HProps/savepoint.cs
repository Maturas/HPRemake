using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.savepoint (the floating save book): Harry touching it saves the game. The book is
    /// inactive while Harry is still within 100 units one second after it appears.
    /// </summary>
    public partial class savepoint
    {
        /// <summary>Custom SimEvent tag the presentation turns into a save of the selected slot (m3-presentation.md §4).</summary>
        public const string SaveGameEvent = "SaveGame";

        /// <summary>HarryPotter.savepoint.PostBeginPlay: Super, then a one-shot 1 s timer.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetTimer(1.0f, false);
        }

        /// <summary>HarryPotter.savepoint.Timer: active once Harry is farther than 100 (2D).</summary>
        public override void Global_Timer()
        {
            if (PlayerHarry != null && VSize2D(PlayerHarry.Location - Location) > 100f) Inactive = false;
        }

        /// <summary>
        /// HarryPotter.savepoint.Touch: save sound, vanish, then HPConsole.MenuBook.SaveSelectedSlot →
        /// FESlotPage.SaveSelectedSlot: Harry's LifePotions are raised to half the maximum (simulation), and the save
        /// itself is requested from the presentation with a Custom "SaveGame" event (the menu book and slots are
        /// presentation). Not the original (co-op): any player Harry may touch it; the top-up applies to the toucher.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            var h = Other as HPBase.baseHarry;
            if ((Other == PlayerHarry || (h != null && h.bIsPlayer && h.PlayerIndex >= 0)) && !Inactive)
            {
                PlaySound("HPSounds.menu_sfx.save_game", HP.Sim.SoundSlot.Interact);
                Inactive = true;
                Destroy();
                if (h != null && h.lifePotions < h.MaxLifePotions / 2f) h.lifePotions = h.MaxLifePotions / 2f;
                XLevel?.Emit(new SimEvent(SimEventKind.Custom, this, SaveGameEvent));
            }
        }
    }
}

