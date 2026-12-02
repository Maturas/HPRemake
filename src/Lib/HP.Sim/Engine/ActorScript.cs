using System;
using System.Collections.Generic;

namespace HP.Sim.Engine
{
    /// <summary>GNatives indices of the latent poll functions stored in <see cref="Actor.LatentAction"/>.</summary>
    public static class Latent
    {
        /// <summary>AActor::execPollSleep (Engine.dll!0x1080c0), set by execSleep (native 256) as 0x180.</summary>
        public const int Sleep = 0x180;
        /// <summary>AActor::execPollFinishAnim (Engine.dll!0x108140), set by execFinishAnim (native 261) as 0x181.</summary>
        public const int FinishAnim = 0x181;
        /// <summary>FinishInterpolation (native 301) poll = 302.</summary>
        public const int FinishInterpolation = 302;
        /// <summary>Pawn latent moves (natives 500..510 → polls 501..511), WaitForLanding 527 → 528.</summary>
        public const int MoveTo = 501, MoveToward = 503, StrafeTo = 505, StrafeFacing = 507, TurnTo = 509, TurnToward = 511, WaitForLanding = 528;
    }

    // UnrealScript-callable natives of Engine.Actor and Core.Object (state machine, timers, animation, latent).
    public partial class Actor
    {
        // ------------------------------------------------------------------------------------------------
        // States (Core.dll UObject::GotoState !0x31ba0, execGotoState !0x41c40, GotoLabel !0x31de0)

        /// <summary>Current state name (None when in no state). UnrealScript GetStateName().</summary>
        public Name GetStateName() => StateNode.Name;
        public bool IsInState(Name state)
        {
            for (var n = StateNode; n != null; n = n.Super) if (!n.Name.IsNone && n.Name == state) return true;
            return false;
        }

        /// <summary>
        /// UnrealScript GotoState(optional name NewState, optional name Label) (UObject::execGotoState): changes state
        /// if the name differs (EndState/BeginState), then jumps to Label (default Begin) — also when the state is the
        /// current one, which restarts its code at Begin without End/BeginState.
        /// </summary>
        public void GotoState(Name NewState = default, Name Label = default)
        {
            Name cur = StateNode.Name;
            int result = 1;
            if (NewState != cur) result = NativeGotoState(NewState);
            if (result == 1)
            {
                Name l = Label.IsNone ? (Name)"Begin" : Label;
                GotoLabel(l);
            }
        }

        /// <summary>
        /// UObject::GotoState (Core.dll!0x31ba0). Returns 0 = not found (only when there is no frame), 1 = success,
        /// 2 = preempted (EndState/BeginState changed state again). An unknown state name goes to the no-state node.
        /// </summary>
        public int NativeGotoState(Name NewState)
        {
            var table = States;
            LatentAction = 0;
            Name old = StateNode.Name;
            StateNode node;
            if (NewState == "Auto")
            {
                node = table.AutoState.IsNone ? null : table.Find(table.AutoState);
            }
            else node = NewState.IsNone ? null : table.Find(NewState);
            if (node == null) { node = table.NullNode; NewState = Name.None; }
            else if (NewState == "Auto") NewState = node.Name;

            if (!old.IsNone && NewState != old && IsProbing("EndState") && !InEndState)
            {
                InEndState = true;
                int v = FrameVersion;
                EndState();
                InEndState = false;
                if (FrameVersion != v) return 2;
            }
            StateNode = node;
            CodeNode = null;
            CodePC = StateNode.Stop;
            // ProbeMask = (class | state probes) & state ignore mask: every Disable() is undone by a state change
            // (Core.dll!0x31ba0, StateFrame+0x20/+0x24); "ignores" are modelled as empty state overrides.
            DisabledProbes.Clear();
            FrameVersion++;
            if (!NewState.IsNone)
            {
                if (NewState != old && IsProbing("BeginState"))
                {
                    int v = FrameVersion;
                    BeginState();
                    if (FrameVersion != v) return 2;
                }
                FrameVersion++;
                return 1;
            }
            return 0;
        }

