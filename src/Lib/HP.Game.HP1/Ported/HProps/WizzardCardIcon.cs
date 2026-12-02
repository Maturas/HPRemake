using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.WizzardCardIcon (work/hp1/src/HProps/WizzardCardIcon.uc), the collectable Famous Wizard card
    /// (25 subclasses WC* set its WizardName and ID). Spawned (HPBase.SpawnThingy) it falls, spins and bounces
    /// (bouncing) until a bounce no longer moves it (wait); placed it starts in wait. Harry touching it in wait
    /// collects it (baseHarry.addcard, Harry state PickingUpWizardCard, camera RotateAroundHarry); the card rises
    /// fHeight in fTimeToTargetPoint s with an accelerating spin, waits fTimeToWait s, bursts and is destroyed.
    /// Sound paths are the compiled import paths of HProps.u (docs/specs/hp1-magic.md §7).
    /// </summary>
    public partial class WizzardCardIcon
    {
        /// <summary>HProps.WizzardCardIcon.PreBeginPlay: Super.</summary>
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>
        /// HProps.WizzardCardIcon.Spawned: fall, bounce; the appear sound on SLOT_Talk and the spin loop; the burst and
        /// flash particle systems; state bouncing.
        /// </summary>
        public override void Global_Spawned()
        {
            SetPhysics(EPhysics.PHYS_Falling);
            bBouncingState = true;
            PlaySound("HPSounds.magic_sfx.pickup_wizardcard", SoundSlot.Talk);
            PlaySound("HPSounds.magic_sfx.pickups.wizardcard_rotate");
            Spawn(typeof(WizCard_Explo), null, default, Location);
            Spawn(typeof(Spawn_flash_1), null, default, Location);
            GotoState("bouncing");
        }

        /// <summary>HProps.WizzardCardIcon.PostBeginPlay: Super (the log line is not modelled).</summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>state HProps.WizzardCardIcon.Rising: collected; rise, spin up, wait, burst.</summary>
        public partial class Rising
        {
            /// <summary>
            /// HProps.WizzardCardIcon.Rising.BeginState: remember the start, no collision or physics, the spin loop
            /// replaced by the collect sound, a WizCardSpin trail attached (PHYS_Trailer, owned by the card;
            /// AttachToOwner is the KW native that makes the trail follow — PHYS_Trailer here).
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (WizzardCardIcon)a;
                self.StartPoint = self.Location;
                self.fStartTimeToTargetPoint = self.fTimeToTargetPoint;
                self.bCollideWorld = false;
                self.SetCollision(false, false, false);
                self.SetPhysics(EPhysics.PHYS_None);
                self.StopSound("HPSounds.magic_sfx.pickups.wizardcard_rotate");
                self.PlaySound("HPSounds.magic_sfx.pickups.pickup_wizardcard2");
                self.SpinFX = (WizCardSpin)self.Spawn(typeof(WizCardSpin), null, default, self.Location);
                if (self.SpinFX != null)
                {
                    self.SpinFX.SetPhysics(EPhysics.PHYS_Trailer);
                    self.SpinFX.SetOwner(self);
                }
            }

            /// <summary>
            /// HProps.WizzardCardIcon.Rising.Tick: rise linearly to fHeight over fTimeToTargetPoint, then wait
            /// fTimeToWait, then the burst (WizCard_explo2), the trail shuts down, destroyed; the yaw speed grows
            /// with the rise fraction up to 200000/s.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (WizzardCardIcon)a;
                if (self.fTimeToTargetPoint > 0f)
                {
                    self.fTimeToTargetPoint -= DeltaTime;
                    float NewHeight = self.fHeight * (self.fStartTimeToTargetPoint - self.fTimeToTargetPoint) / self.fStartTimeToTargetPoint;
                    Vector NewTargetPoint = self.StartPoint;
                    NewTargetPoint.Z = NewTargetPoint.Z + NewHeight;
                    self.SetLocation(NewTargetPoint);
                }
                else if (self.fTimeToWait > 0f)
                {
                    self.fTimeToWait -= DeltaTime;
                }
                else
                {
                    self.Spawn(typeof(WizCard_Explo2), null, default, self.Location);
                    self.SpinFX?.Shutdown();
                    self.Destroy();
                }
                if (self.bDeleteMe) return;   // a destroyed actor's function still finishes in UE1; the rotation is moot
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = Int(self.NewRot.Yaw + (200000f * DeltaTime * (self.fStartTimeToTargetPoint - self.fTimeToTargetPoint) / self.fStartTimeToTargetPoint));
                self.SetRotation(self.NewRot);
            }
        }

        /// <summary>state HProps.WizzardCardIcon.bouncing: spawned, falling with bounces.</summary>
        public partial class bouncing
        {
            /// <summary>
            /// HProps.WizzardCardIcon.bouncing.HitWall: halve and mirror the velocity; a bounce that left the card where
            /// the last one did (&lt; 0.1) settles it (wait).
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (WizzardCardIcon)a;
                self.Velocity = self.Velocity * 0.5f;
                self.Velocity = self.Velocity - HitNormal * (2f * Dot(self.Velocity, HitNormal));   // MirrorVectorByNormal
                if (VSize(self.PreviousLocation - self.Location) < 0.1f) self.GotoState("wait");
                self.PreviousLocation = self.Location;
            }

            /// <summary>HProps.WizzardCardIcon.bouncing.Tick: spin 50000 yaw/s (int truncation of the sum).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (WizzardCardIcon)a;
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = Int(self.NewRot.Yaw + 50000f * DeltaTime);
                self.SetRotation(self.NewRot);
            }

            /// <summary>HProps.WizzardCardIcon.bouncing.Touch: a Harry knocks it back at half speed.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (WizzardCardIcon)a;
                if (Other.IsA("baseharry"))
                {
                    self.Velocity = self.Velocity * 0.5f;
                    self.Velocity = -self.Velocity;
                }
            }
        }

        /// <summary>auto state HProps.WizzardCardIcon.wait: lying, spinning, collectable.</summary>
        public partial class Wait
        {
            /// <summary>HProps.WizzardCardIcon.wait.HitWall: nothing.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) { }

            /// <summary>
            /// HProps.WizzardCardIcon.wait.Touch: a broom Harry just collects it (destroyed); any other Harry collects
            /// it (addcard), remembers his state, faces the card, plays the pick-up (Harry.PickingUpWizardCard), and the
            /// card rises. Any baseHarry — every co-op Harry, as in the original.
            /// </summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (WizzardCardIcon)a;
                var harry = Other as baseHarry;
                if (Other.IsA("broomharry"))
                {
                    harry?.addcard(self.ID);
                    self.Destroy();
                }
                else if (harry != null)
                {
                    harry.addcard(self.ID);
                    harry.SaveStateName();
                    harry.DesiredRotation = ToRotator(self.Location - harry.Location);
                    harry.GotoState("PickingUpWizardCard");
                    self.GotoState("Rising");
                }
            }

            /// <summary>HProps.WizzardCardIcon.wait.Tick: a freshly spawned card starts bouncing; spin 50000 yaw/s.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (WizzardCardIcon)a;
                if (self.bBouncingState)
                {
                    self.bBouncingState = false;
                    self.GotoState("bouncing");
                }
                self.NewRot = self.Rotation;
                self.NewRot.Yaw = Int(self.NewRot.Yaw + 50000f * DeltaTime);
                self.SetRotation(self.NewRot);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1f);
                return 0;
            }
        }
    }

    // The 25 cards: HProps.WC<Name>.PostBeginPlay sets the card's name and ID, then Super.PostBeginPlay.
    /// <summary>Hand port of HProps.WCAgrippa: PostBeginPlay names the card.</summary>
    public partial class WCAgrippa
    {
        /// <summary>HProps.WCAgrippa.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Cornelius Agrippa"; ID = 2; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCBott: PostBeginPlay names the card.</summary>
    public partial class WCBott
    {
        /// <summary>HProps.WCBott.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Bertie Bott"; ID = 69; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCDumbldore: PostBeginPlay names the card.</summary>
    public partial class WCDumbldore
    {
        /// <summary>HProps.WCDumbldore.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Albus Dumbledore"; ID = 101; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCFay: PostBeginPlay names the card.</summary>
    public partial class WCFay
    {
        /// <summary>HProps.WCFay.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Morgan le Fay"; ID = 17; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCGriffindor: PostBeginPlay names the card.</summary>
    public partial class WCGriffindor
    {
        /// <summary>HProps.WCGriffindor.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Godric Griffindor"; ID = 41; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCHerpo: PostBeginPlay names the card.</summary>
    public partial class WCHerpo
    {
        /// <summary>HProps.WCHerpo.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Herpo!"; ID = 11; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCHufflepuff: PostBeginPlay names the card.</summary>
    public partial class WCHufflepuff
    {
        /// <summary>HProps.WCHufflepuff.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Helga Hufflepuff"; ID = 72; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCKetteridge: PostBeginPlay names the card.</summary>
    public partial class WCKetteridge
    {
        /// <summary>HProps.WCKetteridge.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Elladora Ketteridge"; ID = 49; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCMerlin: PostBeginPlay names the card.</summary>
    public partial class WCMerlin
    {
        /// <summary>HProps.WCMerlin.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Merlin"; ID = 1; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCMuldoon: PostBeginPlay names the card.</summary>
    public partial class WCMuldoon
    {
        /// <summary>HProps.WCMuldoon.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Burdock Muldoon"; ID = 10; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCOddball: PostBeginPlay names the card.</summary>
    public partial class WCOddball
    {
        /// <summary>HProps.WCOddball.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Ulric the Oddball"; ID = 18; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCOllerton: PostBeginPlay names the card.</summary>
    public partial class WCOllerton
    {
        /// <summary>HProps.WCOllerton.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Gifford Ollerton"; ID = 57; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCPlumpton: PostBeginPlay names the card.</summary>
    public partial class WCPlumpton
    {
        /// <summary>HProps.WCPlumpton.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Roderic Plumpton"; ID = 83; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCPotter: PostBeginPlay names the card.</summary>
    public partial class WCPotter
    {
        /// <summary>HProps.WCPotter.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Harry Potter"; ID = 100; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCRavenclaw: PostBeginPlay names the card.</summary>
    public partial class WCRavenclaw
    {
        /// <summary>HProps.WCRavenclaw.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Rowena Ravenclaw"; ID = 82; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCScamander: PostBeginPlay names the card.</summary>
    public partial class WCScamander
    {
        /// <summary>HProps.WCScamander.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Newt Scamander"; ID = 19; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCShimpling: PostBeginPlay names the card.</summary>
    public partial class WCShimpling
    {
        /// <summary>HProps.WCShimpling.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Derwent Shimpling"; ID = 8; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCSlytherin: PostBeginPlay names the card.</summary>
    public partial class WCSlytherin
    {
        /// <summary>HProps.WCSlytherin.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Salazar Slytherin"; ID = 48; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCStroulger: PostBeginPlay names the card.</summary>
    public partial class WCStroulger
    {
        /// <summary>HProps.WCStroulger.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Edgar Stroulger"; ID = 47; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCToke: PostBeginPlay names the card.</summary>
    public partial class WCToke
    {
        /// <summary>HProps.WCToke.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Tilly Toke"; ID = 28; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCVablatsky: PostBeginPlay names the card.</summary>
    public partial class WCVablatsky
    {
        /// <summary>HProps.WCVablatsky.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Cassandra Vablatsky"; ID = 37; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCWaffling: PostBeginPlay names the card.</summary>
    public partial class WCWaffling
    {
        /// <summary>HProps.WCWaffling.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Adalbert Waffling"; ID = 24; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCWildsmith: PostBeginPlay names the card.</summary>
    public partial class WCWildsmith
    {
        /// <summary>HProps.WCWildsmith.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Ignatia Wildsmith"; ID = 62; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCWoodcroft: PostBeginPlay names the card.</summary>
    public partial class WCWoodcroft
    {
        /// <summary>HProps.WCWoodcroft.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Hengist of Woodcroft"; ID = 96; base.Global_PostBeginPlay(); }
    }
    /// <summary>Hand port of HProps.WCWright: PostBeginPlay names the card.</summary>
    public partial class WCWright
    {
        /// <summary>HProps.WCWright.PostBeginPlay: WizardName, ID, then Super.</summary>
        public override void Global_PostBeginPlay() { WizardName = "Bowman Wright"; ID = 35; base.Global_PostBeginPlay(); }
    }
}
