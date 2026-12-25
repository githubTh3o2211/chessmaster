using ChessMaster.ChessCore;
using ChessMaster.GameServer;
using ChessMaster.Lan;
using ChessMaster.Protocol;
using TestCommon;
using Xunit;

namespace MultiplayerTests;

public class LanTests
{
    private static string Key() => Guid.NewGuid().ToString("N");
    private static readonly string[] FoolsMate = { "f2f3", "e7e5", "g2g4", "d8h4" };

    private static async Task<(LanHost host, TestPlayer a, TestPlayer b, string keyB)> StartGame(bool isPrivate = false, SessionOptions options = null)
    {
        var host = new LanHost("Test", 0, options);
        var a = new TestPlayer(); var b = new TestPlayer(); var keyB = Key();
        await a.Online(host.LocalUrl, Key(), "Anna");
        a.Connection.Send(new RoomCreate { TimeControl = new TimeControl(300, 2), Color = Colors.White, Private = isPrivate });
        await TestPlayer.Until(() => a.Last<RoomCreated>() != null, "Raum", 3000, a);
        await b.Online(host.LocalUrl, keyB, "Bert");
        b.Connection.Send(new RoomJoin { Code = isPrivate ? a.Last<RoomCreated>().Code : "" });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Start", 3000, a, b);
        return (host, a, b, keyB);
    }

    [Fact]
    public async Task Discovered_host_can_be_joined_and_played_to_mate()
    {
        using var host = new LanHost("Test", 0);
        using var a = new TestPlayer(); using var b = new TestPlayer();
        using var browser = new LanBrowser();
        await a.Online(host.LocalUrl, Key(), "Änne.B");
        a.Connection.Send(new RoomCreate { TimeControl = new TimeControl(0, 0), Color = Colors.White, Private = false });
        host.Advertise("Änne.B", new TimeControl(0, 0), false);
        LanService found = null;
        await TestPlayer.Until(() => (found = browser.Services.FirstOrDefault(s => s.Port == host.Port)) != null, "mDNS", 8000, a);
        Assert.Equal(("Änne.B", "0+0", "0"), (found.Get("name"), found.Get("tc"), found.Get("private")));
        await b.Online(found.Url, Key(), "Bert");
        b.Connection.Send(new RoomJoin { Code = "" });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Start", 3000, a, b);
        await TestPlayer.Play(a, b, FoolsMate);
        await TestPlayer.Until(() => a.Game.Over != null && b.Game.Over != null, "Ende", 3000, a, b);
        Assert.Equal((EndReasons.Checkmate, "0-1"), (b.Game.Over.Reason, a.Game.Over.Result));
        host.StopAdvertising();
        await TestPlayer.Until(() => browser.Services.All(s => s.Port != host.Port), "Abmeldung", 4000, a);
    }

    [Fact]
    public async Task Private_room_needs_code()
    {
        using var host = new LanHost("Test", 0);
        using var a = new TestPlayer(); using var b = new TestPlayer();
        await a.Online(host.LocalUrl, Key(), "Anna"); await b.Online(host.LocalUrl, Key(), "Bert");
        a.Connection.Send(new RoomCreate { TimeControl = new TimeControl(60, 0), Private = true });
        await TestPlayer.Until(() => a.Last<RoomCreated>() != null, "Raum", 3000, a);
        b.Connection.Send(new RoomJoin { Code = "" });
        await TestPlayer.Until(() => b.Last<ErrorMessage>()?.Code == ErrorCodes.CodeRequired, "Code verlangt", 3000, b);
        b.Connection.Send(new RoomJoin { Code = "FALSCH" });
        await TestPlayer.Until(() => b.Last<ErrorMessage>()?.Code == ErrorCodes.RoomNotFound, "Code falsch", 3000, b);
        b.Connection.Send(new RoomJoin { Code = a.Last<RoomCreated>().Code });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Start", 3000, a, b);
    }

    [Fact]
    public async Task Connection_loss_reconnects_and_game_continues()
    {
        var (host, a, b, _) = await StartGame();
        using (host) using (a) using (b)
        {
            await TestPlayer.Play(a, b, "e2e4");
            b.CutNetwork();
            await TestPlayer.Until(() => a.Last<OpponentStatus>()?.Online == false, "Trennung erkannt", 5000, a, b);
            await TestPlayer.Until(() => b.Connection.State == ChessMaster.GameClient.ConnectionState.Online && a.Game.OpponentOnline, "wieder online", 8000, a, b);
            await TestPlayer.Play(a, b, "e7e5", "g1f3");
        }
    }

    [Fact]
    public async Task Leaving_for_good_ends_the_game()
    {
        var (host, a, b, _) = await StartGame(options: new SessionOptions { FirstMoveTimeoutSeconds = 0, ReconnectGraceSeconds = 1 });
        using (host) using (a)
        {
            await TestPlayer.Play(a, b, "e2e4", "e7e5");
            b.Dispose();
            await TestPlayer.Until(() => a.Game.Over != null, "Aufgabe", 6000, a);
            Assert.Equal((EndReasons.Abandoned, "1-0"), (a.Game.Over.Reason, a.Game.Over.Result));
        }
    }

    [Fact]
    public async Task Tampered_move_is_rejected_and_client_resynced()
    {
        var (host, a, b, _) = await StartGame();
        using (host) using (a) using (b)
        {
            // Schwarz zieht fuer Weiss, Weiss zieht regelwidrig.
            b.Connection.Send(new MoveRequest { GameId = b.Game.Id, Uci = "e2e4", Ply = 0 });
            await TestPlayer.Until(() => b.Last<ErrorMessage>()?.Code == ErrorCodes.NotYourTurn, "Ablehnung", 3000, a, b);
            a.Connection.Send(new MoveRequest { GameId = a.Game.Id, Uci = "e2e5", Ply = 0 });
            await TestPlayer.Until(() => a.Last<ErrorMessage>()?.Code == ErrorCodes.IllegalMove, "Ablehnung", 3000, a, b);
            Assert.Equal(0, a.Game.Game.Ply);
            await TestPlayer.Play(a, b, "e2e4");
        }
    }

    [Fact]
    public async Task Garbage_connections_do_not_harm_the_host()
    {
        using var host = new LanHost("Test", 0);
        foreach (var payload in new[] { "GET / HTTP/1.1\r\n\r\n", "\0\0\0\r\n\r\n", new string('A', 20000) })
        {
            using var tcp = new System.Net.Sockets.TcpClient("127.0.0.1", host.Port);
            try { await tcp.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(payload)); } catch (IOException) { }
        }
        using var a = new TestPlayer();
        await a.Online(host.LocalUrl, Key(), "Anna");
        using var bad = new TestPlayer();
        bad.Connection.Connect(host.LocalUrl, () => "kurz", "X");
        await TestPlayer.Until(() => bad.EndedWith == ErrorCodes.Unauthorized, "abgelehnt", 3000, bad);
    }
}
