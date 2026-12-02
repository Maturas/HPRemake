using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseHarry (work/hp1/src/HPBase/baseHarry.uc), magic agent's part (docs/specs/hp1-magic.md):
    /// collectible counters (beans, stars, fire seeds, house points, wizard cards, health), the HUD hand-offs, the
    /// target search used while aiming (ExtendTarget) and MovementMode. The RNG draws of AddHousePoints are kept.
    /// </summary>
    public partial class baseHarry
    {
        /// <summary>
        /// Engine.PlayerPawn.myHUD (HP.Sim's PlayerPawn does not model the HUD). Not the original: spawned in the
        /// simulation by <see cref="SpawnHUD"/> (Harry.PostBeginPlay) instead of by PlayerPawn.PostRender on the first
        /// rendered frame, so the simulation never depends on rendering; one HUD per co-op Harry.
        /// </summary>
        public HUD myHUD;

        /// <summary>Engine.PlayerPawn.HUDType (Harry.PostBeginPlay sets class'HPMenu.HPHud').</summary>
        public Type HUDType;

        /// <summary>Spawns <see cref="myHUD"/> of <see cref="HUDType"/> owned by this pawn (Engine.PlayerPawn.PostRender's spawn).</summary>
        public void SpawnHUD()
        {
            if (myHUD == null && HUDType != null)
            {
                myHUD = (HUD)Spawn(HUDType, this);
                if (myHUD != null) myHUD.PlayerOwner = this;
            }
        }

        baseHud Hud => myHUD as baseHud;

        /// <summary>
        /// Input exec commands Fire / AltFire (InputFrame.ExecFire / ExecAltFire: the key's press edge) dispatched to the
        /// state-dispatched exec functions, after the axes and buttons are read and before PlayerInput/PlayerTick, as
        /// UInput runs bound exec commands (Engine.dll!0xa5880). HP.Sim's PlayerPawn only dispatches Jump.
        /// </summary>
        public override void ReadInput(float DeltaSeconds)
        {
            base.ReadInput(DeltaSeconds);
            if (DeltaSeconds == -1f) { aBroomYaw = 0f; aBroomPitch = 0f; return; }   // input axes are zeroed after the tick
            if (XLevel == null) return;
            var f = XLevel.GetInput(PlayerIndex);
            // HPBase.baseHarry broom `input` variables (M4.8): axes and buttons as bound in DefUser.ini (InputMapping.MapBroom).
            aBroomYaw = f.aBroomYaw; aBroomPitch = f.aBroomPitch;
            bBroomYawLeft = f.bBroomYawLeft; bBroomYawRight = f.bBroomYawRight;
            bBroomPitchUp = f.bBroomPitchUp; bBroomPitchDown = f.bBroomPitchDown;
            bBroomBoost = f.bBroomBoost; bBroomBrake = f.bBroomBrake; bBroomAction = f.bBroomAction;
            ModernReadInput(f, DeltaSeconds);   // Not the original (modern controls, owner 2026-11-13): baseHarry.Modern.cs
            if (IsInState("Dying"))
            {
                // Engine.PlayerPawn.Dying.Fire / AltFire (standalone, no deathmatch): once unfrozen, ShowLoadMenu. A Harry
                // killed outside the damage path (Pawn.Died, e.g. fallen out of the world) ends here, not in
                // baseHarry.stateDead. Not the original (host): the load menu is the host's reload of the selected slot,
                // the same event stateDead sends.
                if ((f.ExecFire || f.ExecAltFire) && !bFrozen) XLevel.Emit(new SimEvent(SimEventKind.Custom, this, LoadSelectedSlotEvent));
                return;
            }
            if (f.ExecFire) Fire(0f);
            if (f.ExecAltFire) AltFire(0f);
        }

        // ------------------------------------------------------------------------------------------
        // Counters

        // Co-op (O3): the lead carries the party's collectible counts across levels and saves.
        internal baseHarry PartyInventoryOwner => PlayerIndex > 0 ? XLevel?.PlayerOne() as baseHarry ?? this : this;

        /// <summary>HPBase.baseHarry.AddStars.</summary>
        public virtual void AddStars(int N)
        {
            var owner = PartyInventoryOwner;
            owner.numStars += N;
            owner.Hud?.StarItem?.Show();
            if (XLevel != null)
                foreach (var partner in AllActors<baseHarry>())
                    if (partner.PlayerIndex > 0 && partner != owner) partner.Hud?.StarItem?.Show();
        }

        /// <summary>HPBase.baseHarry.AddBeans.</summary>
        public virtual void AddBeans(int N)
        {
            var owner = PartyInventoryOwner;
            owner.numBeans += N;
            owner.Hud?.BeanItem?.Show();
            if (XLevel != null)
                foreach (var partner in AllActors<baseHarry>())
                    if (partner.PlayerIndex > 0 && partner != owner) partner.Hud?.BeanItem?.Show();
        }

        /// <summary>HPBase.baseHarry.AddSeeds.</summary>
        public virtual void AddSeeds(int N)
        {
            iFireSeedCount += N;
            if (Hud?.SeedItem != null) Hud.SeedItem.Show();
        }

        /// <summary>HPBase.baseHarry.Add60HousePointsToGryffindor.</summary>
        public virtual void Add60HousePointsToGryffindor()
        {
            numHousePointsHarry += 60;
            numHousePointsGryffindor += 60;
            numLastHousePointsHarry = 60;
            if (numHousePointsSlytherin >= numHousePointsGryffindor)
                numHousePointsSlytherin = numHousePointsGryffindor - 1;
        }

        /// <summary>
        /// HPBase.baseHarry.AddHousePoints: Harry's points become Gryffindor's; Slytherin stays ahead by 1..58 (Rand),
        /// Hufflepuff/Ravenclaw follow at 0.5–0.7 / 0.7–0.9 of Gryffindor (FRand). Draw order: Rand, FRand, FRand.
        /// </summary>
        public virtual void AddHousePoints(int Num)
        {
            numLastHousePointsHarry = Num;
            numHousePointsHarry += Num;
            if (Hud?.PointItem != null) Hud.PointItem.Show();
            numHousePointsGryffindor = numHousePointsHarry;
            int temp;
            if (numHousePointsGryffindor < 58) temp = numHousePointsGryffindor + Rand(numHousePointsGryffindor) + 1;
            else temp = numHousePointsGryffindor + Rand(58) + 1;
            if (numHousePointsSlytherin < temp) numHousePointsSlytherin = temp;
            float ftemp = (float)numHousePointsGryffindor * (0.5f + FRand() * 0.2f);
            if (numHousePointsHufflepuff < ftemp) numHousePointsHufflepuff = Int(ftemp);
            ftemp = (float)numHousePointsGryffindor * (0.7f + FRand() * 0.2f);
            if (numHousePointsRavenclaw < ftemp) numHousePointsRavenclaw = Int(ftemp);
        }

        /// <summary>HPBase.baseHarry.getNumHousePointsHarry.</summary>
        public virtual int getNumHousePointsHarry() => numHousePointsHarry;
        /// <summary>HPBase.baseHarry.getLastHousePointsHarry.</summary>
        public virtual int getLastHousePointsHarry() => numLastHousePointsHarry;
        /// <summary>HPBase.baseHarry.getNumHousePointsGryffindor.</summary>
        public virtual int getNumHousePointsGryffindor() => numHousePointsGryffindor;
        /// <summary>HPBase.baseHarry.getNumHousePointsSlytherin.</summary>
        public virtual int getNumHousePointsSlytherin() => numHousePointsSlytherin;
        /// <summary>HPBase.baseHarry.getNumHousePointsHufflePuff.</summary>
        public virtual int getNumHousePointsHufflePuff() => numHousePointsHufflepuff;
        /// <summary>HPBase.baseHarry.getNumHousePointsRavenclaw.</summary>
        public virtual int getNumHousePointsRavenclaw() => numHousePointsRavenclaw;

        /// <summary>HPBase.baseHarry.addcard: marks the card whose ID matches.</summary>
        public virtual void addcard(int iID)
        {
            for (int iCard = 0; iCard < WizardCards.Length; iCard++)
                if (WizardCards[iCard].ID == iID) { WizardCards[iCard].bHasCard = true; break; }
        }

        /// <summary>HPBase.baseHarry.getNumCards.</summary>
        public virtual int getNumCards()
        {
            int num = 0;
            for (int iCard = 0; iCard < WizardCards.Length; iCard++) if (WizardCards[iCard].bHasCard) num++;
            return num;
        }

        /// <summary>HPBase.baseHarry.giveAllCards (debug: all but the last).</summary>
        public virtual void giveAllCards()
        {
            for (int iCard = 0; iCard < WizardCards.Length - 1; iCard++) WizardCards[iCard].bHasCard = true;
        }

        /// <summary>HPBase.baseHarry.GetHealth.</summary>
        public virtual float GetHealth() => lifePotions / MaxLifePotions;

        /// <summary>HPBase.baseHarry.AddHealth.</summary>
        public virtual void AddHealth(int iHealth)
        {
            lifePotions += iHealth;
            if (lifePotions > MaxLifePotions) lifePotions = MaxLifePotions;
        }

        /// <summary>HPBase.baseHarry.ReceiveIconMessage: forwards to the HUD (subtitles, lesson texts).</summary>
        public virtual void ReceiveIconMessage(ObjRef Icon, string Message, float duration)
        {
            Hud?.ReceiveIconMessage(Icon, Message, duration);
        }

        // ------------------------------------------------------------------------------------------
        // Aiming support

        /// <summary>HPBase.baseHarry.MovementMode.</summary>
        public virtual void MovementMode(bool bLockTarget)
        {
            if (bLockTarget) { bStrafe = 1; bLook = 1; bLockedOnTarget = true; }
            else { bStrafe = 0; bLook = 0; bLockedOnTarget = false; }
        }

        /// <summary>HPBase.baseHarry.freeHarry.</summary>
        public virtual void freeHarry() => GotoState("playerWalking");

        /// <summary>
        /// HPBase.baseHarry.ExtendTarget: the nearest visible bProjTarget actor within ±4000 yaw of Harry and ±4000 pitch
        /// of the target's pitch, dropped when farther than 512 (the HUD debug values are not kept).
        /// VisibleActors = actors within SightRadius with a clear line of sight from the eyes (Engine.Actor.VisibleActors).
        /// </summary>
        public virtual Actor ExtendTarget()
        {
            int defaultyaw = Rotation.Yaw & 0xffff;
            int defaultpitch = (rectarget != null ? rectarget.TargetPitch : 0) & 0xffff;
            float BestDist = 0f;
            Actor BestTarget = null;
            if (defaultyaw > 0x7fff) defaultyaw -= 0x10000;
            if (defaultpitch > 0x7fff) defaultpitch -= 0x10000;
            foreach (var HitActor in VisibleActors(SightRadius))
            {
                // Not the original (co-op, owner 2026-11-13): another player's Harry is not a spell target.
                if (HitActor.bProjTarget && HitActor != this && !(HitActor is BaseCam) && !CoopTargets.IsCoopPartner(this, HitActor))
                {
                    Vector objectdir = Normal(HitActor.Location - Location);
                    Rotator checkAngle = ToRotator(objectdir);
                    int cy = checkAngle.Yaw & 0xffff, cp = checkAngle.Pitch & 0xffff;
                    if (cy > 0x7fff) cy -= 0x10000;
                    if (cp > 0x7fff) cp -= 0x10000;
                    if (Math.Abs(cy - defaultyaw) < 4000 && Math.Abs(cp - defaultpitch) < 4000)
                    {
                        float d = VSize(HitActor.Location - Location);
                        if (BestTarget == null || d < BestDist) { BestDist = d; BestTarget = HitActor; }
                    }
                }
            }
            if (BestDist > 512f) BestTarget = null;
            return BestTarget;
        }
    }
}
