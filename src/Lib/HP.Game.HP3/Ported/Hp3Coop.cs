using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;

namespace HP.Game.HP3
{
    /// <summary>
    /// HP3 co-op heroes (owner decision H3D1, H3.md §5; **not the original**: HP3 is single player) — H3.2. Every player
    /// keeps a hero: player 1 joins as KWGame.Login does (the bIsMainPlayer pawn, normally Harry), player 2 takes Ron,
    /// player 3 Hermione. With fewer than three players the unclaimed heroes stay as the level has them (AI companions
    /// are a later chunk) and the party switch possesses them for player 1 as the original does; a switch to a hero
    /// another player plays makes that player the leader (KWPawn.SwitchControlToPawn). Each player has an own
    /// HarryController (the heroes' DefaultPlayerControllerClass) and an own BaseCam.
    /// </summary>
    public static class Hp3Coop
    {
        public static readonly Name GuestTag = "HP3CoopGuest";
        static readonly Type[] Roster = { typeof(harry), typeof(Ron), typeof(Hermione) };

        /// <summary>The hero class a co-op slot plays (1 → Ron, 2 → Hermione), null for others.</summary>
        public static Type HeroClassFor(int slot) => slot == 1 ? typeof(Ron) : slot == 2 ? typeof(Hermione) : null;

        /// <summary>
        /// Prefer the seat's usual hero, then use an available party member. Challenge maps can supply the lead alone.
        /// </summary>
        public static Pawn HeroFor(World w, int slot)
        {
            var preferred = HeroClassFor(slot);
            if (preferred == null) return null;
            var lead = w.Level.PlayerHeroActor as HPHeroPawn
                ?? w.AllActors<KWHeroController>().FirstOrDefault(c => c.PlayerIndex == 0)?.Pawn as HPHeroPawn;
            if (lead == null) return null;
            w.Level.PlayerHeroActor ??= lead;
            var placed = w.AllActors<HPHeroPawn>().ToArray();
            var taken = new HashSet<Type>(placed.Where(p => p == lead || HumanController(p) != null).Select(p => p.GetType()));
            foreach (var cls in new[] { preferred }.Concat(Roster).Distinct())
            {
                if (taken.Contains(cls)) continue;
                var hero = placed.Where(p => p.GetType() == cls && Claimable(w, p))
                    .OrderBy(p => (p.Location - lead.Location).SizeSquared()).FirstOrDefault();
                if (hero == null)
                {
                    hero = w.SpawnActor(cls, null, GuestTag, lead.Location, lead.Rotation, null) as HPHeroPawn;
                    if (hero == null) continue;
                    hero.bDontPossess = false;
                    hero.bHidden = false;
                    hero.Label = $"Local player {slot + 1}";
                }
                hero.bIsMainPlayer = false;
                // A hero a cut scene holds stays where the scene has it (the scene gives it to the player at its end).
                if (hero.Controller is KWCutController) return hero;
                if (hero.Tag == GuestTag || w.FrameCount > 0 || !w.AllActors<CutFactory>().Any())
                    PlaceHero(w, hero, lead, slot, placed.Where(p => p == lead || HumanController(p) != null).ToArray());
                return hero;
            }
            return null;
        }

        /// <summary>
        /// A placed hero a co-op seat may take over: in the current game state, alive, one of the level's party heroes (its
        /// Tag is its class name: not the scene-only copies such as the Shack's RonCutscene, COMC's fakeharry or the Dementor
        /// battle's harryAsDAD), not played by anyone, and shown (hidden ones only while the level starts). FB1210 C9 (owner,
        /// online): a companion a cut scene holds counts too. Before, a seat joining during a scene (an online guest joins
        /// after the host's level started, usually during its opening scene) found no free Ron/Hermione and spawned a second
        /// one beside the level's NPC.
        /// </summary>
        static bool Claimable(World w, HPHeroPawn p)
        {
            if (!p.bInCurrentGameState || p.Health <= 0 || p.bDeleteMe) return false;
            if (!p.Tag.IsNone && !string.Equals(p.Tag.Text, p.GetType().Name, StringComparison.OrdinalIgnoreCase)) return false;
            if (p.Controller is KWCutController cut) return !(cut.PendingController is PlayerController pc && pc.PlayerIndex >= 0);
            return !p.bHidden || w.FrameCount < 8;
        }

