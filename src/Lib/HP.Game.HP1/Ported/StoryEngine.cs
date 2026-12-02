using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1
{
    /// <summary>Engine.Actor ESoundSlot values (work/hp1/src/Engine/Actor.uc) as PlaySound slot bytes.</summary>
    public static class Hp1Slot
    {
        public const byte None = 0, Misc = 1, Pain = 2, Interact = 3, Ambient = 4, Talk = 5, Interface = 6;
    }

    /// <summary>
    /// Engine-side helpers the story ports call that HP.Sim does not provide (yet): console messages, game speed,
    /// dialog sound durations, cut-scene presentation events. Each cites the original function it stands for.
    /// </summary>
    public static class StoryEngine
    {
        /// <summary>
        /// Engine.PlayerPawn.ClientMessage / Pawn.ClientMessage: text for the console and the HUD message area. HP1 shows
        /// no console in the shipped game and HPHud does not draw these messages, so it has no visible or simulation
        /// effect; the cut-scene debug output (DebugPrint, error lines) goes through it. Not emitted as an event.
        /// </summary>
        public static void ClientMessage(this Pawn p, string s) { }

        /// <summary>Engine.PlayerPawn.NormalSpeed: Level.Game.SetGameSpeed(1.0) → Level.TimeDilation = 1.</summary>
        public static void NormalSpeed(this PlayerPawn p)
        {
            if (p?.Level != null) p.Level.TimeDilation = 1f;
        }


        /// <summary>Core.Object.VRand: random unit vector. **uncertain**: UE1's VRand draws (FRand order) not verified.</summary>
        public static Vector VRand(this Actor a)
        {
            Vector v;
            // UE1 (UnMath FRand-based rejection sampling in FVector VRand()): x,y,z in [-1,1], reject |v|²>1, normalise.
            do
            {
                v = new Vector(a.FRand() * 2f - 1f, a.FRand() * 2f - 1f, a.FRand() * 2f - 1f);
            } while (v.SizeSquared() > 1f);
            return v.SafeNormal();
        }

        /// <summary>
        /// The recurring script idiom <c>foreach AllActors(class'baseHarry', p) if (p.bIsPlayer &amp;&amp; p != Self) break;</c>:
        /// the first player Harry, None when the loop runs out (UE1 iterators leave the variable None).
        /// With co-op players this is still the level's own Harry (player 1): spawned co-op Harrys are appended to the
        /// actor list, so harry0 is always found first.
        /// </summary>
        public static HPBase.baseHarry FirstPlayerHarry(Actor self)
        {
            foreach (var h in self.AllActors<HPBase.baseHarry>())
                if (h.bIsPlayer && h != self) return h;
            return null;
        }



        /// <summary>
        /// Test/development helper, not the original: stops every cut scene that is playing or waiting to start at level
        /// load (bPlaying = false, bCanPlay = false) and hands Harry back to the player (CutRelease, cut-scene mode off),
        /// for tests that exercise gameplay without playing the intro first.
        /// </summary>
        public static void StopCutScenes(World w)
        {
            foreach (var cs in w.AllActors<HPBase.CutScene>())
            {
                if (cs.bPlaying || cs.bLevelLoadStarts) { cs.bPlaying = false; cs.bCanPlay = false; }
            }
            foreach (var h in w.AllActors<HPBase.baseHarry>())
            {
                var hud = h.CutHud();
                if (hud != null) { hud.bCutSceneMode = false; hud.curCutScene = null; }
                if (h.GetStateName().Text.StartsWith("Cut", System.StringComparison.OrdinalIgnoreCase)) h.CutRelease();
            }
        }

        /// <summary>Custom presentation event: a cut-scene line asked for a level change (CUT_CHANGELEVEL).</summary>
        public const string ChangeLevelEvent = "ChangeLevel";
        /// <summary>Custom presentation event: a screen fade started (ClientFadeIn/ClientFadeOut on a player).</summary>
        public const string FadeEvent = "Fade";
    }
}