        /// <summary>UObject::GotoLabel: LatentAction = 0; find the label in the state chain; Code = NULL if not found.</summary>
        public bool GotoLabel(Name label)
        {
            LatentAction = 0;
            FrameVersion++;
            if (!label.IsNone)
            {
                var owner = StateNode.FindLabel(label, out int pc);
                if (owner != null) { CodeNode = owner; CodePC = pc; return true; }
            }
            CodeNode = null;
            CodePC = StateNode.Stop;
            return false;
        }

        // Probes (UE1 ProbeMask; Disable/Enable). Only explicit Disable() is modelled: every event is "defined".
        // UObject::IsProbing (Core.dll!0x26df): names outside the probe range are always "probing"; callers here
        // only ask for probe names.
        public bool IsProbing(Name probe) =>
            (DisabledProbes.Count == 0 || !DisabledProbes.Contains(probe))
            // Not the original (M4.7 online prediction, Net/WorldPrediction.cs): while a client predicts its own players,
            // every actor outside the predicted set ignores probe events (touch, bump, trigger, timer...): the host decides.
            && !(XLevel != null && XLevel.PredictingSubset && !bPredicted);
        public void Disable(Name probe) { if (!DisabledProbes.Contains(probe)) DisabledProbes.Add(probe); }
        public void Enable(Name probe) { DisabledProbes.Remove(probe); }

        // ------------------------------------------------------------------------------------------------
        // Latent functions (state code only). Call, then return the resume pc from Code().

        /// <summary>Sleep(Seconds) (AActor::execSleep Engine.dll!0x107ec0): LatentAction = 0x180, LatentFloat = Seconds.</summary>
        public void Sleep(float Seconds)
        {
            LatentFloat = Seconds;
            LatentAction = Latent.Sleep;
        }

        /// <summary>
        /// FinishAnim() (AActor::execFinishAnim Engine.dll!0x107f30): stops looping (bAnimLoop = bAnimFinished = 0) and
        /// waits only if an animation is still running before its last frame. Anim channels (RootBone) not modelled.
        /// </summary>
        public void FinishAnim()
        {
            if (bAnimLoop) { bAnimLoop = false; bAnimFinished = false; }
            if (!AnimSequence.IsNone && (AnimRate != 0f || TweenRate != 0f) && AnimFrame < AnimLast)
                LatentAction = Latent.FinishAnim;
        }

        /// <summary>
        /// FinishInterpolation() (AActor::execFinishInterpolation, Engine.dll!0x108090): always goes latent (0x12e);
        /// execPollFinishInterpolation (!0x1081a0) ends it on the first poll that finds bInterpolating cleared — so the
        /// code continues one tick later at the earliest, even when nothing was interpolating.
        /// </summary>
        public void FinishInterpolation()
        {
            LatentAction = Latent.FinishInterpolation;
        }

        /// <summary>Runs the poll function of the pending latent action (the GNatives[LatentAction] call in ProcessState).</summary>
        protected virtual void PollLatent(float DeltaSeconds)
        {
            switch (LatentAction)
            {
                case Latent.Sleep:
                    // AActor::execPollSleep (Engine.dll!0x1080c0)
                    LatentFloat -= DeltaSeconds;
                    if (LatentFloat < DeltaSeconds * 0.5f) LatentAction = 0;
                    break;
                case Latent.FinishAnim:
                    // AActor::execPollFinishAnim (Engine.dll!0x108140): done when bAnimFinished.
                    if (bAnimFinished) LatentAction = 0;
                    break;
                case Latent.FinishInterpolation:
                    if (!bInterpolating) LatentAction = 0;
                    break;
                default:
                    PollLatentExtra(DeltaSeconds);
                    break;
            }
        }

        /// <summary>Hook for subclasses with more latent functions (Pawn MoveTo etc.).</summary>
        protected virtual void PollLatentExtra(float DeltaSeconds) { LatentAction = 0; }