        /// <summary>
        /// FB1210 C9 (co-op, **not the original**; <see cref="SimHost.Ue2CoopTakeOver"/>): a joining seat's controller takes a
        /// companion that a running cut scene holds. It waits in the scene's place of the companion's AI controller (stasis,
        /// as KWCutController.Start leaves a pending controller) and gets the hero when the scene lets go of it
        /// (KWCutController Scripting.UnPossess → SwitchToPawn). The AI controller is left without a pawn (in the scene's
        /// stasis), as a join outside a scene leaves it without one (SimHost.Ue2AddCoopPlayer).
        /// </summary>
        public static bool TakeOver(Pawn hero, PlayerController player)
        {
            if (!(hero.Controller is KWCutController cut) || cut.PendingController is PlayerController pc && pc.PlayerIndex >= 0) return false;
            var ai = cut.PendingController;
            cut.PendingController = player;
            player.bStasis = true;
            player.Pawn = null;
            Hp3Game.HudOf(player)?.StartCutScene();
            // The AI controller stays as the scene left it: in stasis without a pawn (out of stasis it would tick its
            // companion states without a pawn).
            if (ai != null && !ai.bDeleteMe) ai.Pawn = null;
            return true;
        }

        public static PlayerController HumanController(HPHeroPawn hero)
        {
            var controller = hero.Controller is KWCutController cut ? cut.PendingController : hero.Controller;
            return controller is PlayerController player && player.PlayerIndex >= 0 && !player.bDeleteMe ? player : null;
        }

        internal static void RefreshHealthHud(World w)
        {
            foreach (var health in w.AllActors<HudItemHealth>()) health.RefreshCompanionIcons();
        }

        internal static void PlaceStartupParty(World w)
        {
            if (!(w.Level.PlayerHeroActor is HPHeroPawn lead)) return;
            var placed = new List<Actor> { lead };
            foreach (var hero in w.AllActors<HPHeroPawn>().ToArray())
            {
                if (hero == lead || !(HumanController(hero) is KWHeroController controller) || controller.Pawn != hero) continue;
                PlaceHero(w, hero, lead, controller.PlayerIndex, placed);
                hero.bHidden = false;
                controller.Camera?.InitTarget(hero, 0f, true);
                placed.Add(hero);
            }
        }

        static void PlaceHero(World w, HPHeroPawn hero, HPHeroPawn lead, int slot, IReadOnlyList<Actor> placed)
        {
            w.PlaceBeside(hero, lead, slot, placed, requireFloor: true);
            hero.StopMovement();
            hero.SetRotation(lead.Rotation);
            if (hero.Physics == EPhysics.PHYS_None) hero.SetPhysics(EPhysics.PHYS_Falling);
        }

        // ------------------------------------------------------------------------------------------------ cut scenes

