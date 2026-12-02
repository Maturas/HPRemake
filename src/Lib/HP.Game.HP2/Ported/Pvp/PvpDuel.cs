using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.11 (agent hp2pvp, owner objective 2026-11-18) — EXPERIMENTAL, NOT THE ORIGINAL: 1v1 player-versus-player wizard
// duels. HP2 has one player and duels only against the hgame.Duellist AI (H2.9 port, Duel.cs). Here player 1 is Harry and
// player 2 (a co-op harry pawn, drawn as Ron by the presentation as in co-op) takes the Duellist's side of the arena: he
// stands on the duellist's spot and duels with Harry's own duel controls (keys 1-3 / cycle, aim-release to cast, the
// Expelliarmus shield and its rebound). The arena's AI duellist plays the level-load intro scene and is removed when the
// duel starts. Everything here is labelled; with PvP off (no PvpDuelDirector in the world) nothing changes.
//
// Rules (decided by the agent, owner to review; docs/milestones/H2.11.md §2):
//  • spells, charge, shield/rebound, react animations, hit timers: harry's ported duel code (Duel.cs, Spells.cs), unchanged;
//  • damage: both players take damage by the original's rule for the human player — hgame.Duellist.DeltaHealth(HarryHealth
//    = true): a quarter of the health maximum (Mimblewimble: a fifth of that) × the charge (at least 1), at most half the
//    maximum, 0 for an uncharged spell; Mimblewimble hurts on a coin flip; × (Difficulty + 1) above easy (player 1's
//    difficulty for both). Alternative not taken: the duellist-side formula for player 2 (tuned against the AI's
//    Intellect; at Intellect 0.5 it equals this one except for the minimum charge of 1).
//  • tongue-tied time after Mimblewimble: 2 + 2 × the arena duellist's Intellect (harry.HandleSpellDuelMimblewimble with
//    the arena's opponent), the same for both players — the harder arenas tie tongues longer;
//  • health: both start full (TurnOnDuelingMode: the potential count); the first at 0 loses; the duel's end restores the
//    health each had before (TurnOffDuelingMode). No ranks, beans or won/lost cut scenes (those belong to the story duel
//    club); the comments of the AI duellist (Duelset.int) are not said.

namespace HP.Game.HP2.hgame
{
    /// <summary>PvP duel set-up and rules (experimental, not the original; see the file header).</summary>
    public static class PvpDuel
    {
        /// <summary>The original duel arenas: the duel club's Duel01–Duel10. The story duel's Arena (Draco) is not offered
        /// (owner feedback L61, FB1119: its long intro scene glitches in PvP).</summary>
        public static readonly string[] Arenas = { "Duel01", "Duel02", "Duel03", "Duel04", "Duel05", "Duel06", "Duel07", "Duel08", "Duel09", "Duel10" };

        /// <summary>A readable name of an arena (menus).</summary>
        public static string ArenaTitle(string map) => map != null && map.StartsWith("Duel", StringComparison.OrdinalIgnoreCase)
            ? "Duelling club " + map.Substring(4) : string.Equals(map, "Arena", StringComparison.OrdinalIgnoreCase) ? "Duelling club stage (Draco)" : map;

        public static bool IsArena(string map) => Array.Exists(Arenas, a => string.Equals(a, map, StringComparison.OrdinalIgnoreCase));

        /// <summary>Turns PvP on in a freshly loaded arena (before the first tick): spawns the director. Idempotent.</summary>
        public static PvpDuelDirector Enable(World w)
        {
            var d = Find(w);
            if (d != null) return d;
            d = w.SpawnActor(typeof(PvpDuelDirector), null, Name.None, Vector.Zero, Rotator.Zero, null) as PvpDuelDirector;
            d?.HideDuellist();   // L62: never drawn, not even in the first frame
            return d;
        }

        /// <summary>The world's PvP director, or null (PvP off).</summary>
        public static PvpDuelDirector Find(World w)
        {
            if (w == null) return null;
            foreach (var a in w.Actors) if (a is PvpDuelDirector d && !d.bDeleteMe) return d;
            return null;
        }

