using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.HPawn (work/hp2/src/hgame/HPawn.uc), the base of HP2's characters, props-with-AI and cameras:
    /// set-up, the cut-scene commands (Capture/Release/FlyTo/MatchRot/FadeTo/GotoState/...), FlyTo through a
    /// FlyToController, PlayDialog, the ease curves, patrol start-up. Spells, throwing, patrol-point walking and leading are
    /// later chunks (stubs).
    /// </summary>
    public partial class HPawn
    {
        /// <summary>hgame.HPawn.PreBeginPlay: PlayerHarry, desired yaw, shadow, attached particles.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
            DesiredRotation.Yaw = Rotation.Yaw;
            if (ShadowClass != null) Shadow = Spawn(ShadowClass, this);
            CreateAttachedParticleFX();
        }

        /// <summary>hgame.HPawn.PostBeginPlay: CutName defaults to the object name; the level's BaseCam.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Engine.EyeBlinks.PawnPostBeginPlay(this);   // Engine.Pawn.PostBeginPlay (H2.5)
            if (string.IsNullOrEmpty(CutName)) CutName = ObjectName.ToString();
            foreach (var c in AllActors<BaseCam>()) { Camera = c; break; }
        }

        /// <summary>
        /// hgame.HPawn.CreateAttachedParticleFX: each attached particle class spawned at the pawn (+ offset), owned by it,
        /// facing its class default rotation, trailing it (PHYS_Trailer; with an offset as PrePivot). Owner feedback L22
        /// (2026-11-14): the final challenge star's GoldstarFinal sparkle was missing.
        /// </summary>
        public virtual void CreateAttachedParticleFX()
        {
            for (int I = 0; I < 2; I++)
            {
                if (attachedParticleClass[I] == null) continue;
                attachedParticleFX[I] = FancySpawn(attachedParticleClass[I], this, default, Location + attachedParticleOffset[I]) as Engine.ParticleFX;
                var fx = attachedParticleFX[I];
                if (fx == null) continue;   // Accessed None in the original
                fx.SetRotation(((Actor)System.Activator.CreateInstance(attachedParticleClass[I])).Rotation);
                fx.SetPhysics(EPhysics.PHYS_Trailer);
                if (attachedParticleOffset[I] != Vector.Zero)
                {
                    fx.bTrailerPrePivot = true;
                    fx.PrePivot = attachedParticleOffset[I];
                }
            }
        }

        /// <summary>hgame.HPawn.killAttachedParticleFX: emission off; destroyed now (Time 0) or after Time seconds.</summary>
        public virtual void killAttachedParticleFX(float Time)
        {
            for (int I = 0; I < 2; I++)
            {
                var fx = attachedParticleFX[I];
                if (fx == null) continue;
                fx.ParticlesPerSec.Base = 0f;
                fx.Lifetime.Base = 0f;
                if (Time == 0f) fx.Destroy();
                else fx.LifeSpan = Time;
            }
        }

        /// <summary>hgame.HPawn.TakeDamage: zone pain destroys (unless ignored).</summary>
        public override void Global_TakeDamage(int Damage, Pawn InstigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (DamageType == "ZonePain" && !bIgnoreZonePainDamage) Destroy();
        }

        /// <summary>hgame.HPawn.PawnCantStandOnMe.</summary>
        public virtual bool PawnCantStandOnMe() => bCantStandOnMe;

        /// <summary>hgame.HPawn.OnResolveGameState: out of the GState → hidden and not colliding.</summary>
        public override void Global_OnResolveGameState()
        {
            if (!bInCurrentGameState)
            {
                bHidden = true;
                SetCollision(false, false, false);
            }
        }

        /// <summary>hgame.HPawn.ShouldPlayIdleOnRelease (true; patrol states say false).</summary>
        public override bool Global_ShouldPlayIdleOnRelease() => true;

        /// <summary>hgame.HPawn.Destroyed: shut attached particles down, drop the FlyTo controller.</summary>
        public override void Global_Destroyed()
        {
            for (int i = 0; i < 2; i++) attachedParticleFX[i]?.Destroy();
            _FlyToController?.Destroy();
            base.Global_Destroyed();
        }

        /// <summary>hgame.HPawn.PawnHearHarryNoise (empty).</summary>
        public virtual void Global_PawnHearHarryNoise() { }

        /// <summary>hgame.HPawn.Tick: once a second a despawnable, despawned pawn the camera cannot see is destroyed.</summary>
        public override void Global_Tick(float dtime)
        {
            base.Global_Tick(dtime);
            if (ThrowHole != null) ThrowHoleStep(dtime);
            fCurrTime += dtime;
            if (fCurrTime < 1.0f) return;
            fCurrTime = 0f;
            if (bDespawnable && bDespawned && Camera != null && !Camera.CameraCanSeeYou(Location)) Destroy();
        }

        /// <summary>L59 (FB1119, not the original; <see cref="Despawner.SuckIn"/>): the hole an accurate throw aimed at, its
        /// target point, seconds since the throw.</summary>
        public Despawner ThrowHole;
        public Vector ThrowHoleSpot;
        public float ThrowHoleTime;

        void ThrowHoleStep(float dtime)
        {
            ThrowHoleTime += dtime;
            if (bDeleteMe || bDespawned || ThrowHole.bDeleteMe || Owner is harry || ThrowHoleTime > 2.5f) { ThrowHole = null; return; }
            // Stalled: landed, or stopped against the wall (the lob's horizontal speed gone) while still falling.
            bool stalled = Physics != EPhysics.PHYS_Falling || (ThrowHoleTime > 0.05f && Velocity.X * Velocity.X + Velocity.Y * Velocity.Y < 40f * 40f);
            if (!stalled) return;
            var hole = ThrowHole;
            ThrowHole = null;
            float dx = Location.X - ThrowHoleSpot.X, dy = Location.Y - ThrowHoleSpot.Y, dz = Location.Z - ThrowHoleSpot.Z;
            if (dx * dx + dy * dy + dz * dz <= Despawner.SuckRadius * Despawner.SuckRadius) hole.SuckIn(this);
        }

        /// <summary>hgame.HPawn.AttachActorToWeaponBone.</summary>
        public override void AttachActorToWeaponBone(Actor A)
        {
            ActorToLinkToWeapBone = A;
            A.SetPhysics(EPhysics.PHYS_None);
        }

        /// <summary>hgame.HPawn.UnAttachActorFromWeaponBone.</summary>
        public override void UnAttachActorFromWeaponBone() => ActorToLinkToWeapBone = null;

        /// <summary>hgame.HPawn.DestroyControllers: also stop a FlyTo.</summary>
        public override void DestroyControllers()
        {
            _FlyToController?.DisableController();
            base.DestroyControllers();
        }

        /// <summary>hgame.HPawn.GlobalCutBypass: a running FlyTo jumps to its end and cues.</summary>
        public override void GlobalCutBypass()
        {
            base.GlobalCutBypass();
            if (_FlyToController != null && _FlyToController.bEnabled)
            {
                SetLocation2(_FlyToController.GetVDest());
                DoCutCueNotify();
                _FlyToController.DisableController();
            }
        }

        public virtual void Global_patrolPlayRunAnim() => LoopAnim(RunAnimName, fPatrolAnimRate, 0.75f);
        public virtual void patrolPlayWalkAnim() => LoopAnim(WalkAnimName, fPatrolAnimRate, 0.75f);

        // ---- FlyTo ----

        /// <summary>hgame.HPawn.DoFlyTo: fly to a point.</summary>
        public virtual void DoFlyTo(Vector DestLoc, enumMoveType MoveType, float TimeSpan)
        {
            DoFlyToSetup();
            aFlyToActor = null;
            eFlyMoveType = MoveType;
            vFlyToStart = Location;
            vFlyToDest = DestLoc;
            fFlyToTimeSpan = TimeSpan;
            fFlyToTime = 0f;
        }

        /// <summary>hgame.HPawn.DoFlyTo_Actor: fly to an actor (+offset), optionally staying locked on it.</summary>
        public virtual void DoFlyTo_Actor(Actor A, Vector vOffset, enumMoveType MoveType, float TimeSpan, bool bFixedToChar, bool bStayLockedToActor)
        {
            DoFlyToSetup();
            aFlyToActor = A;
            bFlyToFixedToDestActor = bFixedToChar;
            bFlyToStayLockedToActor = bStayLockedToActor;
            eFlyMoveType = MoveType;
            vFlyToStart = Location;
            vFlyToDest = A.Location;
            vFlyToDestOffset = vOffset;
            fFlyToTimeSpan = TimeSpan;
            fFlyToTime = 0f;
            if (_FlyToController != null) _FlyToController.TickParent = A;
        }

        /// <summary>hgame.HPawn.DoFlyToSetup: the controller (spawned once, FancySpawn), ticking before this pawn.</summary>
        public virtual void DoFlyToSetup()
        {
            if (_FlyToController == null)
            {
                _FlyToController = FancySpawn(typeof(FlyToController), this) as FlyToController;
                _FlyToController?.SetOwner(this);
            }
            TickParent = _FlyToController;
            _FlyToController?.EnableController();
        }

        /// <summary>hgame.HPawn.OnFlyToDone.</summary>
        public virtual void OnFlyToDone()
        {
            OnEvent("ActionDone");
            DoCutCueNotify();
        }

        public override void Global_OnEvent(Name EventName) { }

        // ---- cut commands ----

        /// <summary>
        /// hgame.HPawn.CutCommand: Capture (stop, idle anim at a random rate and frame — two RNG draws), Release (idle if
        /// wanted, drop controllers), Say, FlyTo, FlyToUnLocked (and its aliases), MatchRot, LeadActor, EaseBetweenLinearness,
        /// SetOnPatrolPointPath, GotoState, (In)VisibleInSoftware, FadeTo, CastSpell; else Pawn's.
        /// </summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                Acceleration = Vector.Zero;
                Velocity = Vector.Zero;
                if (HasAnim(IdleAnimName))
                {
                    LoopAnim(IdleAnimName, RandRange(0.8f, 1.2f), 0.75f);
                    AnimFrame = RandRange(0f, 0.7f);
                }
                return true;
            }
            if (EqI(c, "Release"))
            {
                if (ShouldPlayIdleOnRelease()) LoopAnim(IdleAnimName, 1.0f, 0.75f);
                DestroyControllers();
                return true;
            }
            if (EqI(c, "Say")) return CutCommand_Say(Command, cue, bFastFlag);
            if (EqI(c, "FlyTo")) return CutCommand_FlyTo(Command, cue, bFastFlag);
            if (EqI(c, "FlyToUnLocked") || EqI(c, "FrayUnlocked") || EqI(c, "Funckled") || EqI(c, "Fuct"))
            {
                // The original disables the controller and falls through to Super.CutCommand with this word (an error
                // that cues).
                _FlyToController?.DisableController();
            }
            else if (EqI(c, "MatchRot")) return CutCommand_MatchRot(Command, cue, bFastFlag);
            else if (EqI(c, "LeadActor")) return CutCommand_LeadActor(Command, cue, bFastFlag);
            else if (EqI(c, "EaseBetweenLinearness"))
            {
                fEaseBetweenLinearness = ToFloat(ParseDelimitedString(Command, " ", 2, false));
                return true;
            }
            else if (EqI(c, "SetOnPatrolPointPath")) return CutCommand_SetOnPatrolPointPath(Command, cue, bFastFlag);
            else if (EqI(c, "GotoState"))
            {
                GotoState(ToName(ParseDelimitedString(Command, " ", 2, false)));
                CutCue(cue);
                return true;
            }
            else if (EqI(c, "VisibleInSoftware")) { bRelevantInSoftwareRenderer = true; CutCue(cue); return true; }
            else if (EqI(c, "InVisibleInSoftware")) { bRelevantInSoftwareRenderer = false; CutCue(cue); return true; }
            else if (EqI(c, "FadeTo")) return CutCommand_FadeTo(Command, cue, bFastFlag);
            else if (EqI(c, "CastSpell")) return CutCommand_CastSpell(Command, cue, bFastFlag);
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.HPawn.CutCommand_CastSpell: launch a cutscene spell at the named actor and cue immediately.</summary>
        public virtual bool CutCommand_CastSpell(string Command, string cue = "", bool bFastFlag = false)
        {
            string targetName = "", spellName = "";
            for (int i = 1; i < 4; i++)
            {
                string argument = ParseDelimitedString(Command, " ", i, false);
                if (EqI(Left(argument, 12), "SpellTarget=")) targetName = Mid(argument, 12);
                else if (EqI(Left(argument, 10), "SpellName=")) spellName = Mid(argument, 10);
                else if (argument == "") break;
            }

            if (targetName == "")
            {
                CutErrorString = "CastSpell Command is Missing SpellTarget paramater";
                CutNotifyActor?.CutCue(cue);
                return false;
            }

            Actor target = null;
            Name objectName = ToName(targetName);
            foreach (var actor in AllActors<Actor>())
            {
                if (actor.ObjectName != objectName && actor.CutName != targetName) continue;
                target = actor;
                break;
            }
            if (target == null)
            {
                CutErrorString = "Could not find Actor in level with name: " + targetName;
                CutNotifyActor?.CutCue(cue);
                return false;
            }

            var spellClass = (PlayerHarry?.Weapon as baseWand)?.GetClassFromSpellName(spellName);
            var spell = SpawnSpell(spellClass, target);
            if (spell == null)
            {
                CutErrorString = $"Could not Cast spell on target:{target.ObjectName} using spellName:{spellName}";
                CutNotifyActor?.CutCue(cue);
                return false;
            }

            spell.SetLocation(Location + new Vector(0f, 0f, EyeHeight));
            if (Weapon is baseWand wand) spell.SetLocation(wand.GetWandEndPoint());
            CutNotifyActor?.CutCue(cue);
            return true;
        }

        /// <summary>hgame.HPawn.CutCommand_FadeTo: Opacity= (0.5) Time= (1) through a FadeActorController (cues at the end).</summary>
        public virtual bool CutCommand_FadeTo(string Command, string cue = "", bool bFastFlag = false)
        {
            float fTime = 1.0f, fOpacity = 0.5f;
            for (int i = 1; i < 4; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (EqI(Left(s, 8), "Opacity=")) fOpacity = ToFloat(Mid(s, 8));
                else if (EqI(Left(s, 5), "Time=")) fTime = ToFloat(Mid(s, 5));
                else if (s == "") break;
            }
            if (bFastFlag) fTime = 0f;
            var fa = Spawn<FadeActorController>();
            fa?.Init(this, fOpacity, fTime, cue);
            return true;
        }

        /// <summary>hgame.HPawn.CutCommand_MatchRot: turn (rotating physics if none) to an actor's rotation or an
        /// InterpolationPoint's start tangent; cue at once.</summary>
        public virtual bool CutCommand_MatchRot(string Command, string cue = "", bool bFastFlag = false)
        {
            string s = ParseDelimitedString(Command, " ", 2, false);
            var a = FindByCutName(s);
            if (a == null)
            {
                CutErrorString = "No Actor with ObjectName '" + s + "'";
                CutNotifyActor?.CutCue(cue);
                return false;
            }
            Rotator R = a is Engine.InterpolationPoint ip ? ip.StartControlPoint.Rotation() : a.Rotation;
            DesiredRotation = R;
            if (Physics == EPhysics.PHYS_None) SetPhysics(EPhysics.PHYS_Rotating);
            bRotateToDesired = true;
            bFixedRotationDir = false;
            if (bFastFlag) SetRotation(R);
            CutNotifyActor?.CutCue(cue);
            return true;
        }

        /// <summary>
        /// hgame.HPawn.CutCommand_FlyTo: FlyTo &lt;CutName&gt; [Snap|Linear|EaseFrom|EaseTo|EaseBetween] [Relative|Fixed]
        /// [x= y= z=] [time=|speed=] [StayLocked]. Without a time it snaps (cue at once); else the controller flies and cues
        /// at the end. The offset turns with the target's rotation unless Fixed.
        /// </summary>
        public virtual bool CutCommand_FlyTo(string Command, string cue = "", bool bFastFlag = false)
        {
            bool bFixedToChar = true, bRelativeJustForInit = true, bStayLocked = false, bTimeSupplied = false, bCalcTimeFromSpeed = false;
            var MoveType = enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO;
            float t = 0f, speed = 0f;
            Vector V = Vector.Zero;
            string sCutName = ParseDelimitedString(Command, " ", 2, false);
            DestroyControllers();
            var a = FindByCutName(sCutName);
            if (a == null)
            {
                CutErrorString = "FlyTo: No Actor with CutName '" + sCutName + "'";
                CutNotifyActor?.CutCue(cue);
                return false;
            }
            if (bFastFlag)
            {
                SetLocation(a.Location);
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            for (int i = 3; i < 15; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(s, "Snap")) MoveType = enumMoveType.MOVE_SNAP;
                else if (EqI(s, "Linear") || EqI(s, "l")) MoveType = enumMoveType.MOVE_TYPE_LINEAR;
                else if (EqI(s, "EaseFrom") || EqI(s, "ef")) MoveType = enumMoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo") || EqI(s, "et")) MoveType = enumMoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                else if (EqI(s, "Relative") || EqI(s, "Rel")) bFixedToChar = false;
                else if (EqI(s, "Fixed")) bRelativeJustForInit = false;
                else if (EqI(Left(s, 2), "x=")) V.X = ToFloat(Mid(s, 2));
                else if (EqI(Left(s, 2), "y=")) V.Y = ToFloat(Mid(s, 2));
                else if (EqI(Left(s, 2), "z=")) V.Z = ToFloat(Mid(s, 2));
                else if (EqI(Left(s, 5), "time=")) { t = ToFloat(Mid(s, 5)); bTimeSupplied = true; }
                else if (EqI(Left(s, 6), "speed=")) { speed = ToFloat(Mid(s, 6)); bCalcTimeFromSpeed = true; bTimeSupplied = true; }
                else if (EqI(s, "StayLocked") || EqI(s, "sl")) bStayLocked = true;
            }
            if (!bTimeSupplied || t == 0f) MoveType = enumMoveType.MOVE_SNAP;
            if (bRelativeJustForInit && !V.IsZero()) V = Rot(V, a.Rotation);
            if (MoveType == enumMoveType.MOVE_SNAP)
            {
                SetLocation2(a.Location + V);
                CutNotifyActor?.CutCue(cue);
            }
            else sCutNotifyCue = cue;
            if (bCalcTimeFromSpeed) t = VSize(a.Location - Location) / speed;
            DoFlyTo_Actor(a, V, MoveType, t, bFixedToChar, bStayLocked);
            return true;
        }

        /// <summary>hgame.HPawn.PlayDialog: the line's sound (AllDialog.ID) on Slot (Talk) with the HP2 defaults (volume
        /// 1000, radius 700, pitch 1), returning its length (else Len(text)·0.01 + 3).</summary>
        public virtual float PlayDialog(string dlgId, Engine.ActorTypes.ESoundSlot Slot = default, float Volume = 0f, bool bNoOverride = false, float Radius = 0f, float Pitch = 0f, bool Disable3D = false, bool Loop = false)
        {
            byte slot = (byte)Slot;
            if (slot == SoundSlot.None) slot = SoundSlot.Talk;
            string dlgString = XLevel.Localize("all", dlgId, "HPdialog");
            if (XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + dlgId, out var snd, out float len))
            {
                if (Volume == 0f) Volume = 1000f;
                if (Radius == 0f) Radius = 700f;
                if (Pitch == 0f) Pitch = 1f;
                PlaySound(snd, slot, Volume, bNoOverride, Radius, Pitch);
                return len;
            }
            return Len(dlgString) * 0.01f + 3.0f;
        }

        /// <summary>hgame.HPawn.PlayDialogLoud.</summary>
        public virtual float PlayDialogLoud(string dlgId, Engine.ActorTypes.ESoundSlot Slot = default, float Volume = 0f, bool bNoOverride = false, float Radius = 0f, float Pitch = 0f, bool Disable3D = false, bool Loop = false)
            => PlayDialog(dlgId, Slot, 1000000f, bNoOverride, Radius, Pitch, Disable3D, Loop);

        // ---- ease curves (hgame.HPawn) ----

        public virtual float EaseBetween(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 0.5f) return 2.0f * t * t;
            if (t < 1.0f) return 1.0f - 2.0f * (1.0f - t) * (1.0f - t);
            return 1.0f;
        }

        public virtual float EaseBetween2(float t, float HowLinear)
        {
            if (HowLinear <= 2f) return EaseBetween(t);
            float X = (HowLinear - (float)Math.Sqrt(HowLinear * HowLinear - 2f * HowLinear)) / (2f * HowLinear);
            float M = 2.0f * HowLinear * X, B = -HowLinear * X * X;
            if (t <= 0f) return 0f;
            if (t < X) return HowLinear * t * t;
            if (t < 1.0f - X) return M * t + B;
            return 1.0f - HowLinear * (1.0f - t) * (1.0f - t);
        }

        public virtual float EaseFrom(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 0.29289323f) return 2.0f * t * t;
            if (t < 1.0f) return 1.171573f * t + -0.171573f;
            return 1.0f;
        }

        public virtual float EaseTo(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 1f - 0.29289323f) return 1.171573f * t + 0f;
            if (t < 1.0f) return 1.0f - 2.0f * (1.0f - t) * (1.0f - t);
            return 1.0f;
        }

        public virtual float EaseFunction(float t, enumMoveType EaseType)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            switch (EaseType)
            {
                case enumMoveType.MOVE_TYPE_EASE_FROM: return EaseFrom(t);
                case enumMoveType.MOVE_TYPE_EASE_TO: return EaseTo(t);
                case enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO: return EaseBetween(t);
                default: return t;
            }
        }

        public virtual Vector LocationSameZ(Vector Loc, Vector ZRef = default)
        {
            var v = Loc;
            v.Z = !ZRef.IsZero() ? ZRef.Z : Location.Z;
            return v;
        }

        public virtual void PlayerCutCapture() { }
        public virtual void PlayerCutRelease() { }
        public virtual void SetDespawnFlag() => bDespawned = true;

        // ---- patrol (start-up only; patrol-point walking is a later chunk) ----

        /// <summary>hgame.HPawn.startup (declared in states only).</summary>
        public virtual void Global_startup() { }

        public partial class stateIdle
        {
        }

        /// <summary>state hgame.HPawn.patrol: start-up finds the first patrol point; none → stateIdle.</summary>
        public partial class patrol
        {
            public override bool ShouldPlayIdleOnRelease(Pawn self) => false;

            /// <summary>hgame.HPawn.patrol.startup.</summary>
            public override void startup(HPawn self)
            {
                if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS)
                {
                    if (self.navP == null)
                    {
                        foreach (var n in self.AllActors<NavigationPoint>())
                            if (n.ObjectName == self.firstPatrolPointObjectName) { self.navP = n; break; }
                        if (self.navP == null)
                        {
                            self.GotoState("stateIdle");
                            return;
                        }
                        self.PatrolPointLinkTag = (self.navP as Engine.PatrolPoint)?.PatrolPointLinkTag ?? Name.None;
                        self.LastNavP = self.navP;
                        self.SavedFirstNavP = self.navP;
                    }
                }
                else
                {
                    if (!self.DestinationObjectName.IsNone)
                        foreach (var n in self.AllActors<NavigationPoint>())
                        {
                            self.destP = n;
                            if (n.ObjectName == self.DestinationObjectName) break;
                        }
                    if (!self.FirstObjectName.IsNone)
                        foreach (var n in self.AllActors<NavigationPoint>())
                        {
                            self.navP = n;
                            if (n.ObjectName == self.FirstObjectName) break;
                        }
                }
            }

            public override void EndState(Actor a)
            {
                var self = (HPawn)a;
                self.LastLevelTime = 0f;
                self.bMoveRequest = false;
                self.bNoZoneFriction = false;
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (HPawn)a;
                self.Global_Tick(dtime);
                if (self.bMoveRequest)
                {
                    self.bMoveRequest = false;
                    self.vLastLocation = self.Location;
                    self.MoveSmooth(self.vMoveRequest);
                }
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleloop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// hgame.HPawn.patrol state code: Begin (start-up, walk/run anim), moveLoop (walk to navP — straight MoveTo, or the
            /// Fray spline/move-to helpers polled every 0.005 s —, patrol-point events, next point), idleloop (idle anim,
            /// SpeechTime + 0.5 s, restart when bLoopPath). Path search (FindPath) is not ported: such pawns idle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPawn)a;
                int v = self.FrameVersion;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Enable("Tick");
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_SPLINE_FOLLOW)
                        {
                            self.GotoState("patrolFollowSpline");
                            return Stop;
                        }
                        self.startup();
                        if (self.FrameVersion != v) return Stop;
                        self.bNoZoneFriction = true;
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATH_SEARCH && self.FirstObjectName.IsNone) goto case 2;
                        if (self.bPlayRunAnim) self.patrolPlayRunAnim(); else self.patrolPlayWalkAnim();
                        goto case 1;
                    case 1: // moveLoop:
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATH_SEARCH)
                        {
                            Unported.Call("hgame.HPawn.patrol.FindPath");
                            self.NextPathPoint = null;
                        }
                        if (self.navP == null) goto case 2;
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS && self.bUseFraySplines && !self.bGoBackToLastNavPoint
                            && self.navP is PatrolPoint pps && pps.bHasSplineInfo)
                            goto case 10;
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS && self.bGoBackToLastNavPoint)
                        {
                            self.navP = self.LastNavP;
                            self.bGoBackToLastNavPoint = false;
                        }
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS && self.bUseFrayMoveTo) goto case 20;
                        if (VSize2D(self.navP.Location - self.Location) > 1f)
                        {
                            self.MoveTo(self.navP.Location);
                            return 30;
                        }
                        goto case 30;
                    case 10:
                        if (!self.MoveTo_FraySpline()) { self.Sleep(0.005f); return 10; }
                        goto case 30;
                    case 20:
                        if (!self.MoveTo_Fray()) { self.Sleep(0.005f); return 20; }
                        goto case 30;
                    case 30: // at the point
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS)
                            self._PawnAtPatrolPoint(self.navP as PatrolPoint);
                        else
                        {
                            if (self.navP == self.destP) self.PawnAtDestination();
                            self.PawnAtStation();
                        }
                        if (self.FrameVersion != v || self.bDeleteMe) return Stop;
                        if (self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS)
                        {
                            var tempNavP = self.navP;
                            var pp = self.navP as PatrolPoint;
                            if (pp == null || pp.NextPatrolPoint == null)
                                self.navP = self.bGoToClosestPatrolPoint ? self.FindClosestPatrolPoint(self.LastNavP, self.navP) : null;
                            else self.navP = pp.NextPatrolPoint;
                            self.LastNavP = tempNavP;
                            self._PostPawnAtPatrolPoint(self.LastNavP as PatrolPoint, self.navP as PatrolPoint);
                            if (self.FrameVersion != v || self.bDeleteMe) return Stop;
                        }
                        else self.navP = self.NextPathPoint;
                        if (self.navP == null) goto case 2;
                        self.NextPathPoint = null;
                        goto case 1;
                    case 2: // idleloop:
                        self.LoopAnim(self.IdleAnimName, 1f, 0.75f);
                        self.Sleep(self.SpeechTime);
                        return 3;
                    case 3:
                        self.SpeechTime = 0f;
                        self.Sleep(0.5f);
                        return 4;
                    case 4:
                        if (!self.bLoopPath) goto case 2;
                        {
                            var first = self.ePatrolType == enumPatrolType.PATROLTYPE_PATROL_POINTS ? self.firstPatrolPointObjectName : self.FirstObjectName;
                            self.navP = null;
                            foreach (var n in self.AllActors<NavigationPoint>())
                            {
                                self.navP = n;
                                if (n.ObjectName == first) break;
                            }
                        }
                        self.NextPathPoint = null;
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.HPawn.statePatrolPointPause: stand, pause anim, optional look direction, PauseTime, patrol on.</summary>
        public partial class statePatrolPointPause
        {
            public override bool ShouldPlayIdleOnRelease(Pawn self) => false;
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HPawn)a;
                var p = self.LastNavP as PatrolPoint;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(p.PauseAnim, 1f, 0.5f);
                        if (p.bUseLookDir)
                        {
                            self.TurnTo(self.Location + p.lookDir);
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        self.Sleep(p.PauseTime);
                        return 2;
                    case 2:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state hgame.HPawn.stateDestroy: three latent Sleep(0.0001) (one tick each), then Destroy. FB1119 L70: Ch2Skurge's
        /// CutScene17 sends the beaten Peeves (BossRailMove0) here after his flight to ExitPoint02 ("Peeves GotoState
        /// stateDestroy"); the state had no code, so he stayed hovering at the exit.
        /// </summary>
        public partial class stateDestroy
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HPawn)a;
                switch (pc)
                {
                    case 0: self.Sleep(0.0001f); return 1;
                    case 1: self.Sleep(0.0001f); return 2;
                    case 2: self.Sleep(0.0001f); return 3;
                    case 3: self.Destroy(); return Stop;
                }
                return Stop;
            }
        }

        // ---- patrol-point helpers ----

        /// <summary>hgame.HPawn.FindClosestPatrolPoint: nearest point of the same link tag, not one of the two excluded.</summary>
        public virtual PatrolPoint FindClosestPatrolPoint(Actor ExclusionActor1, Actor ExclusionActor2)
        {
            PatrolPoint closest = null;
            float best = 100000f;
            foreach (var p in AllActors<PatrolPoint>())
            {
                if (!PatrolPointLinkTag.IsNone && PatrolPointLinkTag != p.PatrolPointLinkTag) continue;
                float d = (Location - p.Location).Size();
                if (p != ExclusionActor1 && p != ExclusionActor2 && d < best) { best = d; closest = p; }
            }
            return closest;
        }

        /// <summary>hgame.HPawn.PawnAtStation.</summary>
        public virtual void PawnAtStation() { }

        /// <summary>hgame.HPawn.PawnAtDestination.</summary>
        public virtual void PawnAtDestination() => OnEvent("ActionDone");

        /// <summary>hgame.HPawn._PawnAtPatrolPoint: the point's keyword event, PawnAtPatrolPoint, the point's Event.</summary>
        public virtual void _PawnAtPatrolPoint(PatrolPoint pP)
        {
            if (!pP.ActionKeyword.IsNone) OnEvent(pP.ActionKeyword);
            PawnAtPatrolPoint(pP);
            if (!pP.EventToSend.IsNone) TriggerEvent(pP.EventToSend, null, this);
        }

        /// <summary>hgame.HPawn.PawnAtPatrolPoint: the destination point → ActionDone.</summary>
        public virtual void Global_PawnAtPatrolPoint(PatrolPoint pP)
        {
            if (pP.ObjectName == DestinationObjectName) OnEvent("ActionDone");
        }

        /// <summary>hgame.HPawn._PostPawnAtPatrolPoint: PostPawnAtPatrolPoint, then the point's destroy/pause/sound.</summary>
        public virtual void _PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP)
        {
            PostPawnAtPatrolPoint(CurrentP, NextP);
            if (CurrentP.bDestroyPawn) Destroy();
            if (CurrentP.PauseTime > 0f) GotoState("statePatrolPointPause");
            if (!CurrentP.PatrolSound.IsNone) PlaySound(CurrentP.PatrolSound);
        }

        /// <summary>hgame.HPawn.PostPawnAtPatrolPoint.</summary>
        public virtual void Global_PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP) { }

        /// <summary>
        /// hgame.HPawn.MoveTo_FraySpline: one step along the Hermite-like curve between the previous and the next patrol
        /// point (tangents from PatrolPoint.CalcFraySplineTangent), as a move request the patrol Tick performs; true when
        /// within 1 uu (2D) of the point.
        /// </summary>
        public virtual bool MoveTo_FraySpline()
        {
            if (LastLevelTime == 0f) LastLevelTime = Level.TimeSeconds;
            float dtime = Level.TimeSeconds - LastLevelTime;
            LastLevelTime = Level.TimeSeconds;
            dtime = Math.Min(dtime, 0.1f);
            float D = GroundSpeed * dtime;
            var nav = (PatrolPoint)navP;
            float t = D / nav.GetTanLenIn();
            float NewTimeOnPath = fTimeOnPath + t;
            if (NewTimeOnPath > 1f) NewTimeOnPath = 1f;
            var p = nav.PrevPatrolPoint;
            Vector vMove;
            if (p == null)
            {
                vMove = (navP.Location - Location) * new Vector(1f, 1f, 0f);
                if (vMove != Vector.Zero && D < vMove.Size()) vMove = vMove.SafeNormal() * D;
            }
            else
            {
                var v2 = navP.Location + nav.vFraySplineTangent * -nav.GetTanLenIn() * (1f - NewTimeOnPath);
                var v1 = p.Location + p.vFraySplineTangent * p.GetTanLenOut() * NewTimeOnPath;
                var V = v1 + (v2 - v1) * EaseBetween(NewTimeOnPath);
                vMove = V - Location;
                vMove.Z = 0f;
                float speed2 = vMove.Size() / dtime;
                if (speed2 > GroundSpeed * 1.5f) vMove *= GroundSpeed * 1.5f / speed2;
            }
            var d1 = Location - vLastLocation;
            if (d1.X != 0f || d1.Y != 0f) DesiredRotation = (d1 * new Vector(1f, 1f, 0f)).Rotation();
            fTimeOnPath = NewTimeOnPath;
            bMoveRequest = true;
            vMoveRequest = vMove;
            if (VSize2D(Location - navP.Location) < 1f)
            {
                fTimeOnPath = 0f;
                LastLevelTime = 0f;
                return true;
            }
            return false;
        }

        /// <summary>hgame.HPawn.MoveTo_Fray: a straight step toward navP as a move request; true once the point is passed.</summary>
        public virtual bool MoveTo_Fray()
        {
            if (LastLevelTime == 0f) LastLevelTime = Level.TimeSeconds;
            float dtime = Level.TimeSeconds - LastLevelTime;
            LastLevelTime = Level.TimeSeconds;
            dtime = Math.Min(dtime, 0.1f);
            float D = GroundSpeed * dtime;
            var vMove = ((navP.Location - Location) * new Vector(1f, 1f, 0f)).SafeNormal() * D;
            var V = vLastLocation;
            var v1 = Location - vLastLocation;
            if (v1.X != 0f || v1.Y != 0f) DesiredRotation = (v1 * new Vector(1f, 1f, 0f)).Rotation();
            bMoveRequest = true;
            vMoveRequest = vMove;
            v1 = navP.Location - V;
            var v2 = navP.Location - Location;
            v1.Z = 0f;
            v2.Z = 0f;
            if (Vector.Dot(v1, v2) <= 0f)
            {
                LastLevelTime = 0f;
                return true;
            }
            return false;
        }
    }

    /// <summary>Hand port of hgame.HiddenHPawn: an invisible, non-colliding pawn (narrators, controllers).</summary>
    public partial class HiddenHPawn
    {
        /// <summary>hgame.HiddenHPawn.PreBeginPlay: SetCollision with no arguments (a no-op: AActor::execSetCollision,
        /// Engine.dll!0x10418510, defaults omitted flags to the current ones, so the pawn keeps its collision), no world
        /// collision (debug display off).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(bCollideActors, bBlockActors, bBlockPlayers);
            bCollideWorld = false;
            if (bShowHiddenPawns)
            {
                bHidden = false;
                DrawType = EDrawType.DT_Sprite;
            }
        }
    }

    /// <summary>Hand port of hgame.FlyToController: moves its owner HPawn along an eased FlyTo each tick.</summary>
    public partial class FlyToController
    {
        /// <summary>hgame.FlyToController.PostBeginPlay: the owner ticks after this controller.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (Owner != null) Owner.TickParent = this;
        }

        public virtual void EnableController()
        {
            bEnabled = true;
            H = Owner as HPawn;
            GotoState("DoingTheFlyTo");
        }

        public virtual void DisableController()
        {
            bEnabled = false;
            GotoState("stateIdle");
        }

        /// <summary>hgame.FlyToController.GetVDest: the target (+ offset, turned with it unless fixed) or the point.</summary>
        public virtual Vector GetVDest()
        {
            if (H == null) return Location;
            if (H.aFlyToActor != null)
            {
                var v = H.aFlyToActor.Location;
                return H.bFlyToFixedToDestActor ? v + H.vFlyToDestOffset : v + Rot(H.vFlyToDestOffset, H.aFlyToActor.Rotation);
            }
            return H.vFlyToDest;
        }

        /// <summary>state hgame.FlyToController.DoingTheFlyTo (auto).</summary>
        public partial class DoingTheFlyTo
        {
            /// <summary>hgame.FlyToController.DoingTheFlyTo.Tick: advance the eased position; at the end tell the owner
            /// (and stop unless locked on).</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (FlyToController)a;
                if (!self.bEnabled || self.H == null) return;
                var h = self.H;
                bool bGotToEnd = false;
                if (h.fFlyToTime < h.fFlyToTimeSpan)
                {
                    h.fFlyToTime += dtime;
                    if (h.fFlyToTime > h.fFlyToTimeSpan)
                    {
                        bGotToEnd = true;
                        h.fFlyToTime = h.fFlyToTimeSpan;
                    }
                }
                var vDest = self.GetVDest();
                if (h.fFlyToTimeSpan == 0f) h.SetLocation(vDest);
                else h.SetLocation(h.vFlyToStart + (vDest - h.vFlyToStart) * self.EaseFunction(h.fFlyToTime / h.fFlyToTimeSpan, h.eFlyMoveType));
                if (h.fFlyToTime == h.fFlyToTimeSpan)
                {
                    if (bGotToEnd) h.OnFlyToDone();
                    if (!h.bFlyToStayLockedToActor) self.bEnabled = false;
                }
            }
        }
    }

    /// <summary>Hand port of hgame.FadeActorController: fades an actor's Opacity over a time, then cues.</summary>
    public partial class FadeActorController
    {
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            PlayerHarry = Level?.PlayerHarryActor as harry;
        }

        public virtual void Init(Actor A, float fEndOpacity, float fTime, string cue = "")
        {
            FadingActor = A;
            CutNotifyActor = A;
            FadeEnd = Math.Max(0f, Math.Min(1f, fEndOpacity));
            FadeStart = Math.Max(0f, Math.Min(1f, A.Opacity));
            TimeEnd = fTime;
            SavedCue = cue ?? "";
        }

        public override void Global_CutBypass()
        {
            Finish();
            base.Global_CutBypass();
        }

        public virtual void Finish()
        {
            if (FadingActor != null) FadingActor.Opacity = FadeEnd;
            CutCue(SavedCue);
            Destroy();
        }

        public override void Global_Tick(float dt)
        {
            TimeCur += dt;
            if (TimeCur < TimeEnd) { if (FadingActor != null) FadingActor.Opacity += (FadeEnd - FadeStart) * (dt / TimeEnd); }
            else Finish();
        }
    }

    /// <summary>Hand port of hgame.HChar (the cut-scene/idle parts): idle/fidget animation sets, capture from stateIdle.</summary>
    public partial class HChar
    {
        /// <summary>hgame.HChar.PreBeginPlay: count the fidget_N / idle_N animations; watch-for-Harry tables and the
        /// watchers' run speed by difficulty (medium 240, hard 270).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            FidgetNums = 0;
            for (int i = 1; i <= 16; i++)
                if (StringToAnimName("fidget_" + i).IsNone) { FidgetNums = i - 1; break; }
            IdleNums = 0;
            for (int i = 1; i <= 16; i++)
                if (StringToAnimName("idle_" + i).IsNone) { IdleNums = i - 1; break; }
            HowManyBaseAnims = 0; HowManyBaseSounds = 0; HowManyAlarmAnims = 0; HowManyAlarmSounds = 0;
            if (!bCouldWatchForHarry) return;
            int n;
            for (n = 0; n < 3 && !BaseWatchAnim[n].IsNone; n++) { }
            HowManyBaseAnims = n;
            for (n = 0; n < 3 && !string.IsNullOrEmpty(BaseWatchSound[n]); n++) { }
            HowManyBaseSounds = n;
            for (n = 0; n < 3 && !BaseAlarmAnim[n].IsNone; n++) { }
            HowManyAlarmAnims = n;
            for (n = 0; n < 3 && !string.IsNullOrEmpty(BaseAlarmSound[n]); n++) { }
            HowManyAlarmSounds = n;
            if (PlayerHarry == null) return;   // Accessed None in the original (no Harry yet): the speeds stay
            // PlayerPawn.Difficulty is globalconfig: the original reads the configured value here; the sim's placed Harry
            // still carries the level's saved value until his PostBeginPlay (golden adv7_caught: run speed 200 + 175 on
            // the default easy setting), so the configured value is read directly.
            int difficulty = harry.DifficultyFromConfig;
            if (difficulty == 1) GroundRunSpeed = 240f;        // DifficultyMedium
            else if (difficulty == 2) GroundRunSpeed = 270f;   // DifficultyHard
        }

        /// <summary>hgame.HChar.Tick: the weapon-bone link, fall sounds, watching for Harry (Sneak.cs).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (ActorToLinkToWeapBone != null)
            {
                ActorToLinkToWeapBone.SetLocation(WeaponLoc);
                ActorToLinkToWeapBone.SetRotation(WeaponRot);
            }
            HandleFallSounds();
            if (!bCouldWatchForHarry) return;
            WatchForHarryTick(DeltaTime);   // Sneak.cs (H2.8)
        }

        /// <summary>hgame.HChar.GetCurrFidgetAnimName: a random fidget_N (one Rand draw), or the idle anim.</summary>
        public virtual Name GetCurrFidgetAnimName()
        {
            if (FidgetNums == 0) return IdleAnimName;
            return StringToAnimName("fidget_" + (1 + Rand(FidgetNums)));
        }

        /// <summary>hgame.HChar.GetCurrIdleAnimName: idle or a random idle_N (one Rand draw), or the idle anim.</summary>
        public virtual Name GetCurrIdleAnimName()
        {
            if (IdleNums == 0) return IdleAnimName;
            int index = Rand(IdleNums + 1);
            return StringToAnimName(index == 0 ? "idle" : "idle_" + index);
        }

        public override void Global_OnEvent(Name EventName) { }

        /// <summary>hgame.HChar.CutCommand: Capture from stateIdle → stateCutCapture (Release returns), Set BUMPSET/BUMPPREFIX.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                if (IsInState("stateIdle"))
                {
                    bCapturedFromStateIdle = true;
                    GotoState("stateCutCapture");
                }
            }
            else if (EqI(c, "Release"))
            {
                if (bCapturedFromStateIdle && IsInState("stateCutCapture")) GotoState("stateIdle");
            }
            if (EqI(c, "Set")) return CutCommand_HandleSet(Command, cue, bFastFlag);
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.HChar.CutCommand_HandleSet.</summary>
        public virtual bool CutCommand_HandleSet(string Command, string cue = "", bool bFastFlag = false)
        {
            string name = Caps(ParseDelimitedString(Command, " ", 2, false));
            string value = ParseDelimitedString(Command, " ", 3, false);
            if (name == "BUMPSET") BumpLineSet = value;
            else if (name == "BUMPPREFIX") BumpLineSetPrefix = value;
            CutCue(cue);
            return true;
        }

        public virtual void SaveState() => SavedState = GetStateName();
        public virtual void RestoreState() => GotoState(SavedState);

        /// <summary>state hgame.HChar.stateIdle: idle anim for 5–10 s, a fidget, again (RNG draws as the original).</summary>
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        if (!self.bPlayFidgetAnims) goto case 200;
                        self.CurrFidgetAnimName = self.GetCurrFidgetAnimName();
                        self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                        if (self.FidgetNums != 0)
                        {
                            self.LoopAnim(self.CurrIdleAnimName, self.RandRange(0.8f, 1.2f), 0.5f);
                            self.Sleep(self.RandRange(self.iMinIdleSeconds, self.iMaxIdleSeconds));
                            return 100;
                        }
                        if (self.HasAnim(self.CurrIdleAnimName))
                        {
                            self.PlayAnim(self.CurrIdleAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                            self.FinishAnim();
                            return 110;
                        }
                        self.Sleep(0.1f);
                        return 200;
                    case 100:
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.PlayAnim(self.CurrFidgetAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                        self.FinishAnim();
                        return 200;
                    case 110:
                        self.Sleep(0.01f);
                        return 200;
                    case 200:
                        self.Sleep(0.0001f);
                        return 0;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.Characters (the non-vendor parts): CutName, persistence restore, capture commands.</summary>
    public partial class Characters
    {
        /// <summary>hgame.Characters.PostBeginPlay: vendor dialog set-up (Vendor.cs), CutName, persistent state, duel vendor, rSave.</summary>
        public override void Global_PostBeginPlay()
        {
            VendorInit();
            if (string.IsNullOrEmpty(CutName)) CutName = ObjectName.ToString();
            // H2.13: a persistent character re-entering a level (Hp2Persistence restored PersistentState and the names before
            // BeginPlay) resumes idling or leading: the leading actor and navigation point by name, InitialState
            if (bPersistent && (!PersistentState.IsNone && PersistentState == "stateIdle" || PersistentState == "stateLeadingActorPause" || PersistentState == "stateLeadingActor"))
            {
                foreach (var A in AllActors<Actor>())
                {
                    if (A.ObjectName == PersistentLeadingActor) LeadingActor = A;
                    if (A.ObjectName == PersistentNavPName) navP = A as global::HP.Sim.Engine.NavigationPoint;
                }
                InitialState = PersistentState;
            }
            if (DuelRank > 0 && DuelRank <= 10)
            {
                // H2.9 (hp2duel): a ranked character sells a duel
                CharacterSells = ESells.Sells_Duel;
                VendorDialogSet = EVendorDialog.VDialog_DuelVendor;
            }
            rSave = Rotation;
            base.Global_PostBeginPlay();
        }

        /// <summary>hgame.Characters.OnResolveGameState: a vendor out of its GState idles.</summary>
        public override void Global_OnResolveGameState()
        {
            base.Global_OnResolveGameState();
            if (!bInCurrentGameState && IsInState("VendorIdle")) GotoState("stateIdle");
        }

        /// <summary>hgame.Characters.CutCommand: SellVendorItem (vendor, later chunk), else HChar's.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            if (EqI(ParseDelimitedString(Command, " ", 1, false), "SellVendorItem"))
            {
                strCueVendorGive = cue;
                GotoState("VendorGive");
                return true;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        public new partial class patrol
        {
            /// <summary>hgame.Characters.patrol.startup: vendors idle as vendors; others start as HPawn.</summary>
            public override void startup(HPawn self)
            {
                var c = (Characters)self;
                if (c.CharacterSells != ESells.Sells_Nothing) { c.GotoState("VendorIdle"); return; }
                // Super(HPawn).startup(): HPawn's patrol state.
                ((HPawn.patrol)ClassStates.For(typeof(HPawn)).Find("patrol")).startup(self);
            }
        }
    }
}
