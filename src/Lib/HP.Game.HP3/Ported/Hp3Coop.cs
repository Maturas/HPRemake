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
        internal static readonly Name GuestTag = "HP3CoopGuest";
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
                var hero = placed.Where(p => p.GetType() == cls && p.bInCurrentGameState && (!p.bHidden || w.FrameCount < 8) &&
                        p.Health > 0 && !(p.Controller is KWCutController))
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
                if (hero.Tag == GuestTag || w.FrameCount > 0 || !w.AllActors<CutFactory>().Any())
                    PlaceHero(w, hero, lead, slot, placed.Where(p => p == lead || HumanController(p) != null).ToArray());
                return hero;
            }
            return null;
        }

        internal static PlayerController HumanController(HPHeroPawn hero)
        {
            var controller = hero.Controller is KWCutController cut ? cut.PendingController : hero.Controller;
            return controller is PlayerController player && player.PlayerIndex >= 0 && !player.bDeleteMe ? player : null;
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
            w.PlaceBeside(hero, lead, slot, placed);
            hero.StopMovement();
            hero.SetRotation(lead.Rotation);
            if (hero.Physics == EPhysics.PHYS_None) hero.SetPhysics(EPhysics.PHYS_Falling);
        }

        /// <summary>Wires the HP3 co-op rules into a host (<see cref="SimHost.Ue2CoopHero"/>).</summary>
        public static SimHost Attach(SimHost host)
        {
            host.Ue2CoopHero = HeroFor;
            return host;
        }
    }
}