        /// <summary>The player pawn of <paramref name="slot"/> (a harry), or null.</summary>
        public static harry PlayerOf(World w, int slot)
        {
            foreach (var a in w.Actors) if (a is harry h && !h.bDeleteMe && h.PlayerIndex == slot) return h;
            return null;
        }

        /// <summary>The damage <paramref name="victim"/> takes (see the file header): Duellist.DuelDamage on the Harry side.</summary>
        public static int Damage(harry victim, int SpellType, float SpellCharge)
        {
            int nMax = victim.managerStatus?.GetHealthPotentialCount() ?? 0;
            int iDamage = Duellist.DuelDamage(true, SpellType, SpellCharge, nMax, 0f);
            int difficulty = (PlayerOf(victim.XLevel, 0) ?? victim).Difficulty;
            if (difficulty > 0) iDamage *= difficulty + 1;
            return iDamage;
        }

        /// <summary>The tongue-tied time after a Mimblewimble hit (2 + 2 × the arena duellist's Intellect).</summary>
        public static float TongueTiedTime(harry victim) => 2.0f + 2f * (Find(victim.XLevel)?.ArenaIntellect ?? 0f);
    }

    /// <summary>
    /// The PvP duel's referee (experimental, not the original): waits for the arena's DuelTrigger (the level-load scene),
    /// for both players and the end of any cut scene; then removes the AI duellist, puts player 2 on its spot facing
    /// Harry and turns both players' duel mode on against each other; ends the duel when one is out of health (the
    /// other wins), and turns duel mode off <see cref="EndDelay"/> later. Its state is simulation state (snapshotted).
    /// </summary>
    public class PvpDuelDirector : HP.Sim.Engine.Info
    {
        public enum EPhase : byte { WaitTrigger, WaitPlayers, Dueling, Over, Done }

        public const float EndDelay = 2.0f;

        public EPhase Phase;
        /// <summary>The arena's DuelTrigger fired (the intro scene asked for the duel).</summary>
        public bool bTriggered;
        /// <summary>The winner's player slot (0 Harry, 1 Ron) once the duel is over, else −1.</summary>
        public int Winner = -1;
        /// <summary>Health of each player at the end (results).</summary>
        public int HealthHarry, HealthRon;
        public int MaxHealth;
        /// <summary>Seconds of duelling (results) and since the end.</summary>
        public float TimeDueling, TimeOver;
        /// <summary>The arena duellist's Intellect (tongue-tied time) and spot (player 2's start).</summary>
        public float ArenaIntellect;
        public Vector DuellistSpot;
        public float DuellistHeight;
        /// <summary>L62 (FB1119): Ron's bow (the duellist's part of the intro) was started; seconds since.</summary>
        public bool bRonBowed;
        public float RonBowTime;
        /// <summary>L62: before the duel, player 2 is held on the duellist's spot (co-op must not release him to walk).</summary>
        public bool HoldsRon => Phase == EPhase.WaitTrigger || Phase == EPhase.WaitPlayers;
        /// <summary>Spells cast and hits taken per player (results).</summary>
        public int CastsHarry, CastsRon, HitsHarry, HitsRon, ReboundsHarry, ReboundsRon;

        /// <summary>Phase name (tests, status log).</summary>
        public string PhaseName => Phase.ToString();

