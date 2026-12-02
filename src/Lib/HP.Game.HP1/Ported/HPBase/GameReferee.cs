using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.GameReferee (work/hp1/src/HPBase/GameReferee.uc): the base of the mini-game referees (broom
    /// lesson, Remembrall chase, flying keys, Quidditch). Touch/hit/cut-scene/trigger events of the game reach it; the
    /// defaults only report them (M4.8).
    /// </summary>
    public partial class GameReferee
    {
        /// <summary>Custom event of an unlocked front-end extra ("UnlockQuidditch:&lt;what&gt;", see <see cref="UnlockQuidditch"/>).</summary>
        public const string UnlockQuidditchEvent = "UnlockQuidditch";

        /// <summary>HPBase.GameReferee.PreBeginPlay: Super; the first baseHarry channels the messages.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
        }

        /// <summary>HPBase.GameReferee.OnTouchEvent: unexpected touch — a message.</summary>
        public virtual void Global_OnTouchEvent(Pawn Subject, Actor Object) => PlayerHarry?.ClientMessage(Subject?.ObjectName + " touched " + Object?.ObjectName);

        /// <summary>HPBase.GameReferee.OnHitEvent: unexpected hit — a message.</summary>
        public virtual void Global_OnHitEvent(Pawn Subject) => PlayerHarry?.ClientMessage(Subject?.ObjectName + " hit an obstacle");

        /// <summary>HPBase.GameReferee.OnCutSceneEvent: unexpected cut-scene trigger — a message.</summary>
        public virtual void Global_OnCutSceneEvent(Name CutSceneTag) => PlayerHarry?.ClientMessage("CutScene " + CutSceneTag + " triggered GameReferee");

        /// <summary>HPBase.GameReferee.OnTriggerEvent: unexpected trigger — a message.</summary>
        public virtual void Global_OnTriggerEvent(Actor Other, Pawn EventInstigator) => PlayerHarry?.ClientMessage(Other?.ObjectName + " triggered GameReferee");

        /// <summary>HPBase.GameReferee.Trigger: a cut scene (baseScript) → OnCutSceneEvent(its Tag), anything else → OnTriggerEvent.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Other is baseScript cut) OnCutSceneEvent(cut.Tag);
            else OnTriggerEvent(Other, EventInstigator);
        }

        /// <summary>
        /// HPBase.GameReferee.OnPlayerPossessed: Console = the player's console. Not the original: the simulation has no
        /// viewport console; <see cref="Console"/> stays None and the subclasses read "in hub flow" (M4.8 §4).
        /// </summary>
        public virtual void OnPlayerPossessed() { }

        /// <summary>HPBase.GameReferee.OnPlayerDying: a message.</summary>
        public virtual void Global_OnPlayerDying() => PlayerHarry?.ClientMessage("Player dying...");

        /// <summary>HPBase.GameReferee.OnPlayersDeath: Level.Game.RestartGame.</summary>
        public virtual void Global_OnPlayersDeath()
        {
            PlayerHarry?.ClientMessage("Player died; restarting game");
            RestartGame(this);
        }

        /// <summary>HPBase.GameReferee.OnActionKeyPressed: a message.</summary>
        public virtual void Global_OnActionKeyPressed() => PlayerHarry?.ClientMessage("Action key pressed");

        /// <summary>
        /// Engine.GameInfo.RestartGame as the referees call it (Level.Game.RestartGame → ServerTravel("?Restart")): the
        /// level flow reads "?Restart" as the current map again (<see cref="Hp1LevelFlow.ChangeLevel"/>). Not the
        /// original: travel items are kept (M4.8 §4).
        /// </summary>
        public static void RestartGame(Actor source)
        {
            if (source?.XLevel == null) return;
            Hp1LevelFlow.ChangeLevel(source, "?Restart", true);
        }

        /// <summary>
        /// FEQuidMatchPage.UnlockQuidditch as the referees call it through HPConsole.menuBook. Not the original: the front
        /// end is not in the simulation; the page's logic is <see cref="Quidditch.QuidLeague"/> (M4.10), and the event
        /// "UnlockQuidditch:&lt;what&gt;" tells the host (M4.8 §4).
        /// </summary>
        public void UnlockQuidditch(string what)
        {
            Quidditch.QuidLeague.Of(XLevel).UnlockQuidditch(what);
            XLevel?.Emit(new SimEvent(SimEventKind.Custom, this, UnlockQuidditchEvent + ":" + what, 0f));
        }
    }
}
