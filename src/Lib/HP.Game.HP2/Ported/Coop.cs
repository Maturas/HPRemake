using HP.Sim;
using HP.Sim.Engine;

// Co-op for HP2 (H2.2; owner decisions in docs/milestones/H2.md, rules in docs/specs/coop-rules.md — the HP1 rules reused
// through the same HP.Sim hooks). Players 2/3 are hgame.harry pawns (Harry's properties; the presentation draws Ron's and
// Hermione's meshes, as in HP1). Everything here is labelled: HP2 has one player; with one player nothing changes.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// Co-op cut-scene flag (World.CoopSync): player 1's HPHud is in cut-scene mode — HP2's single source of truth, set
        /// by a CutScript capture of Harry (harry.CutCommand Capture → HPHud.StartCutScene while bIsCaptured) and by
        /// DisablePlayerInput, cleared on release.
        /// </summary>
        // Not the original (co-op, owner 2026-11-12): read for players 2/3; single player never asks.
        public override bool CoopCutSceneRunning() => Hud != null && Hud.bCutSceneMode;

        /// <summary>Co-op: a hidden partner stands idle (stateCutIdle ignores movement); released, it walks again.</summary>
        // Not the original (co-op, owner 2026-11-12): players 2/3 frozen during player 1's cut scene.
        public override void OnCoopCutScene(bool hidden)
        {
            // O2 round 2 (found on Adv12Chamber with three players): a partner hidden in mid-air kept falling with its
            // collision off (velocity zeroed, gravity still on) — into the chamber's pit, where it died and the partner's
            // death reloaded the level for the party. A hidden partner hangs still; released, it falls onto the spot
            // beside player 1 (the release places it there first).
            if (hidden && Physics == EPhysics.PHYS_Falling) SetPhysics(EPhysics.PHYS_None);
            else if (!hidden && Physics == EPhysics.PHYS_None) SetPhysics(EPhysics.PHYS_Falling);
            GotoState(hidden ? "stateCutIdle" : "PlayerWalking");
            // Not the original (experimental PvP, L62 FB1119): player 2 stays visible as the opponent in the arena intro.
            if (hidden && PlayerIndex == 1 && PvpDuel.Find(XLevel)?.HoldsRon == true) bHidden = false;
            if (!hidden && Cam != null && Cam.PlayerHarry == this)
            {
                Cam.InitTarget(this);
                Cam.InitPositionAndRotation(true);
            }
        }

        public override void OnSoloSpectate(bool spectating) => OnCoopCutScene(spectating);

        /// <summary>Co-op: a partner never stays in stateCutIdle once no cut scene runs.</summary>
        // Not the original (co-op, owner 2026-11-12).
        public override void CoopEnsureReleased()
        {
            // Not the original (experimental PvP, L62 FB1119): player 2 stands as the opponent through the arena intro and bows.
            if (PlayerIndex == 1 && PvpDuel.Find(XLevel)?.HoldsRon == true) return;
            if (IsInState("stateCutIdle")) GotoState("PlayerWalking");
        }

        /// <summary>
        /// The BaseCam a Harry takes (PostBeginPlay / PlayerWalking.BeginState: the first camera). Not the original (co-op):
        /// players 2/3 have their own camera (<see cref="OnPlayerPossessed"/>) and keep it.
        /// </summary>
        public BaseCam CameraFor()
        {
            BaseCam first = null;
            foreach (var c in AllActors<BaseCam>())
            {
                if (PlayerIndex < 1) return c;
                if (first == null) first = c;
                if (c.PlayerHarry == this) return c;
            }
            return first;
        }

        /// <summary>Co-op partners are harry pawns too (Harry's properties; Ron's/Hermione's meshes are presentation).</summary>
        // Not the original (co-op, owner 2026-11-12).
        public override System.Type CoopPlayerClass => GetType();

        /// <summary>
        /// Co-op (not the original): a spawned partner gets its own BaseCam following it (the camera's PlayerHarry = this
        /// Harry; its start-up state attaches the target to it) and views through it.
        /// </summary>
        public override void OnPlayerPossessed(int slot, bool coopSpawned) => Possessed(slot, coopSpawned);

        /// <summary>
        /// A level change asked for while the level is being entered (H2.13 hp2story2, Ch6WizardCard from Grandstaircase_hub:
        /// SmartStart2 lies inside TriggerChangeLevel0, so TravelPostAccept's SetLocation touches it → harry.LoadLevel →
        /// HPConsole.ChangeLevel → Level.ServerTravel). HP2 UGameEngine::Tick (Engine.dll!0x103a9910) browses to NextURL
        /// synchronously (LoadMap, SpawnPlayActor, TravelPostAccept) and then sets the — now new — GLevel's
        /// LevelInfo.NextURL to "": a travel asked for during the load is dropped. Before that, GameInfo.ProcessServerTravel had
        /// run harry.PreClientTravel (PreviousLevelName = this level), so the player's second TravelPostAccept (the original runs
        /// it twice per map, Game.log "***Found SmartStart" ×2) finds this level's own SmartStart (Ch6: SmartStart0). Checked
        /// with the reference launcher (work\hp2story2\ch6_170.txt, GState170, and golden hub_cardlock, GState020): Harry stays
        /// in Ch6WizardCard at SmartStart0's spot (FindSpot: -1288.6, 2562.4, 776.6), yaw -48. Not the original (labelled,
        /// **uncertain**): the second TravelPostAccept is run here only when such a travel was asked (the others are idempotent
        /// for the player and not yet checked against every golden).
        /// </summary>
        void DropArrivalTravel()
        {
            if (Level == null || string.IsNullOrEmpty(Level.NextURL)) return;
            // the original ran it inside the SetLocation, before the SmartStart's SaveGame queued the save
            bool queued = bQueuedToSaveGame;
            bQueuedToSaveGame = false;
            PreClientTravel();
            bQueuedToSaveGame = queued;
            TravelPostAccept();
            Level.NextURL = "";
        }

        void Possessed(int slot, bool coopSpawned)
        {
            base.OnPlayerPossessed(slot, coopSpawned);
            // Engine: ULevel::SpawnPlayActor calls the possessed player's TravelPostAccept (every player, every map).
            TravelPostAccept();
            if (slot < 1) { DropArrivalTravel(); return; }
            // A guest joining after a lesson starts with the party's learned spells.
            if (XLevel.PlayerOne() is harry lead)
            {
                for (int i = 0; i < SpellBook.Length; i++) SpellBook[i] ??= lead.SpellBook[i];
                bNoSpellBookCheck = lead.bNoSpellBookCheck;
                bIsGoyle = lead.bIsGoyle;
                SetNewMesh();
            }
            // Not the original (co-op, owner feedback L55 2026-11-14: a partner could not cast): the partner's spell cursor
            // aims from this Harry and his camera. SpellCursor.PreBeginPlay runs inside harry.PreBeginPlay, before the
            // possession sets PlayerIndex, so it had taken player 1's Harry (his camera line: never a target for the partner).
            if (SpellCursor != null) SpellCursor.PlayerHarry = this;
            // Not the original (co-op, owner 2026-11-12): one camera per player.
            var cam = Spawn<BaseCam>();
            if (cam == null) return;
            cam.PlayerHarry = this;
            Cam = cam;
            ViewTarget = cam;
        }
    }

    public partial class harry
    {
        static readonly Name SoloDuel = new Name("Duel");

        /// <summary>
        /// Co-op (O2): the duel is player 1's (owner HD1, 2026-11-12: partners spectate, as in lessons). Called by
        /// TurnOnDuelingMode / TurnOffDuelingMode; with one player BeginSoloSection has no pawn to hide.
        /// </summary>
        // Not the original (co-op, owner HD1 2026-11-12): partners spectate player 1's duel and stand beside him after it.
        public void CoopDuelMode(bool on)
        {
            if (PlayerIndex != 0 || XLevel == null) return;
            if (on) XLevel.BeginSoloSection(SoloDuel);
            else XLevel.EndSoloSection(SoloDuel);
        }

        /// <summary>
        /// Co-op (O2): the status manager that holds the party's shared collectibles — player 1's (the HUD counters guests
        /// read, the pick-ups every Harry credits). A partner's own manager keeps only his health.
        /// </summary>
        // Not the original (co-op, owner 2026-11-12 "collectibles shared"): single player returns his own manager.
        public StatusManager CoopPartyStatus =>
            PlayerIndex >= 1 && XLevel?.PlayerOne() is harry lead && lead != this && lead.managerStatus != null ? lead.managerStatus : managerStatus;
    }

    /// <summary>
    /// Co-op boss targeting (O2 round 3; owner AD1: bosses are co-op, so partners are fair targets). Not the original: HP2
    /// has one player and every boss reads "the player" (HPawn.PlayerHarry, player 1's Harry). Rule (deterministic, no
    /// random draws): a boss attacks the party member who last provoked it — the last player whose spell or sword hit it
    /// (<see cref="CoopProvokedBy"/>, from baseSpell.ProcessTouch) — while that player is an active party member (not
    /// hidden by a cut scene, not spectating, alive, colliding); otherwise player 1, as the original. Player 1's own hit
    /// gives the attention back to him. Single player: <see cref="CoopVictim"/> is never set, <see cref="Victim"/> is
    /// PlayerHarry. The encounter itself (StartBossEncounter / StopBossEncounter, the boss camera, the defeat and victory
    /// events, the HUD) stays player 1's; only the attacks' aim, reach and damage follow <see cref="Victim"/>.
    /// </summary>
    public partial class baseBoss
    {
        /// <summary>Co-op: the partner (PlayerIndex ≥ 1) who last provoked the boss; null = player 1 (snapshotted).</summary>
        public harry CoopVictim;

        /// <summary>The Harry the boss attacks: <see cref="CoopVictim"/> while he is an active party member, else player 1's.</summary>
        public harry Victim =>
            CoopVictim != null && !CoopVictim.bDeleteMe && CoopVictim.PlayerIndex >= 1 && World.IsActivePartyMember(CoopVictim) ? CoopVictim : PlayerHarry;

        /// <summary>Co-op: a player's spell (or sword) hit the boss — he draws its attacks; player 1's hit takes them back.</summary>
        public void CoopProvokedBy(Actor caster)
        {
            if (caster is baseWand w) caster = w.Owner;
            if (!(caster is harry h) || h.PlayerIndex < 0) return;
            CoopVictim = h.PlayerIndex >= 1 ? h : null;
        }

        /// <summary>
        /// The party Harrys a boss's area attack can reach: player 1's first (the original's PlayerHarry), then every active
        /// partner by slot. Single player: PlayerHarry only.
        /// </summary>
        public System.Collections.Generic.IEnumerable<harry> CoopParty()
        {
            if (PlayerHarry != null) yield return PlayerHarry;
            foreach (var h in AllActors<harry>())
                if (h != PlayerHarry && h.PlayerIndex >= 1 && World.IsActivePartyMember(h)) yield return h;
        }
    }

    /// <summary>
    /// Co-op creature targeting (O2 round 3b, coop-rules.md §9; owner AD1: creatures are fought by the party). Not the
    /// original: HP2's creatures read "the player" (HPawn.PlayerHarry, player 1's Harry). A creature class that opts in
    /// (<see cref="CoopHuntsNearestHarry"/>) has its PlayerHarry set, before each of its ticks, to the nearest active
    /// party Harry (3D distance; ties to the lower slot, player 1 first) — so its hunting, aim and damage follow that
    /// Harry. Touch damage goes to the Harry touched (<see cref="CoopIsPartyHarry"/>). Deterministic (no random draws).
    /// With fewer than two active party members nothing is written (single player: the original's PlayerHarry, also when
    /// it was None); a partner left as the target when the party shrinks is replaced by player 1's Harry.
    /// </summary>
    public partial class HPawn
    {
        /// <summary>True for the creature classes that hunt the nearest party Harry (overridden per class).</summary>
        public virtual bool CoopHuntsNearestHarry => false;

        public override bool TickActor(float DeltaSeconds, ELevelTick TickType)
        {
            if (CoopHuntsNearestHarry && !bDeleteMe && XLevel != null) CoopRetarget();
            return base.TickActor(DeltaSeconds, TickType);
        }

        /// <summary>Sets PlayerHarry to the nearest active party Harry (co-op only, see the class comment).</summary>
        public void CoopRetarget()
        {
            var lead = Level?.PlayerHarryActor as harry;
            harry best = null;
            float bestD = float.MaxValue;
            int n = 0;
            foreach (var h in CoopPartyThisTick(XLevel))
            {
                n++;
                float d = (h.Location - Location).Size();
                if (d < bestD) { bestD = d; best = h; }
            }
            if (n < 2)
            {
                if (PlayerHarry != null && PlayerHarry.PlayerIndex >= 1 && lead != null) PlayerHarry = lead;
                return;
            }
            if (best != null) PlayerHarry = best;
        }

        sealed class PartyCache
        {
            // PERF round 3: the tick key as plain fields (before: a boxed tuple per call, every creature every tick).
            public bool Valid, Ticked; public float Time; public int Count;
            public readonly System.Collections.Generic.List<harry> List = new System.Collections.Generic.List<harry>();
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, PartyCache> _party = new System.Runtime.CompilerServices.ConditionalWeakTable<World, PartyCache>();

        /// <summary>
        /// The active party Harrys by slot (player 1's always, partners when active), computed once per world tick (the
        /// creatures of a level all ask; not snapshotted: derived state only).
        /// </summary>
        static System.Collections.Generic.List<harry> CoopPartyThisTick(World w)
        {
            var c = _party.GetOrCreateValue(w);
            bool ticked = w.Ticked; float time = w.Level?.TimeSeconds ?? 0f; int count = w.Actors.Count;
            if (c.Valid && c.Ticked == ticked && c.Time.Equals(time) && c.Count == count) return c.List;
            c.Valid = true; c.Ticked = ticked; c.Time = time; c.Count = count;
            c.List.Clear();
            var bySlot = new harry[4];
            var actors = w.Actors;
            for (int i = 0; i < actors.Count; i++)   // PERF round 3: index loop (IL2CPP enumerator write barrier)
                if (actors[i] is harry h && !h.bDeleteMe && h.PlayerIndex >= 0 && h.PlayerIndex < 4 && bySlot[h.PlayerIndex] == null) bySlot[h.PlayerIndex] = h;
            for (int s = 0; s < 4; s++)
                if (bySlot[s] != null && (s == 0 || World.IsActivePartyMember(bySlot[s]))) c.List.Add(bySlot[s]);
            return c.List;
        }

        /// <summary>Co-op: the Harrys an area effect reaches — PlayerHarry first (the original's only one), then every other
        /// active party Harry by slot. Single player: PlayerHarry only.</summary>
        public System.Collections.Generic.IEnumerable<harry> CoopPartyHarrys()
        {
            if (PlayerHarry != null) yield return PlayerHarry;
            for (int s = 0; s < 4; s++)
                foreach (var h in AllActors<harry>())
                    if (h.PlayerIndex == s && h != PlayerHarry && (s == 0 || World.IsActivePartyMember(h))) { yield return h; break; }
        }

        /// <summary>Co-op: <paramref name="other"/> is player 1's Harry (the original's test) or an active partner's.</summary>
        public bool CoopIsPartyHarry(Actor other) =>
            other != null && (other == PlayerHarry || other == Level?.PlayerHarryActor
                || (other is harry h && h.PlayerIndex >= 1 && World.IsActivePartyMember(h)));
    }

    public partial class GNOME { public override bool CoopHuntsNearestHarry => true; }
    public partial class Spider { public override bool CoopHuntsNearestHarry => true; }
    public partial class SpiderAttendent { public override bool CoopHuntsNearestHarry => false; }   // Aragog's victim (Prey)
    public partial class firecrab { public override bool CoopHuntsNearestHarry => true; }
    public partial class CornishPixie { public override bool CoopHuntsNearestHarry => true; }
    public partial class Doxie1 { public override bool CoopHuntsNearestHarry => true; }
    public partial class Horklumps { public override bool CoopHuntsNearestHarry => true; }
    public partial class Imp { public override bool CoopHuntsNearestHarry => true; }
    public partial class Bowtruckle { public override bool CoopHuntsNearestHarry => true; }
    public partial class SpikyPlant { public override bool CoopHuntsNearestHarry => true; }
    public partial class Tentacula { public override bool CoopHuntsNearestHarry => true; }
    public partial class TentaculaLimb { public override bool CoopHuntsNearestHarry => true; }
    public partial class WhompingWillow { public override bool CoopHuntsNearestHarry => true; }
    public partial class WillowRoot { public override bool CoopHuntsNearestHarry => true; }
    public partial class orangesnail
    {
        public override bool CoopHuntsNearestHarry => true;
        /// <summary>Co-op (O2 round 3b): the Harry its body or trail just touched (DoSnailDamage hurts him), else PlayerHarry.</summary>
        public harry CoopStruck;
    }

    public partial class HProp
    {
        /// <summary>Co-op (O2 round 3): the Harry whose touch picked this prop up (snapshotted); null when no touch did.</summary>
        public harry CoopPicker;

        /// <summary>
        /// Co-op (O2 round 3, coop-rules.md "party counters"): collectibles are the party's and credit player 1's manager
        /// (the HUD counters every player sees); health is each Harry's own, so a health pickup (the chocolate frog,
        /// StatusGroupHealth) touched by a partner heals that partner. Null: the original's PlayerHarry. Not the original
        /// (HP2 has one player); with one player the picker is always PlayerHarry.
        /// </summary>
        public harry CoopOwnHealthTaker() =>
            classStatusGroup == typeof(StatusGroupHealth) && CoopPicker != null && !CoopPicker.bDeleteMe && CoopPicker.PlayerIndex >= 1
                ? CoopPicker : null;
    }

    public partial class BroomHarry
    {
        /// <summary>The player-1-only section of a broom map (Quidditch_Intro's lesson, the Quidditch matches).</summary>
        public static readonly Name SoloBroom = new Name("Broom");

        /// <summary>
        /// Co-op (O2 round 2): the broom maps are player 1's (owner AD1, docs/specs/coop-rules.md — Quidditch and broom
        /// levels are played by player 1, partners spectate, as in HP1's BroomHarry). Player 1's possession starts the
        /// section; partners possessed on the map (BroomHarry pawns too: CoopPlayerClass) start as spectators. The section
        /// lasts until the level changes (HP2's broom maps end with a travel).
        /// </summary>
        // Not the original (co-op, owner AD1): with one player BeginSoloSection has no pawn to hide.
        public override void OnPlayerPossessed(int slot, bool coopSpawned)
        {
            base.OnPlayerPossessed(slot, coopSpawned);
            if (slot == 0 && !coopSpawned && XLevel != null) XLevel.BeginSoloSection(SoloBroom);
        }
    }

    public partial class CauldronMixing
    {
        /// <summary>Co-op (O2): only player 1 mixes (owner HD2: potion mixing is player 1's); a partner's bump does nothing.</summary>
        // Not the original (co-op, owner HD2 2026-11-12): the mixing is player 1's — his Harry stirs, the party's ingredients go in.
        public static bool CoopIgnoresBump(Actor other) => other is harry h && h.PlayerIndex >= 1;
    }

    public partial class SpellLessonTrigger
    {
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.SoloSection;
    }

    public partial class CutScene
    {
        /// <summary>A cut scene that this touch (bBumpStarts) or trigger (bTriggerStarts) would start.</summary>
        // Not the original (co-op, owner 2026-11-12): cut-scene starts wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) =>
            !bPlaying && bInCurrentGameState && !(bPlayOnce && nPlayedCount > 0) && (touched ? bBumpStarts : bTriggerStarts)
                ? CoopPartyKind.CutScene : CoopPartyKind.None;
    }

    public partial class TriggerChangeLevel
    {
        /// <summary>A level change (touched or triggered).</summary>
        // Not the original (co-op, owner 2026-11-12): level exits wait for the whole party.
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.LevelChange;
    }
}