        /// <summary>hgame.DuelTrigger.TriggerEvent in PvP: the duel may start (instead of the AI duel).</summary>
        public void OnDuelTrigger()
        {
            if (Phase == EPhase.WaitTrigger) { bTriggered = true; Phase = EPhase.WaitPlayers; }
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            var w = XLevel;
            var h0 = PvpDuel.PlayerOf(w, 0);
            var h1 = PvpDuel.PlayerOf(w, 1);
            switch (Phase)
            {
                case EPhase.WaitTrigger:
                    KeepDuellistQuiet();
                    HideDuellist();
                    if (h1 != null) KeepRonOnTheSpot(h1);
                    break;
                case EPhase.WaitPlayers:
                    KeepDuellistQuiet();
                    HideDuellist();
                    if (h1 != null) KeepRonOnTheSpot(h1);
                    if (h0 == null || h1 == null) break;
                    if (Level != null && Level.bCoopCutScene) break;
                    if (h0.myHUD is HPHud hud0 && hud0.bCutSceneMode) break;
                    if (!RonBows(h1, DeltaTime)) break;
                    StartDuel(h0, h1);
                    break;
                case EPhase.Dueling:
                    TimeDueling += DeltaTime;
                    // A player who left (online): the one remaining wins.
                    if (h0 == null || h1 == null) Finish(h0 ?? h1, h0 == null ? h1 : h0, true);
                    break;
                case EPhase.Over:
                    TimeOver += DeltaTime;
                    if (TimeOver >= EndDelay)
                    {
                        h0?.PvpTurnOffDuelingMode();
                        h1?.PvpTurnOffDuelingMode();
                        Phase = EPhase.Done;
                    }
                    break;
                case EPhase.Done:
                    TimeOver += DeltaTime;
                    break;
            }
        }

        /// <summary>While waiting, the AI duellist must not start an AI duel of its own (bGoToDuelMode maps).</summary>
        void KeepDuellistQuiet()
        {
            foreach (var a in XLevel.Actors)
                if (a is Duellist d && !d.bDeleteMe)
                {
                    if (ArenaIntellect == 0f) ArenaIntellect = Math.Clamp(d.Intellect, 0f, 1f);
                    DuellistSpot = d.Location;
                    DuellistHeight = d.CollisionHeight;
                    d.bGoToDuelMode = false;
                }
        }

        /// <summary>
        /// L62 (owner feedback FB1119; not the original, experimental PvP): the arena's AI duellist is never seen — it stays
        /// in the level (hidden, no collision) only so the intro scene's own commands (Capture/Animate/Release Duellist)
        /// run as written.
        /// </summary>
        public void HideDuellist()
        {
            foreach (var a in XLevel.Actors)
                if (a is Duellist d && !d.bDeleteMe)
                {
                    if (DuellistHeight == 0f) { DuellistSpot = d.Location; DuellistHeight = d.CollisionHeight; }
                    d.bHidden = true;
                    if (d.bCollideActors || d.bBlockActors || d.bBlockPlayers) d.SetCollision(false, false, false);
                    if (d.Weapon != null) d.Weapon.bHidden = true;
                }
        }

        /// <summary>The spot where Ron stands as the opponent: the duellist's feet.</summary>
        Vector RonSpot(harry h1)
        {
            var spot = DuellistSpot;
            spot.Z = DuellistSpot.Z - DuellistHeight + h1.CollisionHeight;
            return spot;
        }

        /// <summary>
        /// L62 (FB1119; not the original): before the duel Ron stands as the opponent from the start — on the duellist's
        /// spot, facing Harry, visible during the intro scene (co-op would hide a partner in a cut scene and then place
        /// him beside Harry).
        /// </summary>
        void KeepRonOnTheSpot(harry h1)
        {
            if (DuellistHeight == 0f) return;
            var spot = RonSpot(h1);
            float dx = h1.Location.X - spot.X, dy = h1.Location.Y - spot.Y;
            if (dx * dx + dy * dy > 4f || Math.Abs(h1.Location.Z - spot.Z) > 8f)
            {
                if (!h1.SetLocation(spot)) { var alt = spot; alt.Z += 8f; h1.SetLocation(alt); }
            }
            var r = new Rotator(0, 32768, 0);
            if ((h1.Rotation.Yaw & 0xffff) != 32768) { h1.SetRotation(r); h1.DesiredRotation = r; h1.ViewRotation = r; }
            h1.Velocity = default;
            h1.Acceleration = default;
            if (h1.bCoopCutHidden) h1.bHidden = false;   // shown in the intro, frozen (stateCutIdle)
            if (!h1.IsInState("stateCutIdle")) h1.GotoState("stateCutIdle");
        }

