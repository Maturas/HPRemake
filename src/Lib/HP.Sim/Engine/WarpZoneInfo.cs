using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.WarpZoneInfo (WarpZoneInfo.uc; M4.5: three on Lev5_Final make the Mirror of Erised show the "mirrored
    /// room"): a zone whose portal leads to the zone tagged OtherSideURL. Script ported: PreBeginPlay (Generate, the
    /// destination list), Trigger (next destination), Generate/ForceGenerate (local level only), ActorEntered (warp the
    /// actor through: UnWarp here, Warp on the other side), ActorLeaving, state DelayedWarp.
    /// Natives Warp/UnWarp (AWarpZoneInfo::execWarp/execUnWarp): the point/vector/rotation transformed by WarpCoords —
    /// **uncertain** which of the two uses the transposed coords (here Warp = by WarpCoords.Transpose(), UnWarp = by
    /// WarpCoords, as UE1's UnLevAct.cpp is remembered) and the rotation composition (axes transformed, OrthoRotation).
    /// WarpCoords come from the map (the editor stores them); BSP portal rendering is presentation.
    /// </summary>
    public partial class WarpZoneInfo : ZoneInfo
    {
        public string OtherSideURL = "";
        public Name ThisTag;
        public bool bNoTeleFrag;
        public int iWarpZone;
        public Coords WarpCoords;
        public WarpZoneInfo OtherSideActor;
        /// <summary>UnrealScript "object OtherSideLevel": the level of a local connection (transient; null after a restore, Generate re-links).</summary>
        [NonSnapshot] public World OtherSideLevel;
        public string[] Destinations = { "", "", "", "", "", "", "", "" };
        public int numDestinations;

        /// <summary>WarpZoneInfo.PreBeginPlay: Super, Generate, count the destinations, default URL = the first one.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            Generate();
            numDestinations = 0;
            while (numDestinations < 8)
            {
                if (!string.IsNullOrEmpty(Destinations[numDestinations])) numDestinations++;
                else numDestinations = 8;
            }
            if (numDestinations > 0 && string.IsNullOrEmpty(OtherSideURL)) OtherSideURL = Destinations[0];
        }

        /// <summary>WarpZoneInfo.Trigger: switch to the destination after the current one (wrapping), ForceGenerate.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (numDestinations == 0) return;
            int nextPick = 0;
            while (nextPick < 8 && Destinations[nextPick] != OtherSideURL) nextPick++;
            nextPick++;
            if (nextPick > 7 || string.IsNullOrEmpty(Destinations[nextPick])) nextPick = 0;
            OtherSideURL = Destinations[nextPick];
            ForceGenerate();
        }

        /// <summary>WarpZoneInfo.Generate (event): ForceGenerate unless already linked.</summary>
        public virtual void Generate()
        {
            if (OtherSideLevel != null) return;
            ForceGenerate();
        }

        /// <summary>
        /// WarpZoneInfo.ForceGenerate (event): a URL with "/" is remote (no link); else this level and the other
        /// WarpZoneInfo whose ThisTag equals the URL (case-insensitive), None when the iteration runs out.
        /// </summary>
        public virtual void ForceGenerate()
        {
            if ((OtherSideURL ?? "").IndexOf('/') >= 0)
            {
                OtherSideLevel = null;
                OtherSideActor = null;
                return;
            }
            OtherSideLevel = XLevel;
            OtherSideActor = null;
            foreach (var w in XLevel.AllActors<WarpZoneInfo>())
                if (string.Equals(w.ThisTag.Text, OtherSideURL ?? "", StringComparison.OrdinalIgnoreCase) && w != this) { OtherSideActor = w; break; }
        }

        static Vector TransformPoint(Vector p, in Coords c)
        {
            var t = p - c.Origin;
            return new Vector(Vector.Dot(t, c.XAxis), Vector.Dot(t, c.YAxis), Vector.Dot(t, c.ZAxis));
        }

        static Vector TransformVector(Vector v, in Coords c) => new Vector(Vector.Dot(v, c.XAxis), Vector.Dot(v, c.YAxis), Vector.Dot(v, c.ZAxis));

        /// <summary>FCoords::Transpose: transposed axes, origin = −Origin transformed by the coords.</summary>
        static Coords Transpose(in Coords c)
        {
            var r = new Coords
            {
                XAxis = new Vector(c.XAxis.X, c.YAxis.X, c.ZAxis.X),
                YAxis = new Vector(c.XAxis.Y, c.YAxis.Y, c.ZAxis.Y),
                ZAxis = new Vector(c.XAxis.Z, c.YAxis.Z, c.ZAxis.Z),
            };
            r.Origin = TransformVector(-c.Origin, c);
            return r;
        }

        static void Apply(in Coords c, ref Vector Loc, ref Vector Vel, ref Rotator R)
        {
            Loc = TransformPoint(Loc, c);
            Vel = TransformVector(Vel, c);
            var a = Coords.FromRotation(R);
            R = Pawn.OrthoRotation(TransformVector(a.XAxis, c), TransformVector(a.YAxis, c), TransformVector(a.ZAxis, c));
        }

        /// <summary>WarpZoneInfo.Warp (native 314): into the other side's frame (by WarpCoords transposed). **uncertain** (see the class).</summary>
        public void Warp(ref Vector Loc, ref Vector Vel, ref Rotator R) => Apply(Transpose(WarpCoords), ref Loc, ref Vel, ref R);

        /// <summary>WarpZoneInfo.UnWarp (native 315): out of this zone's frame (by WarpCoords). **uncertain** (see the class).</summary>
        public void UnWarp(ref Vector Loc, ref Vector Vel, ref Rotator R) => Apply(WarpCoords, ref Loc, ref Vel, ref R);

        /// <summary>
        /// WarpZoneInfo.ActorEntered: ZoneInfo's; an actor that did not just teleport is warped to the other side (its
        /// touches off meanwhile): pawns by SetLocation (failing → keep trying in DelayedWarp), view rotation without
        /// roll, move timer ended; others by SetLocation/SetRotation. The enemies' LastSeenPos update is AI only.
        /// </summary>
        public override void ActorEntered(Actor Other)
        {
            base.ActorEntered(Other);
            if (Other.bJustTeleported) return;
            Generate();
            if (OtherSideActor == null) return;
            Other.Disable("Touch");
            Other.Disable("UnTouch");
            Vector L = Other.Location;
            Rotator R = Other is PlayerPawn pp ? pp.ViewRotation : Other.Rotation;
            Vector V = Other.Velocity;
            UnWarp(ref L, ref V, ref R);
            OtherSideActor.Warp(ref L, ref V, ref R);
            Other.Velocity = V;
            if (Other is Pawn p)
            {
                p.bWarping = bNoTeleFrag;
                if (Other.SetLocation(L))
                {
                    R.Roll = 0;
                    p.ViewRotation = R;
                    p.MoveTimer = -1.0f;
                }
                else GotoState("DelayedWarp");
            }
            else
            {
                Other.SetLocation(L);
                Other.SetRotation(R);
            }
            Other.Enable("Touch");
            Other.Enable("UnTouch");
        }

        /// <summary>WarpZoneInfo.ActorLeaving (event): ZoneInfo's; a pawn is not warping any more.</summary>
        public override void ActorLeaving(Actor Other)
        {
            base.ActorLeaving(Other);
            if (Other is Pawn p) p.bWarping = false;
        }

        /// <summary>state WarpZoneInfo.DelayedWarp: every tick retry the pawns still warping in this zone; none left → no state.</summary>
        [State(Name = "DelayedWarp")]
        public class DelayedWarp : ActorState
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (WarpZoneInfo)a;
                bool bFound = false;
                foreach (var p in self.XLevel.PawnList())
                {
                    if (p.bWarping && p.Region.Zone == self)
                    {
                        bFound = true;
                        self.ActorEntered(p);
                    }
                }
                if (!bFound) self.GotoState(Name.None);
            }
        }
    }
}
