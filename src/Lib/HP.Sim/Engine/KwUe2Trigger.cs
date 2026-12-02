using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// H3.3: Engine.Trigger as HP3's Engine.u (UE2, work/hp3/src/Engine/Trigger.uc) differs from the UE1 port in
    /// <see cref="Trigger"/>: Touch/UnTouch go through ProcessTrigger (bInitiallyActive, HandleReTriggerDelay with
    /// TriggerTime −1, bTriggerOnceOnly also clears bInitiallyActive), relevance asks the pawn (IsRelevantToTrigger,
    /// IsPlayerPawn — the UE2 pawn has no bIsPlayer, its Controller has), TT_HumanPlayerProximity, Activate passes the
    /// trigger itself to OtherTriggerDetermines triggers, bOnlyFirstTouchLastUnTouch, bActivateOnUntouchInsteadOfTouch,
    /// bTriggerByDirection, and Trigger() processes the trigger. The UE1 methods branch here when the world is UE2.
    /// **Not ported:** Message → CM (debug output), Controller.GoalList, OnEvent('Activate'/'Deactivate'/'ProcessTrigger').
    /// </summary>
    public partial class Trigger
    {
        [Ue2] public bool bSavedInitialCollision;
        [Ue2] public bool bSavedInitialActive;
        [Ue2] public bool bOnlyFirstTouchLastUnTouch;
        [Ue2] public bool bActivateOnUntouchInsteadOfTouch;
        [Ue2] public bool bTriggerByDirection;

        /// <summary>Engine.Trigger.IsRelevant (UE2) after the bInitiallyActive check.</summary>
        [Ue2]
        bool Ue2IsRelevant(Actor Other)
        {
            var p = Other as Pawn;
            if (p != null && !p.IsRelevantToTrigger(this)) return false;
            switch (TriggerType)
            {
                case ETriggerType.TT_HumanPlayerProximity: return p != null && p.IsHumanControlled();
                case ETriggerType.TT_PlayerProximity: return p != null && (p.IsPlayerPawn() || p.WasPlayerPawn());
                case ETriggerType.TT_PawnProximity: return p != null && p.CanTrigger(this);
                case ETriggerType.TT_ClassProximity:
                    bool child = ClassProximityType != null && ClassProximityType.IsInstanceOfType(Other);
                    return bTT_CP_EventMustMatchTag ? (Other.Event == Tag && child) : child;
                case ETriggerType.TT_AnyProximity: return true;
                case ETriggerType.TT_Shoot: return Other is Projectile pr && pr.Damage >= DamageThreshold;
            }
            return false;
        }

        /// <summary>Engine.Trigger.Activate (UE2): Event's actors are triggered (a Trigger in OtherTriggerDetermines by this
        /// trigger); MultiEvents not ported.</summary>
        [Ue2]
        void Ue2Activate(Actor Other, Pawn Instigator)
        {
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event))
                {
                    if (A is Trigger && A.IsInState("OtherTriggerDetermines")) A.Trigger(this, Instigator);
                    else A.Trigger(Other, Instigator);
                }
            // H3.3 part 5: MultiEvents (the level loader now loads UE2 dynamic arrays): from NextEventIndex, all of them
            // or one per activation (bOneAtATime); bLoop deactivates the trigger after the last.
            do
            {
                if (MultiEvents.Count <= 0) break;
                NextEventIndex %= MultiEvents.Count;
                var nextEvent = MultiEvents[NextEventIndex++];
                if (!nextEvent.IsNone)
                    foreach (var A in AllActors<Actor>(nextEvent))
                    {
                        if (A is Trigger && A.IsInState("OtherTriggerDetermines")) A.Trigger(this, Instigator);
                        else A.Trigger(Other, Instigator);
                    }
            }
            while (!(NextEventIndex >= MultiEvents.Count || bOneAtATime));
            if (MultiEvents.Count > 0 && NextEventIndex >= MultiEvents.Count && bLoop) bInitiallyActive = false;
        }

        /// <summary>Engine.Trigger.MultiEvents / bOneAtATime / bLoop / NextEventIndex (KW-UE2 "Events" group).</summary>
        [Ue2] public System.Collections.Generic.List<Name> MultiEvents = new System.Collections.Generic.List<Name>();
        [Ue2] public bool bOneAtATime;
        [Ue2] public bool bLoop;
        [Ue2] public int NextEventIndex;

        int RelevantOthersTouching(Actor Other)
        {
            int i = 0;
            for (int k = 0; k < Touching.Length; k++)
                if (Touching[k] != null && Touching[k] != Other && IsRelevant(Touching[k])) i++;
            return i;
        }

        bool DirectionOk(Actor Other, bool front)
        {
            if (!bTriggerByDirection) return true;
            float d = Vector.Dot(Location - Other.Location, Rotation.Vector());
            return front ? d > 0f : d < 0f;
        }

        /// <summary>Engine.Trigger.Touch (UE2).</summary>
        [Ue2]
        void Ue2Touch(Actor Other)
        {
            if (bActivateOnUntouchInsteadOfTouch) return;
            if (!IsRelevant(Other)) return;
            if (bOnlyFirstTouchLastUnTouch && RelevantOthersTouching(Other) >= 1) return;
            if (DirectionOk(Other, true) && XLevel.CoopTouchGate(this, Other)) ProcessTrigger(Other, Other as Pawn);
        }

        /// <summary>Engine.Trigger.UnTouch (UE2).</summary>
        [Ue2]
        void Ue2UnTouch(Actor Other)
        {
            if (!IsRelevant(Other)) return;
            if (bOnlyFirstTouchLastUnTouch && RelevantOthersTouching(Other) >= 1) return;
            if (bActivateOnUntouchInsteadOfTouch)
            {
                if (DirectionOk(Other, false)) ProcessTrigger(Other, Other as Pawn);
                return;
            }
            if (DirectionOk(Other, true)) Deactivate(Other, Other.Instigator);
        }

        /// <summary>Engine.Trigger.Trigger (UE2): ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (XLevel.IsUE2) ProcessTrigger(Other, EventInstigator);
            else base.Global_Trigger(Other, EventInstigator);
        }

        /// <summary>Engine.Trigger.ProcessTrigger (UE2).</summary>
        [Ue2]
        public virtual void ProcessTrigger(Actor Other, Pawn EventInstigator)
        {
            if (!bInitiallyActive) return;
            if (ReTriggerDelay > 0f && HandleReTriggerDelay(Other)) return;
            Activate(Other, EventInstigator);
            if (bTriggerOnceOnly)
            {
                bInitiallyActive = false;
                SetCollision(false, bBlockActors, bBlockPlayers);
            }
            else if (RepeatTriggerTime > 0f) SetTimer(RepeatTriggerTime, false);
        }

        /// <summary>Engine.Trigger.HandleReTriggerDelay (UE2): true while within ReTriggerDelay of the last trigger.</summary>
        [Ue2]
        public virtual bool HandleReTriggerDelay(Actor Other)
        {
            if (Level.TimeSeconds - TriggerTime < ReTriggerDelay && TriggerTime >= 0f) return true;
            TriggerTime = Level.TimeSeconds;
            return false;
        }
    }

    public partial class Actor
    {
        // H3.3 step 4: Engine.Actor (KW-UE2) spell-targeting variables (Actor.uc "Reaction"/"Targeting" groups), read by
        // HGame.SpellCursor and HGame.baseSpell.
        /// <summary>Engine.Actor.vulnerableToClass: the spell class (class&lt;Projectile&gt;) this actor reacts to.</summary>
        [Ue2] public Type vulnerableToClass;
        // SizeModifier, CentreOffset, GestureDistance, bGestureFaceHorizOnly: declared for the KW engines already
        // (HP.Sim Actor / KwV79Members).
        [Ue2] public bool bMustClickToTarget;

        // H3.3 part 5: Engine.Actor (KW-UE2) ledge mounting (Actor.uc "Advanced": EMountAction MountAction,
        // bIsMountable), read by kwGame.KWPawn.Mount and its Mounting/MountHanging states.
        /// <summary>Engine.Actor.MountAction (EMountAction: 0 MA_AutoFinishMount, 1 MA_AbleFinishMount,
        /// 2 MA_UnAbleFinishMount, 3 MA_StepUpOnlyMount).</summary>
        [Ue2] public byte MountAction;
        /// <summary>Engine.Actor.bIsMountable: a pawn may mount this actor (KWPawn.Mount; the level itself needs a
        /// touching MountVolume instead).</summary>
        [Ue2] public bool bIsMountable;

        // H3.3 part 5: Engine.Actor (KW-UE2) Lumos reaction (Actor.uc: ELumosType LumosType — 0 none, 1 appears with
        // Lumos, 2 disappears with Lumos; OnLumosOn/OnLumosOff save and swap bBlocksCamera/bProjTarget).
        [Ue2] public byte LumosType;
        [Ue2] public bool bSavedBlocksCamera;
        [Ue2] public bool bSavedProjTarget;

        /// <summary>Engine.Actor.OnLumosOn (KW-UE2): remember bBlocksCamera/bProjTarget; LumosType 2 → neither, 1 → both.
        /// Game classes with their own OnLumosOn (LumosTrigger, LumosSparklesTrigger) are called by the game layer.</summary>
        [Ue2]
        public void Ue2ActorOnLumosOn()
        {
            bSavedBlocksCamera = bBlocksCamera;
            bSavedProjTarget = bProjTarget;
            if (LumosType == 2) { bBlocksCamera = false; bProjTarget = false; }
            else if (LumosType == 1) { bBlocksCamera = true; bProjTarget = true; }
        }

        /// <summary>FB1126 T20: the static mesh is not drawn (KW render flag 0x200 at actor +0x70: a Lumos_Appear mesh not lit yet).</summary>
        [Ue2] public bool Ue2LumosRenderHidden;

        /// <summary>
        /// FB1126 T20 (owner: "the wall does not become semi-transparent after Lumos"): KW's Lumos opacity of a static mesh
        /// actor, Engine.dll !0x104b0940 (called by the static-mesh render, !0x104b1180, before drawing; its result goes to
        /// AActor::SetOpacity(op / 255) unless it is −1 or 255). With the player hero's Lumos on and the actor within the
        /// hero's fLumosRadius (2D), bit 0x10 is OR'ed into LumosType (the byte at +0x2c) and never cleared: the actor stays
        /// "lit". Unlit: a Lumos_Appear (bit 1) mesh is not drawn; otherwise 255. Lit, t = min(dist2D / (0.8·radius), 1):
        /// Lumos_Disappear (bit 2) → (int)(t·255), at least 16 (see-through near the hero, opaque at the edge);
        /// Lumos_Appear → (int)(255 − t·255), 16..200. **Not the original (labelled):** evaluated every tick for every
        /// placed DT_StaticMesh actor with a LumosType (the original only when the actor is rendered); fLumosRadius is
        /// Engine.Pawn's default 512 (no HP3 class or map changes it).
        /// </summary>
        [Ue2]
        public void Ue2LumosOpacity(Pawn hero, float lumosRadius = 512f)
        {
            if (hero == null || LumosType == 0) return;
            float d = (Location - hero.Location).Size2D();
            if (hero.bLumosOn && d < lumosRadius) LumosType |= 0x10;
            Ue2LumosRenderHidden = false;
            if ((LumosType & 0x10) == 0)
            {
                if ((LumosType & 1) != 0) Ue2LumosRenderHidden = true;
                return;   // 255: no SetOpacity
            }
            float t = d / (lumosRadius * 0.8f);
            if (!(t <= 1f)) t = 1f;
            int op;
            if ((LumosType & 2) != 0) op = (int)(t * 255f);
            else if ((LumosType & 1) != 0) { op = (int)(255f - t * 255f); if (op > 200) op = 200; }
            else return;   // −1
            if (op < 16) op = 16;
            if (op != 255) Opacity = op * 0.003921569f;
        }

        /// <summary>Engine.Actor.OnLumosOff (KW-UE2): restore bBlocksCamera/bProjTarget.</summary>
        [Ue2]
        public void Ue2ActorOnLumosOff()
        {
            bBlocksCamera = bSavedBlocksCamera;
            bProjTarget = bSavedProjTarget;
        }

        // H3.3 part 5: UE2 animation natives (Engine.Actor) on HP.Sim's single animation channel. **Not the original**:
        // UE2 has blend channels; every channel argument reads/writes channel 0 here (labelled, as the cast channels).
        /// <summary>native(603) GetAnimSequence(optional int Channel): the playing sequence.</summary>
        [Ue2] public Name GetAnimSequence(int Channel = 0) => AnimSequence;
        /// <summary>native(602) GetAnimTime(optional int Channel): completion 0..1 (current frame / number of frames).</summary>
        [Ue2] public float GetAnimTime(int Channel = 0) => AnimFrame;
        /// <summary>native SetAnimTime(Time, optional int Channel): SetAnimFrame with the unit flag (0..1).</summary>
        [Ue2] public void SetAnimTime(float Time, int Channel = 0) { AnimFrame = Time; }
        /// <summary>native(604) GetAnimNumFrames(optional int Channel): frames of the playing sequence.</summary>
        [Ue2]
        public float GetAnimNumFrames(int Channel = 0)
            => !AnimSequence.IsNone && XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, AnimSequence, out var s) ? s.NumFrames : 0f;
        /// <summary>native GetAnimParams(Channel, out Seq, out Frame, out Rate): Frame in frames (AnimFrame × NumFrames),
        /// Rate the play rate (AnimRate × NumFrames / sequence rate).</summary>
        [Ue2]
        public void GetAnimParams(int Channel, out Name OutSeqName, out float OutAnimFrame, out float OutAnimRate)
        {
            OutSeqName = AnimSequence;
            float n = GetAnimNumFrames();
            OutAnimFrame = AnimFrame * n;
            OutAnimRate = n > 0f && XLevel.Anims.TryGetSequence(Mesh, AnimSequence, out var s) && s.Rate != 0f ? AnimRate * n / s.Rate : AnimRate;
        }
        /// <summary>
        /// GetBoneCoords(RootBone).Origin for a UE2 skeletal mesh (H3.3 part 5, the root bone only): Location + PrePivot +
        /// the actor rotation applied to the mesh's root bone in actor space (<see cref="IUe2RootBoneData"/>) at the
        /// current sequence and AnimFrame. Without data: Location.
        /// </summary>
        [Ue2]
        public Vector GetRootBoneOrigin()
        {
            if (!(XLevel?.Anims is IUe2RootBoneData rd) || !rd.TryGetUe2RootLocal(Mesh, AnimSequence, AnimFrame, DrawScale, out var o)) return Location;
            var c = Coords.FromRotation(Rotation);
            return Location + PrePivot + new Vector(
                o.X * c.XAxis.X + o.Y * c.YAxis.X + o.Z * c.ZAxis.X,
                o.X * c.XAxis.Y + o.Y * c.YAxis.Y + o.Z * c.ZAxis.Y,
                o.X * c.XAxis.Z + o.Y * c.YAxis.Z + o.Z * c.ZAxis.Z);
        }
    }

    public partial class Mover
    {
        /// <summary>Engine.Mover.bProjTargetMover (UE2, default true): spells may target the mover.</summary>
        [Ue2] public bool bProjTargetMover = true;
    }

    public partial class Pawn
    {
        /// <summary>Engine.Pawn.IsRelevantToTrigger (UE2): true (KWPawn overrides).</summary>
        [Ue2] public virtual bool IsRelevantToTrigger(Trigger t) => true;
        /// <summary>Engine.Pawn.CanTrigger (UE2): true.</summary>
        [Ue2] public virtual bool CanTrigger(Trigger t) => true;
        /// <summary>Engine.Pawn.IsPlayerPawn (UE2): a player controller's pawn, or the KW main player.</summary>
        [Ue2] public virtual bool IsPlayerPawn() => (Controller != null && Controller.bIsPlayer) || bIsMainPlayer;
        /// <summary>Engine.Pawn.WasPlayerPawn (UE2): false.</summary>
        [Ue2] public virtual bool WasPlayerPawn() => false;
    }
}