        /// <summary>
        /// AActor::ProcessState (Engine.dll!0x10ebf0): if code is active and Role is Authority (or the state is
        /// simulated): poll the latent action, then run code until a latent action is pending, the code stops, the
        /// actor is deleted, or the state changed 5 times.
        /// </summary>
        public void ProcessState(float DeltaSeconds)
        {
            if (CodeNode == null || Role < ENetRole.ROLE_Authority || bDeleteMe) return;
            if (LatentAction != 0) PollLatent(DeltaSeconds);
            int changes = 0;
            var lastState = StateNode;
            int guard = 0;   // H3.3 (UE2 worlds): a state code that never yields is reported instead of hanging
            while (!bDeleteMe && CodeNode != null && LatentAction == 0)
            {
                int v = FrameVersion;
                var node = CodeNode;
                if (++guard > 100000 && XLevel != null && XLevel.IsUE2) throw new InvalidOperationException($"{this} ({GetType().Name}) state {StateNode.Name} code pc {CodePC} never yields");
                int next = node.Code(this, CodePC);
                if (FrameVersion == v)
                {
                    if (next == StateNode.Stop) { CodeNode = null; CodePC = StateNode.Stop; }
                    else CodePC = next;
                }
                if (StateNode != lastState)
                {
                    lastState = StateNode;
                    if (++changes >= 5) break;
                }
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Timers / lifespan

        /// <summary>SetTimer(NewTimerRate, bLoop) (AActor::execSetTimer): TimerCounter = 0.</summary>
        public void SetTimer(float NewTimerRate, bool bLoop)
        {
            TimerCounter = 0f;
            TimerRate = NewTimerRate;
            bTimerLoop = bLoop;
        }

        // ------------------------------------------------------------------------------------------------
        // Tag / Event

        /// <summary>Engine.Actor.TriggerEvent: Trigger every actor whose Tag is EventName. Virtual (H2.8): HP2's
        /// HarryToGoyleTrigger and DuelTrigger override it (KW v79 Trigger.GlobalTriggerHandler calls it).</summary>
        public virtual void TriggerEvent(Name EventName, Actor Other, Pawn EventInstigator)
        {
            if (EventName.IsNone) return;
            foreach (var a in XLevel.AllActors<Actor>(EventName)) a.Trigger(Other, EventInstigator);
        }

        /// <summary>Engine.Actor.UntriggerEvent.</summary>
        public void UntriggerEvent(Name EventName, Actor Other, Pawn EventInstigator)
        {
            if (EventName.IsNone) return;
            foreach (var a in XLevel.AllActors<Actor>(EventName)) a.UnTrigger(Other, EventInstigator);
        }

        public IEnumerable<T> AllActors<T>(Name MatchTag = default) where T : Actor => XLevel.AllActors<T>(MatchTag);

        // ------------------------------------------------------------------------------------------------
        // Spawning / destruction / ownership

        public T Spawn<T>(Actor SpawnOwner = null, Name SpawnTag = default, Vector? SpawnLocation = null, Rotator? SpawnRotation = null) where T : Actor
            => (T)XLevel.SpawnActor(typeof(T), SpawnOwner ?? this, SpawnTag, SpawnLocation ?? Location, SpawnRotation ?? Rotation, this as Pawn ?? Instigator);

        /// <summary>
        /// Actor.Spawn(class): a None class spawns nothing and returns None (AActor::execSpawn only warns) — e.g. a
        /// FlipendoVaseBronze without transformInto (Lev4_Sneak's vase, s1_peeves).
        /// </summary>
        public Actor Spawn(Type cls, Actor SpawnOwner = null, Name SpawnTag = default, Vector? SpawnLocation = null, Rotator? SpawnRotation = null)
            => cls == null ? null : XLevel.SpawnActor(cls, SpawnOwner ?? this, SpawnTag, SpawnLocation ?? Location, SpawnRotation ?? Rotation, this as Pawn ?? Instigator);

        public bool Destroy() => XLevel.DestroyActor(this);

        /// <summary>SetOwner (AActor::SetOwner): LostChild/GainedChild notifications.</summary>
        public void SetOwner(Actor NewOwner)
        {
            if (Owner != null) Owner.LostChild(this);
            Owner = NewOwner;
            if (Owner != null) Owner.GainedChild(this);
        }

        /// <summary>
        /// PlaySound(Sound, optional Slot, Volume, bNoOverride, Radius, Pitch) (AActor::execPlaySound, native 264,
        /// Engine.dll!0x10ace0). Omitted arguments take the HP1 defaults read there: Slot = SLOT_Misc, Volume =
        /// TransientSoundVolume, Radius = TransientSoundRadius (0 → 1600 at the device), Pitch = TransientSoundPitch/64.
        /// A None sound does nothing. The sound itself is presentation: a <see cref="SimEventKind.PlaySound"/> event with
        /// the sound id (ActorId*16 + Slot*2 + bNoOverride) and GetSoundDuration; the device's slot rules (same id
        /// replaces, bNoOverride keeps the playing one) are <see cref="SoundVoices"/>. Hearing is decided by the
        /// presentation per listener (CheckHearSound, see <see cref="SoundVoices.IsAudible"/>). Not part of snapshots.
        /// </summary>
        public void PlaySound(ObjRef Sound, byte Slot = SoundSlot.Misc, float? Volume = null, bool bNoOverride = false, float? Radius = null, float? Pitch = null,
                              bool Attenuate = true, bool No3D = false)
        {
            if (Sound.IsNone || XLevel == null) return;
            float vol = Volume ?? TransientSoundVolume;
            float rad = Radius ?? TransientSoundRadius;
            int id = ActorId * 16 + Slot * 2 + (bNoOverride ? 1 : 0);
            if (XLevel.IsUE2)
            {
                // H3.8, HP3 AActor::execPlaySound (Engine.dll!0x104d58b0): optional Volume = TransientSoundVolume, Radius =
                // TransientSoundRadius, Pitch = TransientSoundPitch (KW: a float, 1 = normal), Attenuate = true, No3D =
                // false; Volume × Instigator.SoundDampening when the Instigator is this actor or its Owner. The radius-0
                // default (GAudioDefaultRadius 80) and the hearing rules are the device's (HP.Sim.Ue2AudioDevice).
                if (Instigator != null && (Instigator == this || Instigator == Owner)) vol *= Instigator.SoundDampening;
                XLevel.Emit(new SimEvent(SimEventKind.PlaySound, this, Sound.Path, vol, Pitch ?? TransientSoundPitch, rad, Slot, id, GetSoundDuration(Sound), bNoOverride,
                                         SimEvent.FlagUe2 | (Attenuate ? SimEvent.FlagAttenuate : 0) | (No3D ? SimEvent.FlagNo3D : 0)));
                return;
            }
            float pitch = Pitch ?? TransientSoundPitch / 64f;
            XLevel.Emit(new SimEvent(SimEventKind.PlaySound, this, Sound.Path, vol, pitch, rad, Slot, id, GetSoundDuration(Sound), bNoOverride));
        }

        /// <summary>PlayOwnedSound: PlaySound that is not replicated to the owner's client; identical in standalone/co-op.</summary>
        public void PlayOwnedSound(ObjRef Sound, byte Slot = SoundSlot.Misc, float? Volume = null, bool bNoOverride = false, float? Radius = null, float? Pitch = null,
                                   bool Attenuate = true, bool No3D = false)
            => PlaySound(Sound, Slot, Volume, bNoOverride, Radius, Pitch, Attenuate, No3D);

        /// <summary>
        /// StopSound(optional Sound, optional Slot) (native 568, Engine.dll!0x10bd40): the audio device stops this actor's
        /// sound in the slot (Slot default SLOT_Misc; Sound None = whatever plays there). Presentation event.
        /// H3.8, UE2 (HP3 StopSound(optional Sound), Engine.dll!0x104d5ce0 → UALAudioSubsystem::StopSound(Actor, Sound)):
        /// every sound of this actor (that sound only, when given) — the event carries <see cref="SimEvent.FlagUe2"/>.
        /// </summary>
        public void StopSound(ObjRef Sound = default, byte Slot = SoundSlot.Misc)
        {
            if (XLevel != null && XLevel.IsUE2)
            {
                XLevel.Emit(new SimEvent(SimEventKind.StopSound, this, Sound.Path, 0f, 0f, 0f, 0, 0, 0f, false, SimEvent.FlagUe2));
                return;
            }
            XLevel?.Emit(new SimEvent(SimEventKind.StopSound, this, Sound.Path, 0f, 0f, 0f, Slot, ActorId * 16 + Slot * 2, 0f, false));
        }

        /// <summary>
        /// GetSoundDuration(Sound) (Engine.dll!0x10baa0): USound+0x60 (FSoundData::GetPeriod), 0 for None or unknown
        /// content. Content-derived and identical on every machine.
        /// </summary>
        public float GetSoundDuration(ObjRef Sound) => Sound.IsNone || XLevel?.Sounds == null ? 0f : XLevel.Sounds.GetSoundDuration(Sound);
    }
}
