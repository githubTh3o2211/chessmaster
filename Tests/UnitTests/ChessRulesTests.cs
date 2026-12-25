using ChessMaster.ChessCore;
using Xunit;

namespace UnitTests;

public class ChessRulesTests
{
    // Referenzwerte: https://www.chessprogramming.org/Perft_Results
    [Theory]
    [InlineData(Position.StartFen, 4, 197281)]
    [InlineData("r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1", 3, 97862)]
    [InlineData("8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1", 5, 674624)]
    [InlineData("r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1", 4, 422333)]
    [InlineData("rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8", 4, 2103487)]
    [InlineData("r4rk1/1pp1qppp/p1np1n2/2b1p1B1/2B1P1b1/P1NP1N2/1PP1QPPP/R4RK1 w - - 0 10", 3, 89890)]
    public void Perft_matches_reference(string fen, int depth, long expected) => Assert.Equal(expected, new Position(fen).Perft(depth));

    [Fact]
    public void Random_games_agree_with_independent_library()
    {
        var rng = new Random(20261225);
        for (int g = 0; g < 60; g++)
        {
            var ours = new ChessGame();
            var theirs = new Chess.ChessBoard { AutoEndgameRules = Chess.AutoEndgameRules.None };
            for (int i = 0; i < 120 && !ours.IsOver; i++)
            {
                Assert.Equal(theirs.Moves(false, false).Length, ours.LegalMoves.Count);
                var move = ours.LegalMoves[rng.Next(ours.LegalMoves.Count)];
                Assert.True(ours.TryMove(move, out var record));
                Assert.True(theirs.Move(record.San), $"{record.San} in {record.FenBefore}");
                Assert.Equal(theirs.ToFen().Split(' ')[0], ours.Fen.Split(' ')[0]);
                Assert.Equal(theirs.ToFen().Split(' ')[2], ours.Fen.Split(' ')[2]);
            }
        }
    }

    [Fact]
    public void Undo_restores_every_position()
    {
        var rng = new Random(7);
        for (int g = 0; g < 40; g++)
        {
            var game = new ChessGame();
            var fens = new List<string>();
            while (!game.IsOver && game.Ply < 150)
            {
                fens.Add(game.Fen);
                Assert.True(game.TryMove(game.LegalMoves[rng.Next(game.LegalMoves.Count)], out _));
            }
            for (int i = fens.Count - 1; i >= 0; i--) { Assert.True(game.Undo()); Assert.Equal(fens[i], game.Fen); }
            Assert.False(game.Undo());
        }
    }

