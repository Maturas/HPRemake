using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseWand (work/hp1/src/HPBase/baseWand.uc): Harry's wand (his only Weapon). It holds the
    /// learnt spells (spellList), selects the spell that fits the target (bAutoSelectSpell: target.eVulnerableToSpell →
    /// ChooseSpell) and fires it as a projectile (ProjectileFire with Harry's AdjustAim), playing the incantation.
    /// Bot/AI functions (Timer, Finish, RateSelf, AltFire's screen flash) are not used by HP1 Harry and stay stubs.
    /// </summary>
    public partial class baseWand
    {
        /// <summary>HPBase.baseWand.Tick: mana regenerates 5/s when bUseMana (off for Harry).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bUseMana)
            {
                curMana += DeltaTime * 5f;
                if (curMana > maxMana) curMana = maxMana;
            }
        }

        /// <summary>
        /// HPBase.baseWand.BecomeItem: Engine.Inventory.BecomeItem (carried: no collision, no physics, owner-only mesh
        /// settings) then visible again (bHidden = false).
        /// </summary>
        public override void BecomeItem()
        {
            // Engine.Inventory.BecomeItem
            RemoteRole = ENetRole.ROLE_SimulatedProxy;
            Mesh = PlayerViewMesh;
            DrawScale = PlayerViewScale;
            bOnlyOwnerSee = true;
            bHidden = true;
            bCarriedItem = true;
            // NetPriority = 1.4 (network priority: not modelled by HP.Sim)
            SetCollision(false, false, false);
            SetPhysics(EPhysics.PHYS_None);
            SetTimer(0.0f, false);
            AmbientGlow = 0;
            // baseWand
            bHidden = false;
        }

        /// <summary>
        /// Engine.Weapon.setHand: Hand 2 hides the weapon (no lateral offsets); Hand 0 centres it; otherwise the view
        /// offset's Y and the fire offset's Y are mirrored by Hand. The view offset is then ×100 (the network scale UE1
        /// keeps; CalcDrawOffset multiplies by 0.9/FOV). Harry's Handedness −1 puts the spell start 7.8 to the right
        /// and 31.75 up (Harry + (3.5, 7.8, 31.75) in his view axes = the original's start: knight@3645, tut1b_barrel@805).
        /// </summary>
        public override void SetHand(float Hand)
        {
            var d = (baseWand)MagicNatives.ClassDefault(GetType());
            if (Hand == 2f)
            {
                PlayerViewOffset.Y = 0f;
                FireOffset.Y = 0f;
                bHideWeapon = true;
                return;
            }
            bHideWeapon = false;
            if (Hand == 0f)
            {
                PlayerViewOffset.X = d.PlayerViewOffset.X * 0.88f;
                PlayerViewOffset.Y = -0.2f * d.PlayerViewOffset.Y;
                PlayerViewOffset.Z = d.PlayerViewOffset.Z * 1.12f;
            }
            else
            {
                PlayerViewOffset.X = d.PlayerViewOffset.X;
                PlayerViewOffset.Y = d.PlayerViewOffset.Y * Hand;
                PlayerViewOffset.Z = d.PlayerViewOffset.Z;
            }
            PlayerViewOffset = PlayerViewOffset * 100f;
            FireOffset.Y = d.FireOffset.Y * Hand;
        }

        /// <summary>Engine.Weapon.RaiseUp: BringUp.</summary>
        public override void RaiseUp(HP.Game.HP1.Engine.Weapon OldWeapon) => BringUp();

        /// <summary>
        /// Engine.Weapon.BringUp: a player's hand (setHand(Handedness)) and EndZoom; not up yet; PlaySelect.
        /// Not the original (not ported): the final GotoState('Active') and the cycle behind it (Active: FinishAnim →
        /// Finish → Idle; Idle's Timer every 0.5–5 s runs Pawn.PickTarget to set the cosmetic bPointing and draws FRand).
        /// The wand stays in its initial state; it changes only bPointing (cosmetic) and the RNG sequence, whose parity
        /// with the original is not attempted (docs/specs/hp1-harry-port.md §4).
        /// </summary>
        public override void BringUp()
        {
            if (Owner is PlayerPawn pp)
            {
                SetHand(pp.Handedness);
                // Engine.PlayerPawn.EndZoom
                pp.bZooming = false;
                pp.DesiredFOV = pp.DefaultFOV;
            }
            bWeaponUp = false;
            PlaySelect();
        }

        /// <summary>
        /// Engine.Weapon.PlaySelect: 'Select' once; the owner plays SelectSound (None for the wand: the original's call
        /// plays nothing, so no event).
        /// </summary>
        public override void PlaySelect()
        {
            PlayAnim("Select", 1.0f, 0.0f);
            if (!SelectSound.IsNone && Owner != null)
                Owner.PlaySound(SelectSound, SoundSlot.Misc, (Owner as Pawn)?.SoundDampening ?? 1f);
        }

        /// <summary>
        /// Engine.Weapon.GiveAmmo: nothing without an ammo class (the wand has none, AmmoName = None); the inventory
        /// ammo path is not modelled (HP.Sim has no inventory chain) and records an Unported call if ever reached.
        /// </summary>
        public override void GiveAmmo(Pawn Other)
        {
            if (AmmoName == null) return;
            HP.Game.HP1.Unported.Call("Engine.Weapon.GiveAmmo(ammo)");
        }

        /// <summary>HPBase.baseWand.addSpell: append (once) and make it current.</summary>
        public virtual void addSpell(Type spell)
        {
            for (int i = 0; i < 16; i++)
            {
                if (spellList[i] == spell) return;
                if (spellList[i] == null)
                {
                    spellList[i] = spell;
                    curSpell = spellList[i];
                    return;
                }
            }
        }

        /// <summary>HPBase.baseWand.BeginPlay: bUseNoSpell = true (the wand sparkle effect is commented out).</summary>
        public override void Global_BeginPlay() { bUseNoSpell = true; }

        /// <summary>HPBase.baseWand.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            if (wandEffect != null) wandEffect.Destroy();
            base.Global_Destroyed();
        }

        /// <summary>HPBase.baseWand.AllSpells (exec cheat).</summary>
        public virtual void AllSpells()
        {
            addSpell(typeof(spellAloho)); addSpell(typeof(spellAvif)); addSpell(typeof(spellFlint));
            addSpell(typeof(spellVerd)); addSpell(typeof(SPELLLEV)); addSpell(typeof(spellFlip));
        }

        /// <summary>HPBase.baseWand.SelectSpell.</summary>
        public virtual void SelectSpell(Type spell) { curSpell = spell; }

        /// <summary>HPBase.baseWand.ChooseSpell: spell class per ESpellType (several map to Alohomora placeholders).</summary>
        public virtual void ChooseSpell(ESpellType Spell)
        {
            switch (Spell)
            {
                case ESpellType.SPELL_None: if (bUseNoSpell) SelectSpell(typeof(spellnone)); break;
                case ESpellType.SPELL_Alohomora: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_Incendio: SelectSpell(typeof(spellIncendio)); break;
                case ESpellType.SPELL_LocomotorWibbly: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_Lumos: SelectSpell(typeof(spelllumas)); break;
                case ESpellType.SPELL_Nox: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_PetrificusTotalus: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_WingardiumLeviosa: SelectSpell(typeof(SPELLLEV)); break;
                case ESpellType.SPELL_WingSustain: SelectSpell(typeof(SPELLPostLEV)); break;
                case ESpellType.SPELL_Verdimillious: SelectSpell(typeof(spellVerd)); break;
                case ESpellType.SPELL_Vermillious: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_Flintifores: SelectSpell(typeof(spellFlint)); break;
                case ESpellType.SPELL_Reparo: SelectSpell(typeof(spellRepairo)); break;
                case ESpellType.SPELL_MucorAdNauseum: SelectSpell(typeof(spellAloho)); break;
                case ESpellType.SPELL_Flipendo: SelectSpell(typeof(spellFlip)); break;
                case ESpellType.SPELL_Ectomatic: SelectSpell(typeof(spellEcto)); break;
                case ESpellType.SPELL_Avifores: SelectSpell(typeof(spellAvif)); break;
                case ESpellType.SPELL_FireCracker: SelectSpell(typeof(spellFireCracker)); break;
            }
        }

        /// <summary>HPBase.baseWand.forcespell: fire curSpell at the target without the checks of CastSpell.</summary>
        public virtual void forcespell(Actor Target)
        {
            LastCastedSpell = (baseSpell)ProjectileFire(curSpell, AltProjectileSpeed, false);
            if (LastCastedSpell != null) LastCastedSpell.Target = Target;
        }

        /// <summary>
        /// HPBase.baseWand.CastSpell: auto-select the spell from the target's eVulnerableToSpell, pay mana, fire it at the
        /// target, play the incantation (the spell's PlayIncantateSound, see the language note in the body), and
        /// destroy a held copy (DestroyThisOnCast). Accessed-none cases of the original are no-ops.
        /// </summary>
        public virtual void CastSpell(Actor Target)
        {
            bPointing = true;
            if (bAutoSelectSpell && Target != null) ChooseSpell(Target.eVulnerableToSpell);
            if (curSpell == null) return;
            if (bUseMana)
            {
                float cost = ((baseSpell)MagicNatives.ClassDefault(curSpell)).manaCost;
                if (curMana >= cost) curMana -= cost;
                else return;
            }
            LastCastedSpell = (baseSpell)ProjectileFire(curSpell, AltProjectileSpeed, false);
            if (LastCastedSpell == null) return;
            LastCastedSpell.Target = Target;
            LastCastedSpell.OriginallyCastedBy = Owner as baseChar;
            var harry = Owner as baseHarry;
            // Not the original: the original takes the English branch (the spell's PlayIncantateSound, which draws Rand)
            // only for INT/ENG installs and otherwise plays the localized dialog line (no draw). The simulation must not
            // depend on the presentation language (handover §4.5), so the English branch is always taken; localized
            // incantations are a presentation mapping of the same events.
            if (harry != null) LastCastedSpell.PlayIncantateSound(harry.bInSneak);
            if (DestroyThisOnCast != null)
            {
                DestroyThisOnCast.Destroy();
                SelectSpell(null);
            }
        }

        /// <summary>HPBase.baseWand.GetSpellIcon: the current spell's icon.</summary>
        public virtual ObjRef GetSpellIcon() => curSpell != null ? ((baseSpell)MagicNatives.ClassDefault(curSpell)).spellIcon : ObjRef.None;

        /// <summary>HPBase.baseWand.PlayFiring: 'all' at half speed.</summary>
        public override void PlayFiring() => PlayAnim("all", 0.5f, 0.05f);

        /// <summary>HPBase.baseWand.PlayIdleAnim: nothing.</summary>
        public override void PlayIdleAnim() { }

        /// <summary>
        /// HPBase.baseWand.ProjectileFire: spawn ProjClass at Owner.Location + CalcDrawOffset + FireOffset (in the
        /// owner's view axes), aimed by the owner's AdjustAim (Harry: horizontal, pitched to the target). MakeNoise is AI
        /// only (not ported). spellEcto's AdjustToss path is not ported (no Ectomatic in Lev_Tut1).
        /// </summary>
        public virtual Projectile ProjectileFire(Type ProjClass, float ProjSpeed, bool bWarn)
        {
            var owner = Owner as Pawn;
            if (owner == null || ProjClass == null) return null;
            GetAxes(owner.ViewRotation, out var X, out var Y, out var Z);
            Vector Start = Owner.Location + CalcDrawOffset() + FireOffset.X * X + FireOffset.Y * Y + FireOffset.Z * Z;
            bSplashDamage = false;
            if (owner is Harry h) AdjustedAim = h.AdjustAim(ProjSpeed, Start, Int(AimError), true, bWarn);
            else if (owner is HP.Game.HP1.Tut3.tut3Peeves p3) AdjustedAim = p3.AdjustAim(ProjSpeed, Start, Int(AimError), true, bWarn);
            else if (owner is HP.Game.HP1.Tut1.tut1Peeves p1) AdjustedAim = p1.AdjustAim(ProjSpeed, Start, Int(AimError), true, bWarn);
            else if (owner is baseBoss boss) AdjustedAim = boss.AdjustAim(ProjSpeed, Start, Int(AimError), true, bWarn);
            else if (owner is HP.Game.HP1.Hog2.FireCrab crab) AdjustedAim = crab.AdjustAim(ProjSpeed, Start, Int(AimError), true, bWarn);
            else AdjustedAim = owner.ViewRotation; // Engine.Pawn.AdjustAim is AI aiming (not ported)
            bSplashDamage = true;
            return (Projectile)Spawn(ProjClass, null, default, Start, AdjustedAim);
        }

        /// <summary>
        /// Engine.Inventory.CalcDrawOffset: PlayerViewOffset scaled by 0.9/FOV and turned by the view, plus eye height
        /// and the damped walk bob (listen/dedicated server variants are not used).
        /// </summary>
        public Vector CalcDrawOffset()
        {
            var PawnOwner = (Pawn)Owner;
            Vector DrawOffset = Rot((0.9f / PawnOwner.FovAngle) * PlayerViewOffset, PawnOwner.ViewRotation);
            DrawOffset += PawnOwner.EyeHeight * new Vector(0f, 0f, 1f);
            Vector WeaponBob = BobDamping * PawnOwner.WalkBob;
            WeaponBob.Z = (0.45f + 0.55f * BobDamping) * PawnOwner.WalkBob.Z;
            DrawOffset += WeaponBob;
            return DrawOffset;
        }
    }
}
