using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>M4.5 chess (Lev5_Chess): ChessBoard, the pieces and Harry's ChessMode.</summary>
public partial class M45SystemsTests
{
    static readonly InputFrame Forward = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, 1f / 60f);

    /// <summary>Lev5_Chess with Harry put on the board's north row (touching it) and his first step done.</summary>
    static World StartChess(out Harry h, out ChessBoard board, ITestOutputHelper o = null, Action<World> onTick = null)
    {
        var w = LoadTut3(out h, "Lev5_Chess");
        board = w.AllActors<ChessBoard>().Single();
        // As played: the arrival cut scene at the board (CutScene1: Ron and Hermione talk, Harry turns to the board),
        // then Harry walks onto it (the board is a trigger: its Touch starts the game).
        var cut = (CutScene)w.FindActor("CutScene1");
        cut.Touch(h);
        for (int i = 0; i < 60 * 120 && (cut.bPlaying || !h.IsInState("PlayerWalking")); i++) Run(w, 1);
        Assert.False(cut.bPlaying, "CutScene1 did not end");
        int yaw = (board.Location - h.Location).Rotation().Yaw;
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
        for (int i = 0; i < 600 && board.IsInState("NormalTrigger"); i++) Run(w, 1, Forward);
        o?.WriteLine($"board {board.Location} touched at harry {h.Location} square {board.GetPiecePosition(h.Location)} state {board.GetStateName()}");
        Assert.False(board.IsInState("NormalTrigger"), "Harry did not reach the board");
        // Harry's first step to the centre of his square ends "his move": the pieces move first, then it is his turn.
        var b = board;
        bool pieces = false;
        for (int i = 0; i < 60 * 60 && !(pieces && b.IsInState("HarrysMove")); i++)
        {
            Run(w, 1);
            pieces |= b.IsInState("ChessPiecesMove");
            onTick?.Invoke(w);
        }
        o?.WriteLine($"harry {h.Location} square {board.GetPiecePosition(h.Location)} state {board.GetStateName()}");
        Assert.True(board.IsInState("HarrysMove"), board.GetStateName().Text);
        return w;
    }

    static void Face(Harry h, int sector)
    {
        int yaw = sector * 0x10000 / 8;
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
    }

    /// <summary>Lev5_Chess ticks 600 frames; no chess function unported (also while a game runs).</summary>
    [SkippableFact]
    public void ChessMapTicksWithoutUnportedChessFunctions()
    {
        Unported.Reset();
        var w = StartChess(out _, out _);
        Run(w, 600);
        foreach (var kv in Unported.Calls()) _o.WriteLine($"{kv.Key} {kv.Value}");
        Assert.Empty(Unported.Calls().Where(kv => kv.Key.StartsWith("Hub5.") || kv.Key.Contains("ChessMode") || kv.Key.Contains("ChessDeath")));
    }

    /// <summary>
    /// The board: 8 pieces found and sorted by nearness to Harry; Harry in ChessMode at the centre of his square;
    /// the flared square sits on the square his facing sector points at; colours by class.
    /// </summary>
    [SkippableFact]
    public void ChessBoardStartsTheGame()
    {
        var w = StartChess(out var h, out var board, _o);
        Assert.True(h.IsInState("ChessMode"), h.GetStateName().Text);
        Assert.True(h.bHarrysMove);
        Assert.Equal(w.AllActors<ChessPiece>().Count(p => !p.bDeleteMe), board.ChessSet.Count(s => s.Piece != null));
        Assert.Equal(Enumerable.Range(0, 8).ToArray(), board.PieceOrder.OrderBy(x => x).ToArray());
        for (int i = 1; i < 8; i++)
            Assert.False(board.PieceIsCloser(board.PieceOrder[i], board.PieceOrder[i - 1]) && !board.PieceIsCloser(board.PieceOrder[i - 1], board.PieceOrder[i]),
                $"order {string.Join(",", board.PieceOrder)}");
        var pos = board.GetPiecePosition(h.Location);
        var centre = board.GetPieceLocation(pos);
        Assert.True(UScriptVSize2D(h.Location - centre) < 20f, $"Harry {h.Location} centre {centre}");
        Assert.NotNull(board.SelectSquare);
        foreach (var p in w.AllActors<ChessPiece>())
            Assert.Equal(p.GetType().Name.Contains("White"), p.bPieceWhite);
        Assert.Equal(new Name("Chess"), w.Level.SoloSection);
    }

    static float UScriptVSize2D(Vector v) { v.Z = 0f; return v.Size(); }

    /// <summary>
    /// One turn: Harry faces south (sector 6) and presses forward: he walks one square; then every piece steps one
    /// square toward him (PieceMoving, trails) and it is his move again.
    /// </summary>
    [SkippableFact]
    public void HarryStepsAndThePiecesFollow()
    {
        var w = StartChess(out var h, out var board, _o);
        var before = board.GetPiecePosition(h.Location);
        var piecesBefore = w.AllActors<ChessPiece>().ToDictionary(p => p, p => board.GetPiecePosition(p.Location));
        Face(h, 4);   // west: −X
        Run(w, 3);
        Run(w, 1, Forward);
        var states = new List<string> { board.GetStateName().Text };
        for (int i = 0; i < 60 * 60; i++)
        {
            Run(w, 1);
            var n = board.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            if (states.Count >= 3 && n == "HarrysMove") break;
        }
        _o.WriteLine(string.Join(" > ", states));
        var after = board.GetPiecePosition(h.Location);
        _o.WriteLine($"Harry square {before} → {after}");
        Assert.Equal(new[] { "HarrysMove", "ChessPiecesMove", "HarrysMove" }, states);
        Assert.Equal(before.X - 1f, after.X);
        Assert.Equal(before.Y, after.Y);
        int moved = 0;
        foreach (var kv in piecesBefore)
        {
            if (kv.Key.bDeleteMe) { moved++; continue; }
            var now = board.GetPiecePosition(kv.Key.Location);
            Assert.True(Math.Abs(now.X - kv.Value.X) <= 1f && Math.Abs(now.Y - kv.Value.Y) <= 1f, $"{kv.Key.ObjectName} {kv.Value} → {now}");
            if (now != kv.Value) moved++;
        }
        Assert.True(moved >= 4, $"only {moved} pieces moved");
        Assert.True(h.bHarrysMove);
    }

    /// <summary>
    /// Harry steps toward the nearest piece each turn (an occupied square is refused, another sector is tried): a piece
    /// reaching his square kills him (ChessDeath → KillHarry → stateDead) and the game ends.
    /// </summary>
    [SkippableFact]
    public void APieceReachingHarryKillsHim()
    {
        var w = StartChess(out var h, out var board, _o);
        bool death = false;
        for (int turn = 0; turn < 20 && !h.IsInState("stateDead"); turn++)
        {
            for (int i = 0; i < 60 * 60 && !board.IsInState("HarrysMove") && !h.IsInState("stateDead"); i++)
            {
                Run(w, 1);
                death |= h.IsInState("ChessDeath");
            }
            if (h.IsInState("stateDead")) break;
            var hp = board.GetPiecePosition(h.Location);
            var near = board.ChessSet.Where(s => s.Piece != null).OrderBy(s => Math.Max(Math.Abs(s.Position.X - hp.X), Math.Abs(s.Position.Y - hp.Y))).First();
            int best = (int)Math.Round(Math.Atan2(near.Position.Y - hp.Y, near.Position.X - hp.X) / (Math.PI / 4));
            foreach (int d in new[] { 0, 1, -1, 2, -2, 3, -3, 4 })
            {
                int sector = ((best + d) % 8 + 8) % 8;
                Face(h, sector);
                Run(w, 2);
                Run(w, 1, Forward);
                Run(w, 2);
                if (h.bChessMoving || !h.bHarrysMove) break;
            }
            for (int i = 0; i < 60 * 10 && board.IsInState("HarrysMove"); i++) Run(w, 1);
        }
        for (int i = 0; i < 60 * 20 && !board.IsInState("EndGame"); i++) { Run(w, 1); death |= h.IsInState("ChessDeath"); }
        _o.WriteLine($"Harry {h.GetStateName()} board {board.GetStateName()} pieces {board.ChessSet.Count(s => s.Piece != null)}");
        Assert.True(h.IsInState("stateDead"), h.GetStateName().Text);
        Assert.True(board.IsInState("EndGame"));
    }

    /// <summary>
    /// Pieces stepping into each other fight (PieceAttacking / PieceDefending) and both explode into six chunks each —
    /// it happens in the very first turn of the shipped board; with no piece left the board fires ExitCutscene
    /// (CutScene2 → CHANGELEVEL lev5_final), Harry walks and the solo section ends.
    /// </summary>
    [SkippableFact]
    public void PiecesExplodeAndTheWinRunsTheExit()
    {
        bool attack = false, defend = false;
        int chunks = 0;
        var w = StartChess(out var h, out var board, _o, ww =>
        {
            chunks = Math.Max(chunks, ww.AllActors<Actor>().Count(x => x.GetType().Name.Contains("Chunk")));
            foreach (var p in ww.AllActors<ChessPiece>())
            {
                attack |= p.IsInState("PieceAttacking");
                defend |= p.IsInState("PieceDefending");
            }
        });
        int left = board.ChessSet.Count(s => s.Piece != null);
        _o.WriteLine($"after the first turn: {left} pieces, {chunks} chunks, attack {attack} defend {defend}");
        Assert.True(left < 8);
        Assert.True(attack && defend);
        Assert.True(chunks >= 6, "chunks " + chunks);   // they fall through the floor (bCollideWorld off) and are gone within a second
        // The rest explode (as if the game were played out), then Harry's turn: EndGame.
        foreach (var p in w.AllActors<ChessPiece>().ToList()) p.Explode();
        for (int k = 0; k < 8; k++) board.ChessSet[k].Piece = null;
        h.bHarrysMove = false;   // his move ends: the (empty) pieces turn, then HarrysMove.BeginState finds no piece → EndGame
        for (int i = 0; i < 60 * 60 && Hp1LevelFlow.PendingTravel(w) == null; i++) Run(w, 1);
        _o.WriteLine($"board {board.GetStateName()} del {board.bDeleteMe} static {board.bStatic} nodelete {board.bNoDelete} travel {Hp1LevelFlow.PendingTravel(w)} solo {w.Level.SoloSection}");
        Assert.True(board.bDeleteMe);
        Assert.True(w.Level.SoloSection.IsNone);
        Assert.Equal("lev5_final", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }
}
