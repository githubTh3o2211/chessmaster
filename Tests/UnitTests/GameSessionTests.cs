using ChessMaster.ChessCore;
using ChessMaster.GameServer;
using ChessMaster.Protocol;
using Xunit;

namespace UnitTests;

public class GameSessionTests
{
    private static readonly PlayerInfo W = new() { Id = "w", Name = "W" }, B = new() { Id = "b", Name = "B" };
    private static GameSession New(int baseSec = 60, int inc = 2, string fenMoves = null) =>
        new("g", W, B, new TimeControl(baseSec, inc), true, new SessionOptions(), 0, fenMoves?.Split(' '));

    private static void Ok(string error) => Assert.Null(error);

    [Fact]
    public void Clock_starts_after_white_moves_and_adds_increment()
    {
        var g = New();
        Assert.Null(g.Clock(5000).Running);
        Ok(g.Move("w", "e2e4", 0, 5000, out _));
        Assert.Equal(62000, g.RemainingMs(Side.White, 9000));
        Assert.Equal(56000, g.RemainingMs(Side.Black, 9000));
        Ok(g.Move("b", "e7e5", 1, 15000, out _));
        Assert.Equal(52000, g.RemainingMs(Side.Black, 20000));
        Assert.Equal(57000, g.RemainingMs(Side.White, 20000));
    }

    [Fact]
    public void Timeout_wins_for_opponent_even_if_late_move_arrives()
    {
        var g = New();
        Ok(g.Move("w", "e2e4", 0, 0, out _));
        Assert.Equal(ErrorCodes.GameOver, g.Move("b", "e7e5", 1, 60001, out _));
        Assert.Equal(("1-0", EndReasons.Timeout), (g.Over.Result, g.Over.Reason));
        Assert.Equal(0, g.Over.Clock.BlackMs);
    }

    [Fact]
    public void Rejects_foreign_stale_illegal_and_out_of_turn_moves()
    {
        var g = New();
        Assert.Equal(ErrorCodes.NotInGame, g.Move("x", "e2e4", 0, 0, out _));
        Assert.Equal(ErrorCodes.NotYourTurn, g.Move("b", "e7e5", 0, 0, out _));
        Assert.Equal(ErrorCodes.IllegalMove, g.Move("w", "e2e5", 0, 0, out _));
        Ok(g.Move("w", "e2e4", 0, 0, out _));
        Assert.Equal(ErrorCodes.StalePosition, g.Move("w", "e2e4", 0, 0, out _));
        Assert.Equal(1, g.Game.Ply);
    }

    [Fact]
    public void First_move_timeout_aborts_without_winner()
    {
        var g = New();
        Assert.False(g.Tick(59999));
        Assert.True(g.Tick(60000));
        Assert.Equal(("*", EndReasons.Aborted), (g.Over.Result, g.Over.Reason));
    }

    [Fact]
    public void Draw_offer_accept_decline_and_spam_protection()
    {
        var g = New(0, 0, "e2e4 e7e5");
        Ok(g.Draw("w", DrawAction.Offer, 0));
        Assert.Equal(ErrorCodes.BadMessage, g.Draw("w", DrawAction.Accept, 0));
        Ok(g.Draw("b", DrawAction.Decline, 0));
        Assert.Equal(ErrorCodes.RateLimited, g.Draw("w", DrawAction.Offer, 0));
        Ok(g.Draw("b", DrawAction.Offer, 0));
        Ok(g.Draw("w", DrawAction.Accept, 0));
        Assert.Equal(EndReasons.DrawAgreed, g.Over.Reason);
    }

    [Fact]
    public void Opponent_move_declines_offer()
    {
        var g = New(0, 0, "e2e4 e7e5");
        Ok(g.Draw("b", DrawAction.Offer, 0));
        Ok(g.Move("w", "g1f3", 2, 0, out _));
        Assert.Null(g.DrawOfferBy);
    }

    [Fact]
    public void Resign_and_abandon()
    {
        var g = New(600, 0, "e2e4 e7e5");
        Ok(g.Resign("w", 0));
        Assert.Equal(("0-1", EndReasons.Resign), (g.Over.Result, g.Over.Reason));

        g = New(600, 0, "e2e4 e7e5");
        g.SetOnline("b", false, 1000);
        Assert.False(g.Tick(60999));
        g.SetOnline("b", true, 60999);
        Assert.False(g.Tick(70000));
        g.SetOnline("b", false, 70000);
        Assert.True(g.Tick(130000));
        Assert.Equal(("1-0", EndReasons.Abandoned), (g.Over.Result, g.Over.Reason));
    }

    [Fact]
    public void Unlimited_games_have_no_clock()
    {
        var g = New(0, 0);
        Ok(g.Move("w", "e2e4", 0, 1_000_000_000, out _));
        Assert.False(g.Tick(2_000_000_000));
        Assert.Null(g.Clock(2_000_000_000).Running);
    }

    [Theory]
    [InlineData(1500, 1500, 1.0, 100, 10)]
    [InlineData(1500, 1500, 0.5, 100, 0)]
    [InlineData(1200, 1600, 1.0, 5, 36)]
    [InlineData(110, 110, 0.0, 5, -10)]
    public void Elo_delta(int r, int o, double score, int games, int expected) => Assert.Equal(expected, Elo.Delta(r, o, score, games));

    [Theory]
    [InlineData(60, 0, "bullet")] [InlineData(180, 2, "blitz")] [InlineData(600, 0, "rapid")] [InlineData(0, 0, "unlimited")] [InlineData(5400, 30, "classical")]
    public void Categories(int b, int i, string expected) => Assert.Equal(expected, new TimeControl(b, i).Category);
}
