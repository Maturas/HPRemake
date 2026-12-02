using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseProps (work/hp1/src/HPBase/baseProps.uc): the base of interactive props (knights, beans,
    /// cauldrons, frogs): spell reactions (TakeSpellEffect), bobbing, proximity messages, transform-on-trigger,
    /// attached particle systems. The Wingardium Leviosa levitation is in baseProps.Levitate.cs (M4.1).
    /// </summary>
    public partial class baseProps
    {
        /// <summary>HPBase.baseProps.Touch: remembers the touching actor.</summary>
        public override void Global_Touch(Actor Other) { touchingAct = Other; }

        /// <summary>HPBase.baseProps.Trigger: with bTransformOnTrigger, spawn triggerTransformInto 30 above and vanish.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bTransformOnTrigger && triggerTransformInto != null)
            {
                Vector spawnLoc = Location;
                spawnLoc.Z = Location.Z + 30f;
                Spawn(triggerTransformInto, null, default, spawnLoc);
                Destroy();
            }
        }

        /// <summary>HPBase.baseProps.killAttachedParticleFX.</summary>
        public virtual void killAttachedParticleFX(float Time)
        {
            if (attachedParticleFX != null)
            {
                attachedParticleFX.ParticlesPerSec.Base = 0f;
                attachedParticleFX.Lifetime.Base = 0f;
                if (Time == 0.0f) attachedParticleFX.Destroy();
                else attachedParticleFX.LifeSpan = Time;
            }
        }

        /// <summary>HPBase.baseProps.changeAttachedParticleFX: replace the attached system (PHYS_Trailer on this prop).</summary>
        public virtual void changeAttachedParticleFX(System.Type newFX)
        {
            if (attachedParticleFX != null) attachedParticleFX.Destroy();
            attachedParticleFX = (HP.Game.HP1.Engine.ParticleFX)Spawn(newFX, this, default, Location + attachedParticleOffset);
            if (attachedParticleFX != null)
            {
                attachedParticleFX.SetRotation(MagicNatives.ClassDefault(newFX).Rotation);
                attachedParticleFX.SetPhysics(EPhysics.PHYS_Trailer);
            }
        }

        /// <summary>
        /// HPBase.baseProps.PreBeginPlay: finds the player Harry (first baseHarry with bIsPlayer), starts bobbing, binds
        /// the puzzle, enables Touch, spawns the attached particle system, remembers the original location.
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>())
            {
                PlayerHarry = h;
                if (h.bIsPlayer) break;
            }
            if (bDoBob) startBobbing();
            if (bPartOfPuzzle)
            {
                foreach (var puz in AllActors<basePuzzle>())
                    if (puz.ObjectName == puzzleName) { Puzzle = puz; break; }
            }
            Enable("Touch");
            if (attachedParticleClass != null)
            {
                attachedParticleFX = (HP.Game.HP1.Engine.ParticleFX)Spawn(attachedParticleClass, this, default, Location + attachedParticleOffset);
                if (attachedParticleFX != null)
                {
                    attachedParticleFX.SetRotation(MagicNatives.ClassDefault(attachedParticleClass).Rotation);
                    attachedParticleFX.SetPhysics(EPhysics.PHYS_Trailer);
                }
            }
            orgloc = Location;
        }

        /// <summary>HPBase.baseProps.Destroyed: the attached system shuts down (stops emitting, dies when empty).</summary>
        public override void Global_Destroyed()
        {
            if (attachedParticleFX != null) attachedParticleFX.Shutdown();
            base.Global_Destroyed();
        }

        /// <summary>HPBase.baseProps.startBobbing: centre 3.5 + fBobAmount above the start (so it never sinks into the floor).</summary>
        public virtual void startBobbing()
        {
            saveLocation = Location;
            saveLocation.Z += fBobAmount + 3.5f;
            bDoBob = true;
        }

        /// <summary>
        /// HPBase.baseProps.Tick: bobbing (Z = fBobAmount·sin(8·TimeSeconds) around saveLocation) and the proximity
        /// message (repeated every tick while Harry is within fProxRange and overlaps in height).
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bDoBob)
            {
                var v = new Vector(0f, 0f, fBobAmount * MagicNatives.Sin(8.0f * Level.TimeSeconds));
                SetLocation(saveLocation + v);
            }
            if (bProxMessage && PlayerHarry != null)
            {
                if (Abs(Location.Z - PlayerHarry.Location.Z) < CollisionHeight + PlayerHarry.CollisionHeight
                    && VSize(Location - PlayerHarry.Location) < fProxRange)
                    PlayerHarry.ReceiveIconMessage(ProxMessageIcon, sProxMessage, 3.0f);
                else bDebounce = false;
            }
            if (bIsLevitating) LevitateTick(DeltaTime);
            EndLevitationCoop(); // co-op 2026-11-19 (not the original)
        }

        /// <summary>
        /// HPBase.baseProps.TakeSpellEffect: Alohomora on bAlohoTarget hits; Avifors (and Flintifores on bAvifTarget)
        /// transform the prop (spawn transformInto 30 above, destroy); Verdimillious on bVerdTarget hits; Wingardium
        /// levitates bCanLevitate props; spellTrans transforms bCanTransform props (and tells the puzzle). Any hit on a
        /// bMakesBean prop spawns beantoMake 40 below. Flipendo is not handled here (Knight/cauldron states do).
        /// The class tests are exact (spell.class == class'X').
        /// </summary>
        public virtual bool Global_TakeSpellEffect(baseSpell Spell)
        {
            bool isHit = false;
            var c = Spell?.GetType();
            Vector spawnLoc;
            if (c == typeof(spellAloho) && bAlohoTarget) isHit = true;
            else if (c == typeof(spellAvif) && bAvifTarget)
            {
                spawnLoc = Location; spawnLoc.Z = Location.Z + 30f;
                Spawn(transformInto, null, default, spawnLoc);
                Destroy();
                isHit = true;
            }
            else if (c == typeof(spellFlint) && bAvifTarget)
            {
                spawnLoc = Location; spawnLoc.Z = Location.Z + 30f;
                Spawn(transformInto, null, default, spawnLoc);
                Destroy();
                isHit = true;
            }
            else if (c == typeof(spellVerd) && bVerdTarget) isHit = true;
            else if (c == typeof(SPELLLEV))
            {
                // Not the original (co-op, owner 2026-11-19, coop-rules.md §7): any player's Wingardium levitates; the
                // first caster owns the prop while it is up — another Harry's hit does not take. With one player the
                // caster is always playerHarry and this is the original's "if (bCanLevitate) startLevitate()".
                var caster = LevCasterOf(Spell);
                if (bIsLevitating && LevCaster != null && caster != LevCaster) isHit = false;
                else if (bCanLevitate)
                {
                    if (!bIsLevitating) LevCaster = caster;
                    startLevitate();
                    isHit = true;
                }
                else isHit = false;
            }
            else if (c == typeof(spellTrans))
            {
                if (bCanTransform)
                {
                    spawnLoc = Location; spawnLoc.Z = Location.Z + 30f;
                    Spawn(transformInto, null, default, spawnLoc);
                    bCanTransform = false;
                    if (Puzzle != null) Puzzle.myTrigger(this);
                    Destroy();
                    isHit = true;
                }
                else isHit = false;
            }
            if (isHit && bMakesBean)
            {
                spawnLoc = Location; spawnLoc.Z = Location.Z - 40f;
                Spawn(beantoMake, null, default, spawnLoc);
            }
            return isHit;
        }
    }
}