    private static ChessGame Play(string sans, string fen = null)
    {
        var game = new ChessGame(fen);
        foreach (var san in sans.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Assert.True(game.TryMoveSan(san, out _), san);
        return game;
    }

    [Fact]
    public void Castling_both_sides_moves_rook()
    {
        const string fen = "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1";
        var game = Play("O-O O-O-O", fen);
        Assert.Equal("2kr3r/8/8/8/8/8/8/R4RK1 w - - 2 2", game.Fen);
        Assert.True(game.History[0].IsCastle);
        Assert.Equal((7, 5), (game.History[0].RookFrom, game.History[0].RookTo));
        Assert.Equal((56, 59), (game.History[1].RookFrom, game.History[1].RookTo));
    }

    [Theory]
    [InlineData("r3k2r/8/8/8/4r3/8/8/R3K2R w KQkq - 0 1", "e1g1")]  // im Schach
    [InlineData("4k3/8/8/8/5r2/8/8/R3K2R w KQ - 0 1", "e1g1")]       // ueber angegriffenes Feld
    [InlineData("4k3/8/8/8/6r1/8/8/R3K2R w KQ - 0 1", "e1g1")]       // auf angegriffenes Feld
    [InlineData("4k3/8/8/8/8/8/8/RN2K2R w KQ - 0 1", "e1c1")]        // Feld b1 besetzt
    [InlineData("4k3/8/8/8/8/8/8/R3K2R w - - 0 1", "e1g1")]          // kein Recht mehr
    public void Castling_is_rejected(string fen, string uci) => Assert.False(new ChessGame(fen).TryMove(uci, out _));

    [Fact]
    public void Queenside_castling_allowed_when_only_b_file_attacked() =>
        Assert.True(new ChessGame("1r2k3/8/8/8/8/8/8/R3K3 w Q - 0 1").TryMove("e1c1", out _));

    [Fact]
    public void Castling_right_lost_after_rook_captured()
    {
        var game = Play("Bxh8 Kf7", "4k2r/8/8/8/8/8/PB6/4K3 w k - 0 1");
        Assert.Equal("-", game.Fen.Split(' ')[2]);
    }

    [Fact]
    public void En_passant_only_immediately()
    {
        var game = Play("e4 a6 e5 d5");
        Assert.Equal("d6", game.Fen.Split(' ')[3]);
        Assert.True(game.TryMove("e5d6", out var r));
        Assert.True(r.IsEnPassant);
        Assert.Equal("exd6", r.San);
        Assert.Equal(35, r.CapturedSquare);
        Assert.False(Play("e4 a6 e5 d5 h3 h6").TryMove("e5d6", out _));
    }

    [Fact]
    public void En_passant_is_illegal_when_it_exposes_the_king()
    {
        var game = new ChessGame("8/8/8/K2pP2q/8/8/8/7k w - d6 0 1");
        Assert.False(game.TryMove("e5d6", out _));
        Assert.Equal("-", game.Fen.Split(' ')[3]);
    }

    [Theory]
    [InlineData("a7a8q", "a8=Q+")]
    [InlineData("a7a8r", "a8=R+")]
    [InlineData("a7a8b", "a8=B")]
    [InlineData("a7a8n", "a8=N")]
    public void Promotion_to_all_pieces(string uci, string san)
    {
        var game = new ChessGame("4k3/P7/8/8/8/8/8/4K3 w - - 0 1");
        Assert.True(game.NeedsPromotion(48, 56));
        Assert.False(game.TryMove("a7a8", out _));
        Assert.True(game.TryMove(uci, out var r));
        Assert.Equal(san, r.San);
    }

    [Fact]
    public void Fools_mate()
    {
        var game = Play("f3 e5 g4 Qh4");
        Assert.Equal((GameStatus.Checkmate, "0-1", "Qh4#"), (game.Status, game.Result, game.LastMove.San));
        Assert.False(game.TryMove("a2a3", out _));
    }

    [Fact]
    public void Stalemate() => Assert.Equal(GameStatus.Stalemate, Play("Qc7", "k7/8/8/8/8/8/2Q5/K7 w - - 0 1").Status);

    [Fact]
    public void Threefold_repetition()
    {
        var game = Play("Nf3 Nf6 Ng1 Ng8 Nf3 Nf6 Ng1");
        Assert.Equal(GameStatus.InProgress, game.Status);
        Assert.True(game.TryMoveSan("Ng8", out _));
        Assert.Equal((GameStatus.ThreefoldRepetition, "1/2-1/2"), (game.Status, game.Result));
    }

    [Fact]
    public void Repetition_respects_castling_rights()
    {
        // Nach dem ersten Turmzug fehlt ein Rochaderecht, die Ausgangsstellung zaehlt daher nicht mit.
        var game = Play("Rg1 Rg8 Rh1 Rh8 Rg1 Rg8 Rh1 Rh8", "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");
        Assert.Equal(2, game.RepetitionCount);
        Assert.Equal(GameStatus.InProgress, game.Status);
    }

    [Fact]
    public void Fifty_move_rule_and_mate_priority()
    {
        Assert.Equal(GameStatus.FiftyMoveRule, Play("Ra2", "4k3/8/8/8/8/8/8/R3K3 w - - 99 80").Status);
        Assert.Equal(GameStatus.Checkmate, Play("Ra8", "6k1/5ppp/8/8/8/8/8/R3K3 w - - 99 80").Status);
    }

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - 0 1", true)]
    [InlineData("4k3/8/8/8/8/8/8/4KB2 w - - 0 1", true)]
    [InlineData("4k3/8/8/8/8/8/8/4KN2 w - - 0 1", true)]
    [InlineData("2b1k3/8/8/8/8/8/8/4KB2 w - - 0 1", true)]   // gleiche Feldfarbe
    [InlineData("4kb2/8/8/8/8/8/8/4KB2 w - - 0 1", false)]   // verschiedene Feldfarben
    [InlineData("4k3/8/8/8/8/8/8/3NKN2 w - - 0 1", false)]
    [InlineData("4k3/8/8/8/8/8/P7/4K3 w - - 0 1", false)]
    public void Insufficient_material(string fen, bool draw) => Assert.Equal(draw, new ChessGame(fen).Status == GameStatus.InsufficientMaterial);

    [Fact]
    public void Can_mate_for_timeouts()
    {
        var p = new Position("4k3/7p/8/8/8/8/8/4KN2 w - - 0 1");
        Assert.True(p.CanMate(Side.White));
        Assert.True(p.CanMate(Side.Black));
        Assert.False(new Position("4k3/8/8/8/8/8/8/4KR2 w - - 0 1").CanMate(Side.Black));
    }

    [Theory]
    [InlineData("e2e5")] [InlineData("e7e5")] [InlineData("e3e4")] [InlineData("e1e2")]
    [InlineData("")] [InlineData(null)] [InlineData("e2")] [InlineData("e2e4q")] [InlineData("z9z8")] [InlineData("e2e2")] [InlineData("e2e4e5")]
    public void Illegal_or_malformed_moves_leave_the_game_untouched(string uci)
    {
        var game = new ChessGame();
        Assert.False(game.TryMove(uci, out _));
        Assert.Equal(Position.StartFen, game.Fen);
    }

    [Fact]
    public void Pinned_piece_may_not_move() => Assert.False(new ChessGame("4r1k1/8/8/8/8/8/4N3/4K3 w - - 0 1").TryMove("e2c3", out _));

    [Theory]
    [InlineData("")] [InlineData("x")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/9/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("8/8/8/8/8/8/8/8 w - - 0 1")]
    [InlineData("4k3/8/8/8/8/8/8/P3K3 w - - 0 1")]
    [InlineData("4k3/4R3/8/8/8/8/8/4K3 w - - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR x KQkq - 0 1")]
    public void Invalid_fen_is_rejected(string fen) => Assert.Throws<FormatException>(() => new Position(fen));

    [Theory]
    [InlineData("4k3/8/8/8/8/8/4K3/R6R w - - 0 1", "a1d1", "Rad1")]
    [InlineData("4k3/8/8/R7/8/8/4K3/R7 w - - 0 1", "a1a3", "R1a3")]
    [InlineData("8/k7/8/8/4Q2Q/8/8/K6Q w - - 0 1", "h4e1", "Qh4e1")]
    public void San_disambiguation(string fen, string uci, string san)
    {
        var game = new ChessGame(fen);
        Assert.True(game.TryMove(uci, out var r));
        Assert.Equal(san, r.San);
        var again = new ChessGame(fen);
        Assert.True(again.TryMoveSan(san, out var r2));
        Assert.Equal(uci, r2.Uci);
    }

    [Fact]
    public void Pgn_round_trip()
    {
        var game = Play("e4 e5 Nf3 Nc6 Bb5 a6 Ba4 Nf6 O-O Be7");
        var text = Pgn.Write(game, new Dictionary<string, string> { ["White"] = "Anna \"A\" \\", ["Black"] = "Bert" }, "1-0");
        var read = Pgn.Read(text);
        Assert.Equal("Anna \"A\" \\", read.Tag("White"));
        Assert.Equal("1-0", read.Result);
        Assert.Equal(game.Fen, read.Game.Fen);
        Assert.All(text.Split('\n'), l => Assert.True(l.Length <= 80));
    }

    [Fact]
    public void Pgn_with_comments_variations_and_setup()
    {
        var read = Pgn.Read("[Event \"T\"]\n[SetUp \"1\"]\n[FEN \"4k3/8/8/8/8/8/4P3/4K3 b - - 0 12\"]\n\n12... Kd7 {Kommentar (mit Klammer)} 13. e4 $1 (13. e3 Ke6 (13... Kc6)) 13... Ke6! ; Rest\n14.Ke2 1/2-1/2");
        Assert.Equal(4, read.Game.Ply);
        Assert.Equal("1/2-1/2", read.Result);
        Assert.Contains("12... Kd7 13. e4 Ke6 14. Ke2", Pgn.Write(read.Game));
    }

    [Theory]
    [InlineData("")] [InlineData("1. e5")] [InlineData("[Event \"x")]
    public void Broken_pgn_is_rejected(string text) => Assert.Throws<FormatException>(() => Pgn.Read(text));
}
