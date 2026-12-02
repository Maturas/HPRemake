namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Dispatcher (work/hp1/src/Engine/Dispatcher.uc): when triggered, triggers OutEvents[0..7] in order, each
    /// after its OutDelays[i] (a Sleep per set event — Sleep(0) still waits one tick); ignores triggers meanwhile.
    /// </summary>
    public partial class Dispatcher : Triggers
    {
        public Name[] OutEvents = new Name[8];
        public float[] OutDelays = new float[8];
        public int i;

        public Dispatcher() { Texture = "Engine.S_Dispatcher"; }

        // Engine.Dispatcher.Trigger
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            Instigator = EventInstigator;
            GotoState("Dispatch");
        }

        // Engine.Dispatcher state Dispatch
        [State]
        public class Dispatch : ActorState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Dispatcher)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Disable("Trigger");
                        self.i = 0;
                        goto case 100;
                    case 100: // for (i = 0; i < 8; i++) if (OutEvents[i] != '') { Sleep(OutDelays[i]); foreach ... }
                        while (self.i < self.OutEvents.Length && self.OutEvents[self.i].IsNone) self.i++;
                        if (self.i >= self.OutEvents.Length) { self.Enable("Trigger"); return Stop; }
                        self.Sleep(self.OutDelays[self.i]);
                        return 101;
                    case 101:
                        foreach (var t in self.AllActors<Actor>(self.OutEvents[self.i]))
                        {
                            self.Target = t;
                            t.Trigger(self, self.Instigator);
                        }
                        self.Target = null; // the iterator variable ends as None
                        self.i++;
                        return 100;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Engine.SpecialEvent (work/hp1/src/Engine/SpecialEvent.uc): reacts to a trigger according to its state
    /// (InitialState): message, damage, kill, sound, players' sound, ambient sound, player path.
    /// </summary>
    public partial class SpecialEvent : Triggers
    {
        public int Damage;
        public Name DamageType;
        public string DamageString = "";
        public ObjRef Sound;
        public string Message = "";
        public bool bBroadcast;
        public bool bPlayerViewRot;

        public SpecialEvent() { Texture = "Engine.S_SpecialEvent"; }

        // Engine.SpecialEvent.Trigger: the message (BroadcastMessage / EventInstigator.ClientMessage) as an event.
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bBroadcast) XLevel.Emit(new SimEvent(SimEventKind.Message, this, Message));
            else if (EventInstigator != null && Message.Length != 0) XLevel.Emit(new SimEvent(SimEventKind.Message, EventInstigator, Message));
        }

        // Engine.SpecialEvent state() DisplayMessage
        [State] public class DisplayMessage : ActorState { }

        // Engine.SpecialEvent state() DamageInstigator
        [State]
        public class DamageInstigator : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                // Level.Game.SpecialDamageString = DamageString (no GameInfo modelled)
                if (EventInstigator != null)
                    Other.TakeDamage(self.Damage, EventInstigator, EventInstigator.Location, Vector.Zero, self.DamageType);
            }
        }

        // Engine.SpecialEvent state() KillInstigator
        [State]
        public class KillInstigator : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                // EventInstigator.Died(None, DamageType, Location): Pawn.Died belongs to the game ports; called by name.
                if (EventInstigator != null)
                    EventInstigator.GetType().GetMethod("Died")?.Invoke(EventInstigator, new object[] { null, self.DamageType, EventInstigator.Location });
            }
        }

        // Engine.SpecialEvent state() PlaySoundEffect
        [State]
        public class PlaySoundEffect : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                self.PlaySound(self.Sound);
            }
        }

        // Engine.SpecialEvent state() PlayersPlaySoundEffect
        [State]
        public class PlayersPlaySoundEffect : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                foreach (var P in self.XLevel.PawnList())
                    if (P.bIsPlayer && P is PlayerPawn pp) pp.ClientPlaySound(self.Sound);
            }
        }

        // Engine.SpecialEvent state() PlayAmbientSoundEffect
        [State]
        public class PlayAmbientSoundEffect : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                if (EventInstigator != null) EventInstigator.AmbientSound = self.AmbientSound;
            }
        }

        /// <summary>
        /// Engine.SpecialEvent state() PlayerPath: puts the instigating player on the InterpolationPoint path with Tag
        /// = Event and Position 0. **Not complete**: PHYS_Interpolating is not ported (no HP1 level uses this state).
        /// </summary>
        [State]
        public class PlayerPath : ActorState
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (SpecialEvent)a;
                self.Global_Trigger(self, EventInstigator);
                if (EventInstigator == null || !EventInstigator.bIsPlayer) return;
                foreach (var ip in self.AllActors<Actor>(self.Event))
                {
                    if (!ip.IsA("InterpolationPoint")) continue;
                    var f = ip.GetType().GetField("Position");
                    if (f == null || !(f.GetValue(ip) is int pos) || pos != 0) continue;
                    EventInstigator.GotoState(Name.None);
                    EventInstigator.SetCollision(true, false, false);
                    EventInstigator.bCollideWorld = false;
                    EventInstigator.Target = ip;
                    EventInstigator.SetPhysics(EPhysics.PHYS_Interpolating);
                    EventInstigator.PhysRate = 1f;
                    EventInstigator.PhysAlpha = 0f;
                    EventInstigator.bInterpolating = true;
                    EventInstigator.AmbientSound = self.AmbientSound;
                }
            }
        }
    }

    /// <summary>Engine.Counter (work/hp1/src/Engine/Counter.uc): triggers its Event after NumToCount triggers.</summary>
    public partial class Counter : Triggers
    {
        public byte NumToCount = 2;
        public bool bShowMessage;
        public string CountMessage = "Only %i more to go...";
        public string CompleteMessage = "";
        public byte OriginalNum;

        // Engine.Counter.BeginPlay
        public override void Global_BeginPlay() => OriginalNum = NumToCount;

        // Engine.Counter.Reset
        public virtual void Reset() => NumToCount = OriginalNum;

        // Engine.Counter.Trigger
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (NumToCount == 0) return;
            if (--NumToCount == 0)
            {
                if (bShowMessage && CompleteMessage.Length != 0 && EventInstigator != null)
                    XLevel.Emit(new SimEvent(SimEventKind.Message, EventInstigator, CompleteMessage));
                if (!Event.IsNone)
                    foreach (var A in AllActors<Actor>(Event)) A.Trigger(Other, EventInstigator);
            }
            else if (bShowMessage && CountMessage.Length != 0 && EventInstigator != null)
            {
                string num;
                switch (NumToCount)
                {
                    case 1: num = "one"; break;
                    case 2: num = "two"; break;
                    case 3: num = "three"; break;
                    case 4: num = "four"; break;
                    case 5: num = "five"; break;
                    case 6: num = "six"; break;
                    default: num = NumToCount.ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                }
                XLevel.Emit(new SimEvent(SimEventKind.Message, EventInstigator, CountMessage.Replace("%i", num)));
            }
        }
    }

    /// <summary>Engine.RoundRobin (work/hp1/src/Engine/RoundRobin.uc): each trigger fires the next of OutEvents[16].</summary>
    public partial class RoundRobin : Triggers
    {
        public Name[] OutEvents = new Name[16];
        public bool bLoop;
        public int i;

        // Engine.RoundRobin.Trigger
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (OutEvents[i].IsNone) return;
            foreach (var A in AllActors<Actor>(OutEvents[i])) A.Trigger(this, EventInstigator);
            if (++i >= OutEvents.Length || OutEvents[i].IsNone)
            {
                if (bLoop) i = 0;
                else SetCollision(false, false, false);
            }
        }
    }

    /// <summary>
    /// Engine.MusicEvent (work/hp1/src/Engine/MusicEvent.uc, KW boost/once-only extensions): sets a player's song
    /// (PlayerPawn.ClientSetMusic → presentation event), boosts and fades its volume (state BoostTriggered), and for
    /// bPlayOnceOnly songs triggers TriggerToSendWhenDone when the player's song finished (state WaitForSongToFinish;
    /// PlayerPawn.bSongFinished is set by the simulation from the song length, see PlayerPawn.UpdateSong).
    /// </summary>
    public partial class MusicEvent : Triggers
    {
        public ObjRef Song;
        public byte SongSection;
        public byte CdTrack = 255;
        public byte Transition = MusicTransition.Fade;
        public bool bSilence;
        public bool bOnceOnly;
        public bool bAffectAllPlayers = true;
        public bool bDoBoost;
        public byte PercentMusicVolume = 100;
        public float BoostTime;
        public byte EndTransition = MusicTransition.Fade;
        public bool bPlayOnceOnly;
        public Name TriggerToSendWhenDone;
        public byte PrevPercentMusicVolume;
        public float TimeSoFar;
        public PlayerPawn P;
        public float MusicFade;

        // Engine.MusicEvent.BeginPlay
        public override void Global_BeginPlay()
        {
            if (Song.IsNone && !bSilence)
                if (!Level.bDisableDefaultSong) Song = Level.Song;
            if (bSilence)
            {
                SongSection = 255;
                CdTrack = 255;
            }
        }

        // Engine.MusicEvent.Trigger
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bAffectAllPlayers)
            {
                foreach (var A in XLevel.PawnList())
                    if (A is PlayerPawn PP)
                    {
                        P = PP;
                        SetMusic();
                        GotoTriggeredState(false);
                    }
            }
            else
            {
                P = EventInstigator as PlayerPawn;
                if (P == null) return;
                SetMusic();
                GotoTriggeredState(false);
            }
            if (bOnceOnly)
            {
                SetCollision(false, false, false);
                Disable("Trigger");
            }
        }

        // Engine.MusicEvent.CancelEvent
        public virtual void CancelEvent()
        {
            P?.ClientSetPercentMusicVolume(PrevPercentMusicVolume);
            GotoState("untriggered");
        }

        // Engine.MusicEvent.SetMusic
        public virtual void SetMusic()
        {
            if (P.currentMusicEvent != null) P.currentMusicEvent.CancelEvent();
            P.ClientSetMusic(Song, SongSection, CdTrack, Transition, bPlayOnceOnly);
            PrevPercentMusicVolume = P.PercentMusicVolume;
            P.currentMusicEvent = this;
        }

        // Engine.MusicEvent.GotoTriggeredState
        public virtual void GotoTriggeredState(bool bBoostDone)
        {
            if (bDoBoost && !bBoostDone)
            {
                TimeSoFar = 0f;
                P.ClientSetPercentMusicVolume(PercentMusicVolume);
                MusicFade = 1f;
                GotoState("BoostTriggered");
            }
            else if (bPlayOnceOnly && !TriggerToSendWhenDone.IsNone) GotoState("WaitForSongToFinish");
            else
            {
                if (P.currentMusicEvent == this) P.currentMusicEvent = null;
                GotoState("untriggered");
            }
        }

        // Engine.MusicEvent auto state untriggered
        [State(Name = "untriggered", Auto = true)]
        public class untriggered : ActorState { }

        // Engine.MusicEvent state BoostTriggered
        [State]
        public class BoostTriggered : ActorState
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (MusicEvent)a;
                self.TimeSoFar += DeltaTime;
                if (!(self.TimeSoFar > self.BoostTime)) return;
                switch (self.EndTransition)
                {
                    case MusicTransition.None:
                    case MusicTransition.Instant: self.MusicFade = 0f; break;
                    case MusicTransition.Fade: self.MusicFade -= DeltaTime * 1f; break;
                    case MusicTransition.FastFade: self.MusicFade -= DeltaTime * 3f; break;
                    case MusicTransition.SlowFade: self.MusicFade -= DeltaTime * 0.2f; break;
                }
                if (self.MusicFade < 0f) self.MusicFade = 0f;
                float musicVol = self.PercentMusicVolume - self.PrevPercentMusicVolume;
                musicVol *= self.MusicFade;
                musicVol += self.PrevPercentMusicVolume;
                self.P.ClientSetPercentMusicVolume((byte)UMath.Ftol(musicVol)); // float → byte: truncation
                if (self.MusicFade <= 0f) self.GotoTriggeredState(true);
            }
        }

        // Engine.MusicEvent state WaitForSongToFinish
        [State]
        public class WaitForSongToFinish : ActorState
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (MusicEvent)a;
                if (!self.P.bSongFinished) return;
                if (self.P.currentMusicEvent == self) self.P.currentMusicEvent = null;
                self.P.TriggerEvent(self.TriggerToSendWhenDone, null, null);
                if (self.Tag != self.TriggerToSendWhenDone) self.GotoState("untriggered");
            }
        }
    }
}
