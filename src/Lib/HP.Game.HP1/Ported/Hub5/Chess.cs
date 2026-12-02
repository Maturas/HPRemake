using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub5
{
    /// <summary>
    /// Hand port of Hub5.ChessBoard (work/hp1/src/Hub5/ChessBoard.uc), the chess game on Lev5_Chess (M4.5): touching the
    /// board puts Harry in ChessMode on the centre of his square; on his turn the flared square shows the neighbour
    /// square his facing points at (8 yaw sectors) and forward steps there (not onto a piece); then each of the 8
    /// pieces in order of nearness to Harry steps one square toward him — into a piece both fight and explode, onto
    /// Harry he dies (ChessDeath); with no pieces left the board fires its Event (the exit cut scene).
    /// Co-op (M4.5 §0.2, AD1): the chess game is player 1's — touched by any Harry it starts a solo section
    /// ("Chess") played by player 1's Harry; the section ends with the game.
    /// </summary>
    public partial class ChessBoard
    {
        /// <summary>The player-1-only section the chess game runs as (co-op AD1, not the original).</summary>
        public static readonly Name SoloChess = "Chess";

        static Harry H(baseHarry p) => p as Harry;

        /// <summary>Hub5.ChessBoard.SortPieces: insertion sort of the piece indices by PieceIsCloser (empty slots keep their index).</summary>
        public virtual void SortPieces()
        {
            PieceOrder[0] = 0;
            for (int iPiece = 1; iPiece < 8; iPiece++)
            {
                if (ChessSet[iPiece].Piece != null)
                {
                    for (int iCheckPiece = iPiece - 1; iCheckPiece >= 0; iCheckPiece--)
                    {
                        if (!PieceIsCloser(iPiece, PieceOrder[iCheckPiece]))
                        {
                            for (int iShufflePiece = iPiece - 1; iShufflePiece > iCheckPiece; iShufflePiece--)
                                PieceOrder[iShufflePiece + 1] = PieceOrder[iShufflePiece];
                            PieceOrder[iCheckPiece + 1] = iPiece;
                            break;
                        }
                        else if (iCheckPiece == 0)
                        {
                            for (int iShufflePiece = iPiece - 1; iShufflePiece >= 0; iShufflePiece--)
                                PieceOrder[iShufflePiece + 1] = PieceOrder[iShufflePiece];
                            PieceOrder[0] = iPiece;
                            break;
                        }
                    }
                }
                else PieceOrder[iPiece] = iPiece;
            }
        }

        /// <summary>Hub5.ChessBoard.PiecesRemaining: any slot still holds a piece.</summary>
        public virtual bool PiecesRemaining()
        {
            for (int i = 0; i < 8; i++) if (ChessSet[i].Piece != null) return true;
            return false;
        }

        /// <summary>
        /// Hub5.ChessBoard.PieceIsCloser: piece 1 is closer to Harry's square than piece 2 by the longer axis distance,
        /// then the shorter one (ties: closer); an empty piece 2 is always farther.
        /// </summary>
        public virtual bool PieceIsCloser(int iPiece1, int iPiece2)
        {
            Vector hp = GetPiecePosition(LocationOf(Player));
            if (ChessSet[iPiece2].Piece == null) return true;
            int l1, s1, l2, s2;
            Vector p1 = ChessSet[iPiece1].Position, p2 = ChessSet[iPiece2].Position;
            if (Abs(p1.X - hp.X) > Abs(p1.Y - hp.Y)) { l1 = Int(Abs(p1.X - hp.X)); s1 = Int(Abs(p1.Y - hp.Y)); }
            else { l1 = Int(Abs(p1.Y - hp.Y)); s1 = Int(Abs(p1.X - hp.X)); }
            if (Abs(p2.X - hp.X) > Abs(p2.Y - hp.Y)) { l2 = Int(Abs(p2.X - hp.X)); s2 = Int(Abs(p2.Y - hp.Y)); }
            else { l2 = Int(Abs(p2.Y - hp.Y)); s2 = Int(Abs(p2.X - hp.X)); }
            if (l1 > l2) return false;
            if (l1 < l2) return true;
            if (s1 > s2) return false;
            return true;
        }

        /// <summary>
        /// Hub5.ChessBoard.MovePiece: one square toward Harry on each axis. Free square: Harry there → the piece attacks
        /// halfway, Harry turns to it and dies (ChessDeath), combat; else the piece moves there. Occupied: halfway, the
        /// two pieces fight (attacker/defender), combat. The piece's board position is updated either way.
        /// </summary>
        public virtual void MovePiece(int iPiece)
        {
            Vector hp = GetPiecePosition(LocationOf(Player));
            Vector pos = ChessSet[iPiece].Position;
            if (hp.X > pos.X) pos.X += 1f; else if (hp.X < pos.X) pos.X -= 1f;
            if (hp.Y > pos.Y) pos.Y += 1f; else if (hp.Y < pos.Y) pos.Y -= 1f;

            var piece = ChessSet[iPiece].Piece;
            piece.bMoved = false;
            piece.ChessTargetLocation = GetPieceLocation(pos);
            if (SquareIsEmpty(pos))
            {
                if (pos.X == hp.X && pos.Y == hp.Y)
                {
                    piece.ChessTargetLocation = ((piece.ChessTargetLocation - piece.Location) / 2f) + piece.Location;
                    piece.DesiredRotation = ToRotator(LocationOf(Player) - piece.Location);
                    piece.GotoState("PieceAttacking");
                    iDefendingPiece = -1;
                    if (Player != null)
                    {
                        Player.DesiredRotation = ToRotator(piece.Location - Player.Location);
                        Player.GotoState("ChessDeath");
                    }
                    bCombat = true;
                }
                else
                {
                    piece.DesiredRotation = ToRotator(LocationOf(Player) - piece.Location);
                    piece.GotoState("PieceMoving");
                    bCombat = false;
                }
            }
            else
            {
                piece.ChessTargetLocation = ((piece.ChessTargetLocation - piece.Location) / 2f) + piece.Location;
                iDefendingPiece = GetPieceFromPosition(pos);
                var def = iDefendingPiece >= 0 ? ChessSet[iDefendingPiece].Piece : null;
                piece.DesiredRotation = ToRotator(LocationOf(def) - piece.Location);
                if (def != null) def.DesiredRotation = ToRotator(piece.Location - def.Location);
                piece.GotoState("PieceAttacking");
                def?.GotoState("PieceDefending");
                bCombat = true;
            }
            ChessSet[iPiece].Position = pos;
        }

        /// <summary>Hub5.ChessBoard.GetPiecePosition: the square (column X, row Y, 0..7) of a world location (truncated, clamped).</summary>
        public virtual Vector GetPiecePosition(Vector PieceLocation)
        {
            Vector rel = PieceLocation - Location;
            Vector pos = default;
            pos.X = Int((rel.X / CollisionWidth) * 4f + 4f);
            pos.Y = Int((rel.Y / CollisionRadius) * 4f + 4f);
            if (pos.X > 7f) pos.X = 7f;
            if (pos.X < 0f) pos.X = 0f;
            if (pos.Y > 7f) pos.Y = 7f;
            if (pos.Y < 0f) pos.Y = 0f;
            return pos;
        }

        /// <summary>Hub5.ChessBoard.GetPieceLocation: the centre of a square (z of the board).</summary>
        public virtual Vector GetPieceLocation(Vector PiecePosition)
        {
            Vector l;
            l.Z = 0f;
            l.X = ((PiecePosition.X - 4f) / 4f) * CollisionWidth + CollisionWidth / 8f;
            l.Y = ((PiecePosition.Y - 4f) / 4f) * CollisionRadius + CollisionRadius / 8f;
            return l + Location;
        }

        /// <summary>
        /// Hub5.ChessBoard.Touch: a Harry starts the game: standard camera 120 up, Harry in ChessMode with the move,
        /// no more touches; the (up to 8) chess pieces with their squares, sorted; Harry first steps to the centre of his
        /// square; GameActive. Not the original (co-op, AD1): the game is player 1's (a solo section).
        /// </summary>
        public override void Global_Touch(Actor other)
        {
            if (!other.IsA("baseharry")) return;
            // Not the original (co-op, M4.5 §0.2): any player Harry starts it, player 1's Harry plays it.
            var p1 = StoryEngine.FirstPlayerHarry(this);
            Player = p1 != null && CoopTargets.IsPlayerHarry(this, other) ? p1 : (baseHarry)other;
            if (Player.Cam != null)
            {
                Player.Cam.GotoState("StandardState");
                Player.Cam.CameraOffset = new Vector(0f, 0f, 120f);
            }
            XLevel.BeginSoloSection(SoloChess);
            Player.GotoState("ChessMode");
            if (H(Player) != null)
            {
                H(Player).bHarrysMove = true;
                H(Player).ChessTargetLocation = Vector.Zero;
            }
            Disable("Touch");

            int iPiece = 0;
            foreach (var piece in AllActors<ChessPiece>())
            {
                ChessSet[iPiece].Piece = piece;
                ChessSet[iPiece].Position = GetPiecePosition(piece.Location);
                iPiece++;
                if (iPiece > 7) break;
            }
            SortPieces();
            Vector hp = GetPiecePosition(Player.Location);
            if (H(Player) != null)
            {
                H(Player).ChessTargetLocation = GetPieceLocation(hp);
                H(Player).bChessMoving = true;
            }
            GotoState("GameActive");
        }

        /// <summary>Hub5.ChessBoard.GetPieceFromPosition: the piece (in PieceOrder) now standing on that square, -1 for none.</summary>
        public virtual int GetPieceFromPosition(Vector Square)
        {
            for (int i = 0; i < 8; i++)
            {
                var p = ChessSet[PieceOrder[i]].Piece;
                if (p == null) continue;
                Vector pos = GetPiecePosition(p.Location);
                if (pos.X == Square.X && pos.Y == Square.Y) return PieceOrder[i];
            }
            return -1;
        }

        /// <summary>Hub5.ChessBoard.SquareIsEmpty: no piece stands on that square (by the pieces' actual locations).</summary>
        public virtual bool SquareIsEmpty(Vector Square)
        {
            for (int i = 0; i < 8; i++)
            {
                var p = ChessSet[PieceOrder[i]].Piece;
                if (p == null) continue;
                Vector pos = GetPiecePosition(p.Location);
                if (pos.X == Square.X && pos.Y == Square.Y) return false;
            }
            return true;
        }

        /// <summary>Square <paramref name="i"/> (0..7, by yaw sector) as an X/Y step; false when off the board.</summary>
        static bool Step(ref Vector p, int i)
        {
            bool ok = true;
            switch (i)
            {
                case 0: if (p.X < 7f) p.X += 1f; else ok = false; break;
                case 1: if (p.X < 7f) p.X += 1f; else ok = false; if (p.Y < 7f) p.Y += 1f; else ok = false; break;
                case 2: if (p.Y < 7f) p.Y += 1f; else ok = false; break;
                case 3: if (p.X > 0f) p.X -= 1f; else ok = false; if (p.Y < 7f) p.Y += 1f; else ok = false; break;
                case 4: if (p.X > 0f) p.X -= 1f; else ok = false; break;
                case 5: if (p.X > 0f) p.X -= 1f; else ok = false; if (p.Y > 0f) p.Y -= 1f; else ok = false; break;
                case 6: if (p.Y > 0f) p.Y -= 1f; else ok = false; break;
                case 7: if (p.X < 7f) p.X += 1f; else ok = false; if (p.Y > 0f) p.Y -= 1f; else ok = false; break;
            }
            return ok;
        }

        /// <summary>
        /// Hub5.ChessBoard.ValidHarryMove: step HarrysPosition toward square iNewSquare (an axis at the edge makes the
        /// move invalid but the other axis still steps); a valid move onto a piece is undone and invalid.
        /// </summary>
        public virtual bool ValidHarryMove(int iNewSquare)
        {
            Vector orig = HarrysPosition;
            bool ok = Step(ref HarrysPosition, iNewSquare);
            if (ok && !SquareIsEmpty(HarrysPosition))
            {
                ok = false;
                HarrysPosition = orig;
            }
            return ok;
        }

        /// <summary>Hub5.ChessBoard.HarrysNewPosition: the square in direction iNewSquare (clamped at the edges), Harry's own when a piece is there.</summary>
        public virtual Vector HarrysNewPosition(int iNewSquare)
        {
            Vector p = HarrysPosition;
            Step(ref p, iNewSquare);
            if (!SquareIsEmpty(p)) p = HarrysPosition;
            return p;
        }

        /// <summary>Hub5.ChessBoard.PostBeginPlay (no Super): the help popup comes on Harry's second turn.</summary>
        public override void Global_PostBeginPlay() { iWait = 2; }

        /// <summary>Yaw sector of Harry's facing: ((yaw + 0xfff) &amp; 0xffff) · 8 / 0x10000.</summary>
        int Sector() => ((LocationYaw() + 0xfff) & 0xffff) * 8 / 0x10000;
        int LocationYaw() => Player != null ? Player.Rotation.Yaw : 0;

        /// <summary>state Hub5.ChessBoard.GameActive (ignores Touch).</summary>
        public partial class GameActive
        {
            /// <summary>Hub5.ChessBoard.GameActive.Tick: once Harry's first step is done, his move.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (ChessBoard)a;
                if (H(self.Player) != null && H(self.Player).bChessMoving) return;
                self.GotoState("HarrysMove");
            }
        }

        /// <summary>state Hub5.ChessBoard.HarrysMove (ignores Touch).</summary>
        public partial class HarrysMove
        {
            /// <summary>
            /// Hub5.ChessBoard.HarrysMove.BeginState: standard camera 120 up; on the second turn the help popup
            /// (ingame_help_25, 10 s); no pieces left → EndGame; else Harry in ChessMode and the flared square on the
            /// square he faces.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (ChessBoard)a;
                var cam = self.Player?.Cam;
                if (cam != null)
                {
                    cam.GotoState("StandardState");
                    cam.CameraOffset = new Vector(0f, 0f, 120f);
                }
                self.iWait--;
                if (self.iWait == 0 && self.Player?.myHUD is baseHud hud)
                {
                    hud.ShowPopup(typeof(baseWarning));
                    if (hud.curPopup is baseWarning w)
                    {
                        w.DisplayText = "ingame_help_25";
                        w.DisplayKey = "ingame_help_25";   // Localize("all", "ingame_help_25", "Pickup") when drawn
                        w.LifeSpan = 10f;
                    }
                }
                if (!self.PiecesRemaining())
                {
                    self.GotoState("EndGame");
                    return;
                }
                self.Player?.GotoState("ChessMode");
                int iNewSquare = self.Sector();
                Vector sq = self.GetPieceLocation(self.HarrysNewPosition(iNewSquare));
                self.SelectSquare = (HP.Game.HP1.HProps.ChessSelectFlaredSquare)self.Spawn(typeof(HP.Game.HP1.HProps.ChessSelectFlaredSquare), null, default, sq);
            }

            /// <summary>
            /// Hub5.ChessBoard.HarrysMove.Tick: Harry's square; forward pressed (bChessMoving without a target): a valid
            /// step gets the target square, an invalid one cancels; otherwise the flared square follows his facing; when
            /// his move is over, the pieces move.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (ChessBoard)a;
                var h = H(self.Player);
                self.HarrysPosition = self.GetPiecePosition(LocationOf(self.Player));
                if (self.Player?.myHUD is baseHud hud)
                {
                    hud.DebugValX = Int(self.HarrysPosition.X);
                    hud.DebugValY = Int(self.HarrysPosition.Y);
                }
                int iNewSquare = self.Sector();
                if (h != null && h.bChessMoving && h.ChessTargetLocation == Vector.Zero)
                {
                    if (self.ValidHarryMove(iNewSquare)) h.ChessTargetLocation = self.GetPieceLocation(self.HarrysPosition);
                    else h.bChessMoving = false;
                }
                else if (h == null || !h.bChessMoving)
                {
                    Vector sq = self.GetPieceLocation(self.HarrysNewPosition(iNewSquare));
                    self.SelectSquare?.SetLocation(sq);
                }
                if (h == null || !h.bHarrysMove)
                {
                    self.SelectSquare?.Destroy();
                    self.GotoState("ChessPiecesMove");
                }
            }
        }

        /// <summary>state Hub5.ChessBoard.ChessPiecesMove (ignores Touch).</summary>
        public partial class ChessPiecesMove
        {
            /// <summary>Hub5.ChessBoard.ChessPiecesMove.BeginState: cut-scene HUD, first piece, slower camera turns, re-sort.</summary>
            public override void BeginState(Actor a)
            {
                var self = (ChessBoard)a;
                if (self.Player?.myHUD is baseHud hud) hud.bCutSceneMode = true;
                self.iPieceMove = 0;
                self.Player?.Cam?.SetCameraRotSpeed(0.5f);
                self.SortPieces();
            }

            /// <summary>
            /// Hub5.ChessBoard.ChessPiecesMove.Tick: the current piece (in PieceOrder): when it has moved — after combat
            /// with Harry Harry dies (stateDead) and the game ends, after combat between pieces both explode — next
            /// piece; when it has no target yet, MovePiece and the cut camera on it (200 up); empty slots are skipped.
            /// After the 8th: Harry's move again (normal camera turns, no cut-scene HUD).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (ChessBoard)a;
                var piece = self.ChessSet[self.PieceOrder[self.iPieceMove]].Piece;
                if (piece != null)
                {
                    if (piece.bMoved)
                    {
                        piece.bMoved = false;
                        if (self.bCombat)
                        {
                            if (self.iDefendingPiece == -1)
                            {
                                if (self.Player != null)
                                {
                                    self.Player.bAllowHarryToDie = true;
                                    self.Player.GotoState("stateDead");
                                }
                                self.GotoState("EndGame");
                            }
                            else
                            {
                                piece.Explode();
                                self.ChessSet[self.iDefendingPiece].Piece?.Explode();
                                self.ChessSet[self.PieceOrder[self.iPieceMove]].Piece = null;
                                self.ChessSet[self.iDefendingPiece].Piece = null;
                            }
                        }
                        self.iPieceMove++;
                    }
                    else if (piece.ChessTargetLocation == Vector.Zero)
                    {
                        self.MovePiece(self.PieceOrder[self.iPieceMove]);
                        var cam = self.Player?.Cam;
                        if (cam != null)
                        {
                            cam.GotoState("CutState");
                            cam.DirectionActor = self.ChessSet[self.PieceOrder[self.iPieceMove]].Piece;
                            cam.CameraOffset = new Vector(0f, 0f, 200f);
                        }
                    }
                }
                else self.iPieceMove++;

                if (self.iPieceMove > 7)
                {
                    var h = H(self.Player);
                    if (h != null)
                    {
                        h.bHarrysMove = true;
                        h.ChessTargetLocation = Vector.Zero;
                    }
                    self.Player?.Cam?.SetCameraRotSpeed(1.0f);
                    if (self.Player?.myHUD is baseHud hud) hud.bCutSceneMode = false;
                    if (self.Player?.Cam != null) self.Player.Cam.DirectionActor = null;
                    self.GotoState("HarrysMove");
                }
            }
        }

        /// <summary>state Hub5.ChessBoard.EndGame (ignores Touch).</summary>
        public partial class EndGame
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.ChessBoard.EndGame code: no pieces left (won): trigger every actor tagged Event (the exit cut scene),
            /// camera offset 0, Harry walks, the board is destroyed; else (lost) look again every second.
            /// Not the original (co-op): the chess solo section ends with the win.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChessBoard)a;
                switch (pc)
                {
                    case 0:
                        if (!self.PiecesRemaining())
                        {
                            if (!self.Event.IsNone)
                                foreach (var x in self.AllActors<Actor>(self.Event)) { self.A = x; x.Trigger(self.Player, self.Player); }
                            if (self.Player?.Cam != null) self.Player.Cam.CameraOffset = Vector.Zero;
                            self.XLevel.EndSoloSection(SoloChess);
                            self.Player?.GotoState("playerwalking");
                            self.Destroy();
                            return Stop;
                        }
                        goto case 1;
                    case 1:
                        self.Sleep(1.0f);
                        return 0;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub5.ChessPiece (work/hp1/src/Hub5/ChessPiece.uc) and its 8 subclasses (Rook/Bishop/King/Pawn ×
    /// Black/White: PostBeginPlay sets the colour): idle gestures, a move one square (PieceMoving, trail), the fight
    /// (PieceAttacking moves halfway and fights at least 4 s, PieceDefending fights), the explosion into chunks.
    /// Sound names follow the shipped Hub5.u imports (HPSounds.Hub5_sfx).
    /// </summary>
    public partial class ChessPiece
    {
        /// <summary>Hub5.ChessPiece.PlayAttackSound: one of 13 sword and 6 swipe sounds (Rand(19)).</summary>
        public virtual void PlayAttackSound()
        {
            int r = Rand(19);
            string[] snd =
            {
                "sword1", "sword2", "Sword3", "sword4", "Sword5", "sword6", "sword7", "sword8", "sword9", "sword10", "Sword11",
                "Sword12", "Sword13", "swordswipe1", "swordswipe2", "swordswipe3", "swordswipe4", "swordswipe5", "swordswipe6",
            };
            PlaySound("HPSounds.Hub5_sfx." + snd[r]);
        }

        /// <summary>Hub5.ChessPiece.explode: the explosion sound and particles, the colour's chunks, destroyed.</summary>
        public virtual void Explode()
        {
            PlaySound("HPSounds.Hub5_sfx.chess_piece_explode");
            Spawn(typeof(HP.Game.HP1.HPParticle.ChessExplo), null, default, Location);
            if (bPieceWhite) explodeWhite();
            else explodeBlack();
            Destroy();
        }

        void Chunks(System.Type a, System.Type b, System.Type c)
        {
            Vector start = Location + new Vector(0f, 0f, 50f);
            Velocity *= 0.5f;
            foreach (var t in new[] { a, b, c, a, b, c })
            {
                var f = Spawn(t, null, default, start);
                int x = Rand(400) - 200, y = Rand(400) - 200, z = Rand(200) + 50;
                if (f == null) continue;   // Accessed None: the draws above are made by the vec() arguments anyway
                f.SetPhysics(EPhysics.PHYS_Falling);
                f.Velocity = new Vector(x, y, z);
            }
        }

        /// <summary>Hub5.ChessPiece.explodeWhite: six white chunks (1, 2, 3, 1, 2, 3) flying up at random.</summary>
        public virtual void explodeWhite() => Chunks(typeof(HP.Game.HP1.HProps.ChessWhiteChunk1), typeof(HP.Game.HP1.HProps.ChessWhiteChunk2), typeof(HP.Game.HP1.HProps.ChessWhiteChunk3));

        /// <summary>Hub5.ChessPiece.explodeBlack: six black chunks.</summary>
        public virtual void explodeBlack() => Chunks(typeof(HP.Game.HP1.HProps.ChessBlackChunk1), typeof(HP.Game.HP1.HProps.ChessBlackChunk2), typeof(HP.Game.HP1.HProps.ChessBlackChunk3));

        /// <summary>auto state Hub5.ChessPiece.idle.</summary>
        public partial class Idle
        {
            /// <summary>Hub5.ChessPiece.idle.BeginState: 'gesture_left'.</summary>
            public override void BeginState(Actor a) => a.PlayAnim("gesture_left");

            /// <summary>Hub5.ChessPiece.idle.AnimEnd: the next gesture, right or left (Rand(2)).</summary>
            public override void AnimEnd(Actor a)
            {
                if (a.Rand(2) == 0) a.PlayAnim("gesture_right");
                else a.PlayAnim("gesture_left");
            }
        }

        /// <summary>state Hub5.ChessPiece.PieceMoving.</summary>
        public partial class PieceMoving
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.ChessPiece.PieceMoving code: 'advance', the move sound, a trail following the piece; every 0.1 s MoveTo
            /// the target until the piece stands still there (velocity 0): moved, no target, trail off, idle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChessPiece)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("advance");
                        self.PlaySound("HPSounds.Hub5_sfx.chess_piece_move");
                        self.Trail = (HP.Game.HP1.HPParticle.ChessTrail)self.Spawn(typeof(HP.Game.HP1.HPParticle.ChessTrail), null, default, self.Location);
                        if (self.Trail != null)
                        {
                            self.Trail.SetPhysics(EPhysics.PHYS_Trailer);
                            self.Trail.SetOwner(self);
                            self.Trail.SetPhysics(EPhysics.PHYS_Trailer);   // AttachToOwner (KW native): follows the owner
                        }
                        goto case 1;
                    case 1:
                        if (self.ChessTargetLocation != Vector.Zero)
                        {
                            self.MoveTo(self.ChessTargetLocation);
                            return 10;
                        }
                        goto case 11;
                    case 10:
                        if (self.Velocity.Size() == 0f)
                        {
                            self.bMoved = true;
                            self.ChessTargetLocation = Vector.Zero;
                            self.Trail?.Shutdown();
                            self.GotoState("idle");
                            return Stop;
                        }
                        goto case 11;
                    case 11:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.ChessPiece.PieceAttacking.</summary>
        public partial class PieceAttacking
        {
            /// <summary>Hub5.ChessPiece.PieceAttacking.Tick: the fight clock; a sword sound every 0.75 s.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (ChessPiece)a;
                self.fCombatTime += deltatime;
                if (self.fCombatTime > self.fOldTime + 0.75f)
                {
                    self.PlayAttackSound();
                    self.fOldTime = self.fCombatTime;
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub5.ChessPiece.PieceAttacking code: loop 'Attack', clock 0; every 0.1 s MoveTo the (halfway) target until
            /// standing still and fighting for over 4 s: moved, no target, idle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChessPiece)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Attack");
                        self.fCombatTime = 0f;
                        self.fOldTime = 0f;
                        goto case 1;
                    case 1:
                        if (self.ChessTargetLocation != Vector.Zero)
                        {
                            self.MoveTo(self.ChessTargetLocation);
                            return 10;
                        }
                        goto case 11;
                    case 10:
                        if (self.Velocity.Size() == 0f && self.fCombatTime > 4f)
                        {
                            self.bMoved = true;
                            self.ChessTargetLocation = Vector.Zero;
                            self.GotoState("idle");
                            return Stop;
                        }
                        goto case 11;
                    case 11:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.ChessPiece.PieceDefending.</summary>
        public partial class PieceDefending
        {
            /// <summary>Hub5.ChessPiece.PieceDefending.Tick: the fight clock; a sword sound every second.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (ChessPiece)a;
                self.fCombatTime += deltatime;
                if (self.fCombatTime > self.fOldTime + 1f)
                {
                    self.PlayAttackSound();
                    self.fOldTime = self.fCombatTime;
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub5.ChessPiece.PieceDefending code: loop 'Attack', clock 0, then wait (until it explodes).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChessPiece)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Attack");
                        self.fCombatTime = 0f;
                        self.fOldTime = 0f;
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    public partial class KingBlack { /// <summary>Hub5.KingBlack.PostBeginPlay: black, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = false; base.Global_PostBeginPlay(); } }
    public partial class KingWhite { /// <summary>Hub5.KingWhite.PostBeginPlay: white, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = true; base.Global_PostBeginPlay(); } }
    public partial class PawnBlack { /// <summary>Hub5.PawnBlack.PostBeginPlay: black, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = false; base.Global_PostBeginPlay(); } }
    public partial class PawnWhite { /// <summary>Hub5.PawnWhite.PostBeginPlay: white, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = true; base.Global_PostBeginPlay(); } }
    public partial class RookBlack { /// <summary>Hub5.RookBlack.PostBeginPlay: black, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = false; base.Global_PostBeginPlay(); } }
    public partial class RookWhite { /// <summary>Hub5.RookWhite.PostBeginPlay: white, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = true; base.Global_PostBeginPlay(); } }
    public partial class BishopBlack { /// <summary>Hub5.BishopBlack.PostBeginPlay: black, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = false; base.Global_PostBeginPlay(); } }
    public partial class BishopWhite { /// <summary>Hub5.BishopWhite.PostBeginPlay: white, then Super.</summary>
        public override void Global_PostBeginPlay() { bPieceWhite = true; base.Global_PostBeginPlay(); } }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// state HarryPotter.Harry.ChessMode (ignores SeePlayer, HearNoise, Bump): Harry on the chess board. No casting;
        /// on his move forward only requests the step (bChessMoving) and the state code walks him to the target square
        /// (MoveTo); when he stands still there his move is over (bHarrysMove off). Otherwise he can only turn.
        /// </summary>
        public partial class ChessMode
        {
            /// <summary>HarryPotter.Harry.ChessMode.AltFire: nothing.</summary>
            public override void AltFire(baseHarry self, float F) { }

            /// <summary>HarryPotter.Harry.ChessMode.AnimEnd: PlayerWalking's AnimEnd (same code).</summary>
            public override void AnimEnd(Actor a) => PlayerWalking.WalkingAnimEnd((Harry)a);

            /// <summary>HarryPotter.Harry.ChessMode.PlayerTick: the pending kill, PlayerMove, a carried actor in the hand.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                if (self.bTempKillHarry)
                {
                    self.bTempKillHarry = false;
                    self.KillHarry(true);
                }
                self.PlayerMove(DeltaTime);
                if (self.CarryingActor != null)
                {
                    self.UpdateHandCoords();
                    self.CarryingActor.SetLocation(self.WeaponLoc);
                    self.CarryingActor.SetRotation(self.WeaponRot);
                }
            }

            /// <summary>
            /// HarryPotter.Harry.ChessMode.PlayerMove: no backward input, no jump; not his move → nothing; forward on his
            /// move → request the step and stop; else PlayerWalking's turning (no fixed-facing case) and ProcessMove.
            /// </summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                if (self.aForward < 0f) self.aForward = 0f;
                self.bPressedJump = false;
                if (self.bHarrysMove)
                {
                    if (self.aForward > 0f)
                    {
                        self.bChessMoving = true;
                        return;
                    }
                }
                else return;

                if (self.bReverseInput)
                {
                    self.aTurn = -self.aTurn;
                    self.aStrafe = -self.aStrafe;
                }
                self.aForward *= 0.08f;
                if (self.Physics == EPhysics.PHYS_Falling || self.bLockedOnTarget)
                {
                    self.aStrafe *= 0.08f * 2f;
                    self.aTurn = 0f;
                }
                else
                {
                    self.aStrafe = 0f;
                    self.aTurn *= 0.24f;
                }
                self.aLookUp *= 0f;
                self.aSideMove *= 0.1f;
                if (self.bKeepStationary)
                {
                    self.aForward = 0f;
                    self.aStrafe = 0f;
                }

                Vector X, Y, Z, NewAccel;
                if (self.bLockedOnTarget)
                {
                    if (self.aForward < 0f) self.aForward *= 2f;
                    NewAccel = self.ProcessAccel();
                }
                else
                {
                    GetAxes(self.Rotation, out X, out Y, out Z);
                    if (self.bScreenRelativeMovement && self.Cam != null)
                    {
                        GetAxes(self.Cam.Rotation, out X, out Y, out Z);
                        NewAccel = self.aForward * X + self.aSideMove * Y;
                        if (NewAccel != Vector.Zero) self.ScreenRelativeMovementYaw = ToRotator(NewAccel).Yaw;
                    }
                    else NewAccel = self.aForward * X + self.aStrafe * Y;
                }
                NewAccel.Z = 0f;
                Rotator OldRotation = self.Rotation;
                if (!self.bLockedOnTarget) self.UpdateRotation(DeltaTime, 1f);
                self.ProcessMove(DeltaTime, NewAccel, EDodgeDir.DODGE_None, OldRotation - self.Rotation);
            }

            /// <summary>HarryPotter.Harry.ChessMode.ProcessMove: PlayerWalking's ProcessMove (same code).</summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => PlayerWalking.WalkingProcessMove((Harry)p, DeltaTime, NewAccel, DeltaRot);

            /// <summary>HarryPotter.Harry.ChessMode.EndState.</summary>
            public override void EndState(Actor a)
            {
                var self = (Harry)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.Harry.ChessMode code: PlayerWalking's start (walking physics, idle anim, the camera); then every
            /// 0.01 s: on his move with a step target, walk there (MoveTo); standing still there → breathe, the move is
            /// over, DesiredRotation reset.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                switch (pc)
                {
                    case 0:
                        self.DebugState();
                        self.WalkBob = Vector.Zero;
                        self.DodgeDir = EDodgeDir.DODGE_None;
                        self.bIsCrouching = false;
                        self.bIsTurning = false;
                        self.bPressedJump = false;
                        if (self.Physics != EPhysics.PHYS_Falling) self.SetPhysics(EPhysics.PHYS_Walking);
                        if (!self.IsAnimating()) self.PlayWaiting();
                        self.Cam = self.FirstCameraFor();   // first BaseCam; co-op: the Harry's own (see FirstCameraFor)
                        goto case 1;
                    case 1:
                        if (self.bHarrysMove && self.bChessMoving && self.ChessTargetLocation != Vector.Zero)
                        {
                            self.PlayWalking();
                            self.MoveTo(self.ChessTargetLocation);
                            return 10;
                        }
                        goto case 11;
                    case 10:
                        if (self.Velocity.Size() == 0f)
                        {
                            self.LoopAnim("breath", 0.4f + 0.4f * self.FRand(), 0.25f, 0f, self.HarryAnimType);
                            self.bHarrysMove = false;
                            self.bChessMoving = false;
                            self.DesiredRotation = new Rotator(0, 0, 0);
                        }
                        goto case 11;
                    case 11:
                        self.Sleep(0.01f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.Harry.ChessDeath: a piece reached Harry — KillHarry(true).</summary>
        public partial class ChessDeath
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.ChessDeath code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                if (pc == 0)
                {
                    self.DebugState();
                    self.KillHarry(true);
                }
                return Stop;
            }
        }
    }
}
