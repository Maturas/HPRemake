using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.12 (hp2quid): Engine.cHeadLookAnimChannel and Engine.Pawn's head-look functions (MakeHeadWatchActor,
// MakeHeadWatchPosition, StopHeadLook, CreateHeadLookAnimChannel). The Quidditch players and the broom Harry turn their
// heads toward the Snitch or the pawn they are about to kick; Oliver Wood watches Harry during the Snitch lesson.

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of Engine.cHeadLookAnimChannel: plays one of fifteen Look_* animations on the head bone for the direction
    /// (relative to the owner) of a watched position or actor, re-evaluated every tick while watching.
    /// </summary>
    public class cHeadLookAnimChannel : AnimChannel
    {
        public enum YawDir : byte { Y_L90, Y_L45, Y_Forward, Y_R45, Y_R90 }
        public enum PitchDir : byte { P_Up, P_Level, P_Down }

        public Name CurrAnim;
        public Vector CurrWatchPosition;
        public Actor CurrWatchTarget;
        public Vector CurrWatchOffset;
        /// <summary>The channel's root bone (CreateAnimChannel's RootBone; native data, not a script variable).</summary>
        public Name RootBoneName;   // in the snapshot: the hand coords read it (H2.12: Duel maps round trip)

        // Engine.cHeadLookAnimChannel.default.AnimTable: Yaw[L90, L45, Forward, R45, R90] × Pitch[Up, Level, Down].
        static readonly string[,] AnimTable =
        {
            { "Look_UpL90", "Look_L90", "Look_DownL90" },
            { "Look_UpL45", "Look_L45", "Look_DownL45" },
            { "Look_Up", "Look_Forward", "Look_Down" },
            { "Look_UpR45", "Look_R45", "Look_DownR45" },
            { "Look_UpR90", "Look_R90", "Look_DownR90" },
        };

        /// <summary>Engine.cHeadLookAnimChannel.LookInDirection: a new animation only when it changes (Idle → Looking).</summary>
        public virtual void LookInDirection(YawDir NewYawDir, PitchDir NewPitchDir)
        {
            var AnimName = new Name(AnimTable[(int)NewYawDir, (int)NewPitchDir]);
            if (AnimName != CurrAnim)
            {
                if (GetStateName() == "Idle") GotoState("Looking");
                PlayAnim(AnimName, 1.0f, 0.8f);
                CurrAnim = AnimName;
            }
        }

        /// <summary>Engine.cHeadLookAnimChannel.LookInDirectionOfRotator: yaw sectors at ±22.5°/±67.5°, pitch at ±22.5°.</summary>
        public virtual void LookInDirectionOfRotator(Rotator NewLookRot)
        {
            YawDir eYawDir;
            PitchDir ePitchDir;
            NewLookRot.Yaw &= 65535;
            if (NewLookRot.Yaw > 61440) eYawDir = YawDir.Y_Forward;
            else if (NewLookRot.Yaw > 53248) eYawDir = YawDir.Y_L45;
            else if (NewLookRot.Yaw > 32768) eYawDir = YawDir.Y_L90;
            else if (NewLookRot.Yaw > 12288) eYawDir = YawDir.Y_R90;
            else if (NewLookRot.Yaw > 4096) eYawDir = YawDir.Y_R45;
            else eYawDir = YawDir.Y_Forward;
            NewLookRot.Pitch &= 65535;
            if (NewLookRot.Pitch > 61440) ePitchDir = PitchDir.P_Level;
            else if (NewLookRot.Pitch > 32768) ePitchDir = PitchDir.P_Down;
            else if (NewLookRot.Pitch > 4096) ePitchDir = PitchDir.P_Up;
            else ePitchDir = PitchDir.P_Level;
            LookInDirection(eYawDir, ePitchDir);
        }

        public virtual void LookInDirectionOfVector(Vector NewLookDir) => LookInDirectionOfRotator(ToRotator(NewLookDir));

        /// <summary>Engine.cHeadLookAnimChannel.LookAtPosition: the position in the owner's frame (Accessed None without an
        /// owner reads zeros).</summary>
        public virtual void LookAtPosition(Vector NewLookPosition)
        {
            var o = Owner;
            LookInDirectionOfVector(Unrot(NewLookPosition - (o != null ? o.Location : Vector.Zero), o != null ? o.Rotation : Rotator.Zero));
        }

        public virtual void LookAtActor(Actor NewLookTarget, Vector Offset = default) => LookAtPosition(LocationOf(NewLookTarget) + Offset);

        public virtual void WatchPosition(Vector NewWatchPosition)
        {
            CurrWatchPosition = NewWatchPosition;
            GotoState("WatchingPosition");
        }

        public virtual void WatchActor(Actor NewWatchTarget, Vector Offset = default)
        {
            CurrWatchTarget = NewWatchTarget;
            CurrWatchOffset = Offset;
            GotoState("WatchingTarget");
        }

        public virtual void StopLooking()
        {
            GotoState("Idle");
            CurrAnim = Name.None;
        }

        [State(Auto = true)]
        public class Idle : ActorState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.bAnimNotReplaceable = false; return Stop; }
        }

        [State]
        public class Looking : ActorState
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => LookingCode(a, pc);
        }

        /// <summary>state Looking's code (Begin: not replaceable; Loop: Sleep(0.1) forever), shared by the states that
        /// extend Looking.</summary>
        static int LookingCode(Actor a, int pc)
        {
            switch (pc)
            {
                case 0:
                    a.bAnimNotReplaceable = true;
                    goto case 1;
                case 1:
                    a.Sleep(0.1f);
                    return 1;
            }
            return StateNode.Stop;
        }

        /// <summary>state WatchingPosition extends Looking.</summary>
        [State]
        public class WatchingPosition : ActorState
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => LookingCode(a, pc);
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (cHeadLookAnimChannel)a;
                self.LookAtPosition(self.CurrWatchPosition);
                self.Global_Tick(DeltaTime);
            }
        }

        /// <summary>state WatchingTarget extends Looking.</summary>
        [State]
        public class WatchingTarget : ActorState
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => LookingCode(a, pc);
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (cHeadLookAnimChannel)a;
                self.LookAtActor(self.CurrWatchTarget, self.CurrWatchOffset);
                self.Global_Tick(DeltaTime);
            }
        }
    }

    /// <summary>Engine.Pawn's head-look functions over HP.Sim's [KwV79] Pawn.HeadLookAnimChannel.</summary>
    public static class HeadLook
    {
        /// <summary>
        /// Engine.Pawn.CreateHeadLookAnimChannel: a channel on 'bip01 Head' (Actor.CreateAnimChannel native, AT_Replace:
        /// spawned with the pawn's mesh, owner the pawn). **uncertain**: the BoneNumber('bip01 Head') test is reduced to
        /// "has a mesh" (the sim keeps no bone list); the native's spawn details as harry's cHarryAnimChannel.
        /// </summary>
        public static bool CreateHeadLookAnimChannel(Pawn p)
        {
            if (p.HeadLookAnimChannel == null)
            {
                if (p.Mesh.IsNone) return false;
                var ch = p.Spawn(typeof(cHeadLookAnimChannel), p, default, p.Location, p.Rotation) as cHeadLookAnimChannel;
                if (ch == null) return false;
                ch.Mesh = p.Mesh;
                ch.DrawType = EDrawType.DT_None;
                ch.SetCollision(false, false, false);
                ch.RootBoneName = new Name("bip01 Head");
                p.HeadLookAnimChannel = ch;
                ch.SetOwner(p);
            }
            return true;
        }

        /// <summary>Engine.Pawn.MakeHeadWatchActor.</summary>
        public static void MakeHeadWatchActor(Pawn p, Actor NewWatchTarget, Vector Offset = default)
        {
            if (p.HeadLookAnimChannel == null) CreateHeadLookAnimChannel(p);
            (p.HeadLookAnimChannel as cHeadLookAnimChannel)?.WatchActor(NewWatchTarget, Offset);
        }

        /// <summary>Engine.Pawn.MakeHeadWatchPosition.</summary>
        public static void MakeHeadWatchPosition(Pawn p, Vector NewWatchPosition)
        {
            if (p.HeadLookAnimChannel == null) CreateHeadLookAnimChannel(p);
            (p.HeadLookAnimChannel as cHeadLookAnimChannel)?.WatchPosition(NewWatchPosition);
        }

        /// <summary>Engine.Pawn.StopHeadLook.</summary>
        public static void StopHeadLook(Pawn p) => (p.HeadLookAnimChannel as cHeadLookAnimChannel)?.StopLooking();
    }
}
