using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellTrigger (work/hp1/src/HPBase/spellTrigger.uc): a trigger only spells of one kind trip
    /// (spellName from eVulnerableToSpell at BeginPlay) — the Alohomora locks and Wingardium doors of Lev_Tut3 (M4.1).
    /// While not bInitiallyActive the first touching actor that is not a spell of its kind (or not a spell at all)
    /// activates it without firing. bTriggerOnceOnly also clears bProjTarget so Harry no longer aims at it.
    /// </summary>
    public partial class spellTrigger
    {
        /// <summary>HPBase.spellTrigger.BeginPlay: spellName = SelectSpell(eVulnerableToSpell), then Super.</summary>
        public override void Global_BeginPlay()
        {
            spellName = SelectSpell(eVulnerableToSpell);
            base.Global_BeginPlay();
        }

        /// <summary>
        /// HPBase.spellTrigger.SelectSpell: the spell class name per ESpellType (the original's placeholders map
        /// several types to spellAloho); an unlisted value returns None.
        /// </summary>
        public virtual Name SelectSpell(ESpellType Spell)
        {
            switch (Spell)
            {
                case ESpellType.SPELL_None: return "spellnone";
                case ESpellType.SPELL_Alohomora: return "spellAloho";
                case ESpellType.SPELL_Incendio: return "spellIncendio";
                case ESpellType.SPELL_LocomotorWibbly: return "spellAloho";
                case ESpellType.SPELL_Lumos: return "spelllumas";
                case ESpellType.SPELL_Nox: return "spellAloho";
                case ESpellType.SPELL_PetrificusTotalus: return "spellAloho";
                case ESpellType.SPELL_WingardiumLeviosa: return "spellLev";
                case ESpellType.SPELL_WingSustain: return "spellPostLev";
                case ESpellType.SPELL_Verdimillious: return "spellVerd";
                case ESpellType.SPELL_Vermillious: return "spellAloho";
                case ESpellType.SPELL_Flintifores: return "spellFlint";
                case ESpellType.SPELL_Reparo: return "spellRepairo";
                case ESpellType.SPELL_MucorAdNauseum: return "spellAloho";
                case ESpellType.SPELL_Flipendo: return "spellFlip";
                case ESpellType.SPELL_Ectomatic: return "spellEcto";
                case ESpellType.SPELL_Avifores: return "spellAvif";
                case ESpellType.SPELL_FireCracker: return "spellFireCracker";
            }
            return Name.None;
        }

        /// <summary>
        /// HPBase.spellTrigger.IsRelevant: inactive → never relevant, but a touch by a non-spell or a spell of another
        /// kind activates it; active → only spells of its kind (IsA(spellName)).
        /// </summary>
        public override bool IsRelevant(Actor Other)
        {
            if (!bInitiallyActive)
            {
                if (!(Other is baseSpell))
                {
                    bInitiallyActive = true;
                    return false;
                }
                if (Other.IsA(spellName)) return false;
                bInitiallyActive = true;
                return false;
            }
            if (!(Other is baseSpell)) return false;
            return Other.IsA(spellName);
        }

        /// <summary>
        /// HPBase.spellTrigger.Touch: a relevant touch of a once-only trigger turns its collision and bProjTarget off,
        /// then Engine.Trigger.Touch (which asks IsRelevant again, as in the original).
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (IsRelevant(Other))
            {
                if (bTriggerOnceOnly)
                {
                    SetCollision(false, bBlockActors, bBlockPlayers);
                    bProjTarget = false;
                }
            }
            base.Global_Touch(Other);
        }

        /// <summary>HPBase.spellTrigger state OtherTriggerToggles.</summary>
        public new partial class OtherTriggerToggles
        {
            /// <summary>
            /// HPBase.spellTrigger.OtherTriggerToggles.Trigger: Super (Engine.Trigger.OtherTriggerToggles.Trigger:
            /// toggle bInitiallyActive, re-check touchers when on), then toggle bProjTarget.
            /// </summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (spellTrigger)a;
                self.bInitiallyActive = !self.bInitiallyActive;
                if (self.bInitiallyActive) self.CheckTouchList();
                self.bProjTarget = !self.bProjTarget;
            }
        }

        /// <summary>HPBase.spellTrigger state OtherTriggerTurnsOn.</summary>
        public new partial class OtherTriggerTurnsOn
        {
            /// <summary>
            /// HPBase.spellTrigger.OtherTriggerTurnsOn.Trigger: Super (Engine.Trigger.OtherTriggerTurnsOn.Trigger: active,
            /// re-check touchers if it was not), then a spell target.
            /// </summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (spellTrigger)a;
                bool bWasActive = self.bInitiallyActive;
                self.bInitiallyActive = true;
                if (!bWasActive) self.CheckTouchList();
                self.bProjTarget = true;
            }
        }

        /// <summary>HPBase.spellTrigger state OtherTriggerTurnsOff.</summary>
        public new partial class OtherTriggerTurnsOff
        {
            /// <summary>
            /// HPBase.spellTrigger.OtherTriggerTurnsOff.Trigger: Super (Engine.Trigger.OtherTriggerTurnsOff.Trigger:
            /// inactive), then no longer a spell target.
            /// </summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (spellTrigger)a;
                self.bInitiallyActive = false;
                self.bProjTarget = false;
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.StarsTrigger (work/hp1/src/HPBase/StarsTrigger.uc): the end of a challenge. The first touch
    /// (after Engine.Trigger.Touch) by a player compares his stars with winnerStarCount/avgStarCount, fires the
    /// winner/average/loser event, resets the stars and gives 20/10/5 house points.
    /// </summary>
    public partial class StarsTrigger
    {
        /// <summary>HPBase.StarsTrigger.Touch.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (alreadytriggered) return;
            alreadytriggered = true;
            if (Other is Pawn p && p.bIsPlayer)
            {
                var h = Other as baseHarry;
                if (h == null) return; // accessed none in the original: the comparisons read 0 ≥ count, see below
                if (h.numStars >= winnerStarCount)
                {
                    h.numStars = 0;
                    TriggerEvent(winnerTrigger, this, p);
                    h.AddHousePoints(20);
                    return;
                }
                if (h.numStars >= avgStarCount)
                {
                    h.numStars = 0;
                    h.ClientMessage("called avgTrigger " + avgTrigger.Text);
                    TriggerEvent(avgTrigger, this, p);
                    h.AddHousePoints(10);
                    return;
                }
                h.numStars = 0;
                TriggerEvent(loserTrigger, this, p);
                h.AddHousePoints(5);
            }
        }
    }
}