        /// <summary>
        /// L62 (FB1119; not the original): Ron plays the duellist's part of the intro — the bow (harry's 'Bow', as "Harry
        /// Animate Bow" in the scene) — once the scene has released Harry; true when the bow is over (at most 5 s).
        /// </summary>
        bool RonBows(harry h1, float DeltaTime)
        {
            var bow = new Name("Bow");
            if (!bRonBowed)
            {
                bRonBowed = true;
                RonBowTime = 0f;
                h1.PlayAnim(bow, 1.0f, 0.2f);
                return false;
            }
            RonBowTime += DeltaTime;
            if (RonBowTime < 5f && h1.AnimSequence == bow && h1.IsAnimating() && h1.AnimFrame < 0.98f) return false;
            if (h1.IsInState("stateCutIdle")) h1.GotoState("PlayerWalking");
            return true;
        }

        /// <summary>Removes the AI duellist (and its wand, channel and cursor), places Ron on its spot facing Harry, duel mode on.</summary>
        void StartDuel(harry h0, harry h1)
        {
            Duellist duellist = null;
            foreach (var a in XLevel.Actors) if (a is Duellist d && !d.bDeleteMe) { duellist = d; break; }
            if (duellist != null)
            {
                DuellistSpot = duellist.Location;
                DuellistHeight = duellist.CollisionHeight;
                ArenaIntellect = Math.Clamp(duellist.Intellect, 0f, 1f);
                var extra = new Actor[] { duellist.Weapon, duellist.DuellistAnimChannel, duellist.SpellCursor };
                duellist.SetCollision(false, false, false);
                duellist.bHidden = true;
                foreach (var x in extra) if (x != null && !x.bDeleteMe) XLevel.DestroyActor(x);
                XLevel.DestroyActor(duellist);
            }
            // Player 2 on the duellist's spot (its feet), facing −X (Harry faces +X: harry.TurnOnDuelingMode's yaw 0).
            var spot = DuellistSpot;
            spot.Z = DuellistSpot.Z - DuellistHeight + h1.CollisionHeight;
            if (!h1.SetLocation(spot))
            {
                var alt = spot;
                alt.Z += 8f;
                h1.SetLocation(alt);
            }
            h1.Velocity = default;
            h1.Acceleration = default;
            h0.PvpTurnOnDuelingMode(h1, 0);
            h1.PvpTurnOnDuelingMode(h0, 32768);
            MaxHealth = h0.managerStatus.GetHealthPotentialCount();
            HealthHarry = h0.managerStatus.GetHealthCount();
            HealthRon = h1.managerStatus.GetHealthCount();
            Phase = EPhase.Dueling;
        }

        /// <summary>The duel is over: <paramref name="winner"/> won; damage stops at once, duel mode ends <see cref="EndDelay"/> later.</summary>
        public void Finish(harry winner, harry loser, bool forfeit = false)
        {
            if (Phase != EPhase.Dueling) return;
            Winner = winner != null ? winner.PlayerIndex : -1;
            var h0 = PvpDuel.PlayerOf(XLevel, 0);
            var h1 = PvpDuel.PlayerOf(XLevel, 1);
            HealthHarry = h0?.managerStatus?.GetHealthCount() ?? 0;
            HealthRon = h1?.managerStatus?.GetHealthCount() ?? 0;
            foreach (var h in new[] { h0, h1 })
            {
                if (h == null) continue;
                h.bDuelIsOver = true;
                (h.Weapon as baseWand)?.StopChargingSpell();
            }
            TimeOver = 0f;
            Phase = EPhase.Over;
        }

        /// <summary>Counts for the results (called from harry's duel code).</summary>
        public void Count(harry h, bool cast, bool hit, bool rebound)
        {
            if (Phase != EPhase.Dueling || h == null) return;
            bool ron = h.PlayerIndex == 1;
            if (cast) { if (ron) CastsRon++; else CastsHarry++; }
            if (hit) { if (ron) HitsRon++; else HitsHarry++; }
            if (rebound) { if (ron) ReboundsRon++; else ReboundsHarry++; }
            var h0 = PvpDuel.PlayerOf(XLevel, 0);
            var h1 = PvpDuel.PlayerOf(XLevel, 1);
            HealthHarry = h0?.managerStatus?.GetHealthCount() ?? HealthHarry;
            HealthRon = h1?.managerStatus?.GetHealthCount() ?? HealthRon;
        }
    }

