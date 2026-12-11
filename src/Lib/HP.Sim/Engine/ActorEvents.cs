namespace HP.Sim.Engine
{
    // State-dispatched functions of Engine.Actor (docs/specs/sim-core.md §4).
    // Pattern per UnrealScript function F declared in Actor:
    //   public R F(args)              dispatcher: the current state's version, else the global one (UE1 FindFunction
    //                                  looks in the state frame's StateNode chain before the class)
    //   public virtual R Global_F()   the class-level (global) body; subclasses override it; "Global.F()" calls it
    //   ActorState.F(self, args)      per-state override point; default forwards to Super, then to Global_F
    public partial class Actor
    {
        [StateBase]
        public partial class ActorState : StateNode
        {
            // Engine.Actor events
            public virtual void BeginState(Actor self) { if (Super is ActorState s) s.BeginState(self); else self.Global_BeginState(); }
            public virtual void EndState(Actor self) { if (Super is ActorState s) s.EndState(self); else self.Global_EndState(); }
            public virtual void Tick(Actor self, float DeltaTime) { if (Super is ActorState s) s.Tick(self, DeltaTime); else self.Global_Tick(DeltaTime); }
            public virtual void Timer(Actor self) { if (Super is ActorState s) s.Timer(self); else self.Global_Timer(); }
            public virtual void Touch(Actor self, Actor Other) { if (Super is ActorState s) s.Touch(self, Other); else self.Global_Touch(Other); }
            public virtual void UnTouch(Actor self, Actor Other) { if (Super is ActorState s) s.UnTouch(self, Other); else self.Global_UnTouch(Other); }
            public virtual void PostTouch(Actor self, Actor Other) { if (Super is ActorState s) s.PostTouch(self, Other); else self.Global_PostTouch(Other); }
            public virtual void Bump(Actor self, Actor Other) { if (Super is ActorState s) s.Bump(self, Other); else self.Global_Bump(Other); }
            public virtual void HitWall(Actor self, Vector HitNormal, Actor Wall) { if (Super is ActorState s) s.HitWall(self, HitNormal, Wall); else self.Global_HitWall(HitNormal, Wall); }
            public virtual void Falling(Actor self) { if (Super is ActorState s) s.Falling(self); else self.Global_Falling(); }
            public virtual void Landed(Actor self, Vector HitNormal) { if (Super is ActorState s) s.Landed(self, HitNormal); else self.Global_Landed(HitNormal); }
            public virtual void ZoneChange(Actor self, ZoneInfo NewZone) { if (Super is ActorState s) s.ZoneChange(self, NewZone); else self.Global_ZoneChange(NewZone); }
            public virtual void Trigger(Actor self, Actor Other, Pawn EventInstigator) { if (Super is ActorState s) s.Trigger(self, Other, EventInstigator); else self.Global_Trigger(Other, EventInstigator); }
            public virtual void UnTrigger(Actor self, Actor Other, Pawn EventInstigator) { if (Super is ActorState s) s.UnTrigger(self, Other, EventInstigator); else self.Global_UnTrigger(Other, EventInstigator); }
            public virtual void BeginEvent(Actor self) { if (Super is ActorState s) s.BeginEvent(self); else self.Global_BeginEvent(); }
            public virtual void EndEvent(Actor self) { if (Super is ActorState s) s.EndEvent(self); else self.Global_EndEvent(); }
            public virtual void BaseChange(Actor self) { if (Super is ActorState s) s.BaseChange(self); else self.Global_BaseChange(); }
            public virtual void Attach(Actor self, Actor Other) { if (Super is ActorState s) s.Attach(self, Other); else self.Global_Attach(Other); }
            public virtual void Detach(Actor self, Actor Other) { if (Super is ActorState s) s.Detach(self, Other); else self.Global_Detach(Other); }
            public virtual void AnimEnd(Actor self) { if (Super is ActorState s) s.AnimEnd(self); else self.Global_AnimEnd(); }
            public virtual void Expired(Actor self) { if (Super is ActorState s) s.Expired(self); else self.Global_Expired(); }
            public virtual void Destroyed(Actor self) { if (Super is ActorState s) s.Destroyed(self); else self.Global_Destroyed(); }
            public virtual void Spawned(Actor self) { if (Super is ActorState s) s.Spawned(self); else self.Global_Spawned(); }
            public virtual void GainedChild(Actor self, Actor Other) { if (Super is ActorState s) s.GainedChild(self, Other); else self.Global_GainedChild(Other); }
            public virtual void LostChild(Actor self, Actor Other) { if (Super is ActorState s) s.LostChild(self, Other); else self.Global_LostChild(Other); }
            public virtual bool EncroachingOn(Actor self, Actor Other) => Super is ActorState s ? s.EncroachingOn(self, Other) : self.Global_EncroachingOn(Other);
            public virtual void EncroachedBy(Actor self, Actor Other) { if (Super is ActorState s) s.EncroachedBy(self, Other); else self.Global_EncroachedBy(Other); }
            public virtual void FinishedInterpolation(Actor self, Actor Other) { if (Super is ActorState s) s.FinishedInterpolation(self, Other); else self.Global_FinishedInterpolation(Other); }
            public virtual void EndedRotation(Actor self) { if (Super is ActorState s) s.EndedRotation(self); else self.Global_EndedRotation(); }
            public virtual void FellOutOfWorld(Actor self) { if (Super is ActorState s) s.FellOutOfWorld(self); else self.Global_FellOutOfWorld(); }
            public virtual void KilledBy(Actor self, Pawn EventInstigator) { if (Super is ActorState s) s.KilledBy(self, EventInstigator); else self.Global_KilledBy(EventInstigator); }
            public virtual void TakeDamage(Actor self, int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
            { if (Super is ActorState s) s.TakeDamage(self, Damage, EventInstigator, HitLocation, Momentum, DamageType); else self.Global_TakeDamage(Damage, EventInstigator, HitLocation, Momentum, DamageType); }
            public virtual void PreBeginPlay(Actor self) { if (Super is ActorState s) s.PreBeginPlay(self); else self.Global_PreBeginPlay(); }
            public virtual void BeginPlay(Actor self) { if (Super is ActorState s) s.BeginPlay(self); else self.Global_BeginPlay(); }
            public virtual void PostBeginPlay(Actor self) { if (Super is ActorState s) s.PostBeginPlay(self); else self.Global_PostBeginPlay(); }
            public virtual void SetInitialState(Actor self) { if (Super is ActorState s) s.SetInitialState(self); else self.Global_SetInitialState(); }
        }

        // Dispatchers -------------------------------------------------------------------------------------
        // Probe events (UE1 names NAME_PROBEMIN..MAX: Spawned .. EncroachedBy, Tick, Expired ...) are skipped while
        // Disable()d: UObject::ProcessInternal (Core.dll!0x43190) checks IsProbing for every script call, so a disabled
        // probe ignores script calls (A.Trigger(...)) as well as engine events.
        ActorState AS => (ActorState)StateNode;
        public void BeginState() => AS.BeginState(this);
        public void EndState() => AS.EndState(this);
        /// <summary>UnrealScript event Tick (the engine's per-frame update is <see cref="TickActor"/>).</summary>
        public void Tick(float DeltaTime) => AS.Tick(this, DeltaTime);
        public void Timer() { if (IsProbing("Timer")) AS.Timer(this); }
        // Not the original (co-op, owner 2026-11-12): a party volume holds a player's touch until the party is present (CoopRules.cs).
        public void Touch(Actor Other)
        {
            // UE2 triggers first check touch direction and their first-touch rule in Ue2Touch.
            if (IsProbing("Touch") && (XLevel == null || (XLevel.IsUE2 && this is Trigger) || XLevel.CoopTouchGate(this, Other))) AS.Touch(this, Other);
        }
        public void UnTouch(Actor Other) { if (IsProbing("UnTouch")) AS.UnTouch(this, Other); }
        public void PostTouch(Actor Other) => AS.PostTouch(this, Other);
        public void Bump(Actor Other) { if (IsProbing("Bump")) AS.Bump(this, Other); }
        public void HitWall(Vector HitNormal, Actor Wall) { if (IsProbing("HitWall")) AS.HitWall(this, HitNormal, Wall); }
        public void Falling() { if (IsProbing("Falling")) AS.Falling(this); }
        public void Landed(Vector HitNormal) { if (IsProbing("Landed")) AS.Landed(this, HitNormal); }
        public void ZoneChange(ZoneInfo NewZone) { if (IsProbing("ZoneChange")) AS.ZoneChange(this, NewZone); }
        public void Trigger(Actor Other, Pawn EventInstigator) { if (IsProbing("Trigger")) AS.Trigger(this, Other, EventInstigator); }
        public void UnTrigger(Actor Other, Pawn EventInstigator) { if (IsProbing("UnTrigger")) AS.UnTrigger(this, Other, EventInstigator); }
        public void BeginEvent() => AS.BeginEvent(this);
        public void EndEvent() => AS.EndEvent(this);
        public void BaseChange() { if (IsProbing("BaseChange")) AS.BaseChange(this); }
        public void Attach(Actor Other) { if (IsProbing("Attach")) AS.Attach(this, Other); }
        public void Detach(Actor Other) { if (IsProbing("Detach")) AS.Detach(this, Other); }
        public void AnimEnd() { if (IsProbing("AnimEnd")) AS.AnimEnd(this); }
        public void Expired() { if (IsProbing("Expired")) AS.Expired(this); }
        public void Destroyed() { if (IsProbing("Destroyed")) AS.Destroyed(this); }
        public void Spawned() { if (IsProbing("Spawned")) AS.Spawned(this); }
        /// <summary>
        /// Native per-class initialisation of a freshly spawned actor (ULevel::SpawnActor, after placement, before the
        /// Spawned event); nothing by default. Not called for actors loaded with the level.
        /// </summary>
        public virtual void NativeSpawned() { }
        public void GainedChild(Actor Other) { if (IsProbing("GainedChild")) AS.GainedChild(this, Other); }
        public void LostChild(Actor Other) { if (IsProbing("LostChild")) AS.LostChild(this, Other); }
        public bool EncroachingOn(Actor Other) => IsProbing("EncroachingOn") && AS.EncroachingOn(this, Other);
        public void EncroachedBy(Actor Other) { if (IsProbing("EncroachedBy")) AS.EncroachedBy(this, Other); }
        public void FinishedInterpolation(Actor Other) => AS.FinishedInterpolation(this, Other);
        public void EndedRotation() { if (IsProbing("EndedRotation")) AS.EndedRotation(this); }
        public void FellOutOfWorld() => AS.FellOutOfWorld(this);
        public void KilledBy(Pawn EventInstigator) => AS.KilledBy(this, EventInstigator);
        public void TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) => AS.TakeDamage(this, Damage, EventInstigator, HitLocation, Momentum, DamageType);
        public void PreBeginPlay() => AS.PreBeginPlay(this);
        public void BeginPlay() => AS.BeginPlay(this);
        public void PostBeginPlay() => AS.PostBeginPlay(this);
        public void SetInitialState() => AS.SetInitialState(this);

        // Global bodies (Engine.Actor defaults) ------------------------------------------------------------
        public virtual void Global_BeginState() { }
        public virtual void Global_EndState() { }
        public virtual void Global_Tick(float DeltaTime) { }
        public virtual void Global_Timer() { }
        public virtual void Global_Touch(Actor Other) { }
        public virtual void Global_UnTouch(Actor Other) { }
        public virtual void Global_PostTouch(Actor Other) { }
        public virtual void Global_Bump(Actor Other) { }
        public virtual void Global_HitWall(Vector HitNormal, Actor Wall) { }
        public virtual void Global_Falling() { }
        public virtual void Global_Landed(Vector HitNormal) { }
        public virtual void Global_ZoneChange(ZoneInfo NewZone) { }
        public virtual void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (XLevel?.IsUE2 == true) XLevel.TriggerUe2Material(ObjectName);
        }
        public virtual void Global_UnTrigger(Actor Other, Pawn EventInstigator) { }
        public virtual void Global_BeginEvent() { }
        public virtual void Global_EndEvent() { }
        public virtual void Global_BaseChange() { }
        public virtual void Global_Attach(Actor Other) { }
        public virtual void Global_Detach(Actor Other) { }
        public virtual void Global_AnimEnd() { }
        public virtual void Global_Expired() { }
        public virtual void Global_Destroyed() { }
        public virtual void Global_Spawned() { }
        public virtual void Global_GainedChild(Actor Other) { }
        public virtual void Global_LostChild(Actor Other) { }
        public virtual bool Global_EncroachingOn(Actor Other) => false;
        public virtual void Global_EncroachedBy(Actor Other) { }
        public virtual void Global_FinishedInterpolation(Actor Other) { }
        public virtual void Global_EndedRotation() { }
        /// <summary>Engine.Actor.FellOutOfWorld: SetPhysics(PHYS_None); Destroy().</summary>
        public virtual void Global_FellOutOfWorld() { SetPhysics(EPhysics.PHYS_None); Destroy(); }
        public virtual void Global_KilledBy(Pawn EventInstigator) { }
        public virtual void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }
        /// <summary>Engine.Actor.PreBeginPlay: destroy if OddsOfAppearing fails (FRand &gt; OddsOfAppearing). **uncertain**: HP1 body not compared.</summary>
        public virtual void Global_PreBeginPlay() { }
        public virtual void Global_BeginPlay() { }
        public virtual void Global_PostBeginPlay() { }

        /// <summary>Engine.Actor.SetInitialState: bScriptInitialized = true; GotoState(InitialState or 'Auto').</summary>
        public virtual void Global_SetInitialState()
        {
            bScriptInitialized = true;
            if (!InitialState.IsNone) GotoState(InitialState);
            else GotoState("Auto");
        }
    }
}