        /// <summary>
        /// FB1210 C4/C8 (co-op, owner 2026-12-10; **not the original**: HP3 is single player). While a cut scene holds the
        /// leading hero (Level.PlayerHeroActor possessed by a KWCutController: the scenes that take over the hero, e.g. the
        /// Carpe Retractum intro, the imp introduction), every other player's pawn that the scene does not hold is hidden,
        /// touches and blocks nothing and is frozen (its controller in stasis: no input, as a scene's pending controller).
        /// Before, partners stood visible in the scene (C4), and a scene that walks the leader on and closes a gate behind
        /// him (6030Ch1IntroGnome: "Trigger BackTImpRoom") left them outside (C8). When the scene lets go of the leader the
        /// hidden partners reappear beside him (World.PlaceBeside on a floor, his facing), so nobody is left behind a door
        /// the scene closed. A pawn the scene takes while hidden (it becomes one of its actors) is shown again at once, and
        /// a pawn whose player left is shown where it is. Camera-only scenes leave everyone playing. One player: nobody to
        /// hide. Per tick from World.CoopSync (deterministic, actor order); the flags are snapshotted (KWPawn.CoopScene*).
        /// </summary>
        public static void SyncScenes(World w)
        {
            var lead = w.Level?.PlayerHeroActor as Pawn;
            bool scene = lead != null && !lead.bDeleteMe && lead.Controller is KWCutController;
            // The Express Dementor puzzle's player (FB1126 T39: Ron's seat plays it while Harry collapses in a scene).
            var dementorPlayer = scene ? Hp3Game.DementorPuzzleController(w) : null;
            List<Actor> placed = null;
            int n = 0;
            var actors = w.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                if (!(actors[i] is KWHeroController ctrl) || ctrl.bDeleteMe || ctrl.PlayerIndex < 0) continue;
                if (!(ctrl.Pawn is KWPawn p) || p == lead || p.bDeleteMe) continue;
                bool hide = scene && ctrl != dementorPlayer;
                if (hide && !p.CoopSceneHidden && !ctrl.bStasis) HideForScene(p, ctrl);
                else if (!hide && p.CoopSceneHidden)
                {
                    ShowAfterScene(p);
                    ctrl.bStasis = false;
                    if (!scene && p is HPHeroPawn hero && lead is HPHeroPawn leader)
                    {
                        placed ??= new List<Actor> { leader };
                        PlaceHero(w, hero, leader, n++, placed);
                        placed.Add(hero);
                        ctrl.SetRotation(hero.Rotation);
                    }
                }
            }
            // Marked pawns no longer a player's own (a scene took it, or the player left): shown where they are.
            for (int i = 0; i < actors.Count; i++)
                if (actors[i] is KWPawn q && q.CoopSceneHidden && !q.bDeleteMe &&
                    !(q.Controller is KWHeroController k && k.PlayerIndex >= 0 && !k.bDeleteMe))
                    ShowAfterScene(q);
        }

        static void HideForScene(KWPawn p, KWHeroController ctrl)
        {
            p.CoopSceneHidden = true;
            p.CoopSavedHidden = p.bHidden;
            p.CoopSavedCollideActors = p.bCollideActors;
            p.CoopSavedBlockActors = p.bBlockActors;
            p.CoopSavedBlockPlayers = p.bBlockPlayers;
            p.SetCollision(false, false, false);
            p.bHidden = true;
            p.Velocity = new Vector(0f, 0f, p.Velocity.Z);
            p.Acceleration = Vector.Zero;
            ctrl.bStasis = true;
        }

        static void ShowAfterScene(KWPawn p)
        {
            p.CoopSceneHidden = false;
            p.bHidden = p.CoopSavedHidden;
            p.SetCollision(p.CoopSavedCollideActors, p.CoopSavedBlockActors, p.CoopSavedBlockPlayers);
            p.Acceleration = Vector.Zero;
        }

        /// <summary>Wires the HP3 co-op rules into a host (<see cref="SimHost.Ue2CoopHero"/>).</summary>
        public static SimHost Attach(SimHost host)
        {
            host.Ue2CoopHero = HeroFor;
            host.Ue2CoopTakeOver = TakeOver;
            host.World.Ue2CoopSync = SyncScenes;
            return host;
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>FB1210 C4/C8 (co-op, not the original): hidden by <see cref="Hp3Coop.SyncScenes"/> while a scene holds
        /// the leading hero; the saved visibility and collision come back when it ends.</summary>
        public bool CoopSceneHidden, CoopSavedHidden, CoopSavedCollideActors, CoopSavedBlockActors, CoopSavedBlockPlayers;
    }
}