    public partial class harry
    {
        /// <summary>PvP (experimental, not the original): the other player in a PvP duel, else null.</summary>
        public harry PvpRival;

        /// <summary>
        /// hgame.harry.TurnOnDuelingMode for a PvP duel (not the original): the same settings — the duel camera (pitch
        /// −3500, FOV 50), the duel animation set, the invisible cursor, the glowing wand, full health, the HUD spell
        /// selector — facing <paramref name="yaw"/> (Harry 0, Ron 32768), against <paramref name="rival"/> instead of a
        /// Duellist; the selector registers with this player's own HUD (each player has a HUD in co-op).
        /// </summary>
        public virtual void PvpTurnOnDuelingMode(harry rival, int yaw)
        {
            bDuelIsOver = false;
            bInDuelingMode = true;
            DuelOpponent = null;
            PvpRival = rival;
            if (Cam != null)
            {
                Cam.SetCameraMode(BaseCam.ECamMode.CM_Dueling);
                Cam.SetYaw(yaw);
                Cam.SetPitch(-3500f);
                Cam.SetFOV(50f);
            }
            var R = Rotation;
            R.Yaw = yaw;
            SetRotation(R);
            DesiredRotation = R;
            ViewRotation = R;
            nHealthSave = managerStatus.GetHealthCount();
            managerStatus.SetHealthCount(managerStatus.GetHealthPotentialCount());
            HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_DUEL;
            if (SpellCursor != null) SpellCursor.bInvisibleCursor = true;
            Wand?.StartGlowingWand(DuelSpells[CurrentDuelSpell]);
            if (HudSpellSelector == null) HudSpellSelector = FancySpawn(typeof(SpellSelector)) as SpellSelector;
            if (HudSpellSelector != null)
            {
                HudSpellSelector.SetTimer(0f, false);
                Hud?.RegisterSpellSelector(HudSpellSelector);
                HudSpellSelector.SetSelection((SpellSelector.ESpellSelection)CurrentDuelSpell);
            }
        }

        /// <summary>hgame.harry.TurnOffDuelingMode for a PvP duel (not the original): standard camera, FOV 90, the saved
        /// health back, the main animation set, the visible cursor, the wand stops glowing, the selector goes.</summary>
        public virtual void PvpTurnOffDuelingMode()
        {
            if (!bInDuelingMode) return;
            bInDuelingMode = false;
            if (bIsAiming) StopAiming();
            Cam?.SetCameraMode(BaseCam.ECamMode.CM_Standard);
            Cam?.SetFOV(90f);
            managerStatus.SetHealthCount(nHealthSave);
            HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_MAIN;
            if (SpellCursor != null) SpellCursor.bInvisibleCursor = false;
            Wand?.StopGlowingWand();
            if (Hud != null && Hud.managerSpellSelector == HudSpellSelector) Hud.RegisterSpellSelector(null);
            if (HudSpellSelector != null)
            {
                // SpellSelector.Destroyed unregisters from player 1's HUD: keep player 1's own selector registered.
                var lead = PlayerIndex > 0 ? PvpDuel.PlayerOf(XLevel, 0) : null;
                var leadSel = lead?.Hud?.managerSpellSelector;
                HudSpellSelector.Destroy();
                if (lead?.Hud != null && leadSel != null && !leadSel.bDeleteMe) lead.Hud.RegisterSpellSelector(leadSel);
            }
            HudSpellSelector = null;
            PvpRival = null;
        }

        /// <summary>harry.CheckIfHarryLostDuel in a PvP duel: out of health → the rival wins (no comments, ranks or events).</summary>
        void PvpCheckLost()
        {
            if (managerStatus.GetHealthCount() <= 0 && !bDuelIsOver) PvpDuel.Find(XLevel)?.Finish(PvpRival, this);
        }
    }
}
