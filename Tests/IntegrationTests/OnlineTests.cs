using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using ChessMaster.ChessCore;
using ChessMaster.GameClient;
using ChessMaster.Protocol;
using TestCommon;
using Xunit;
using static IntegrationTests.Server;

namespace IntegrationTests;

public class OnlineTests
{
    private static readonly string[] ScholarsMate = "e2e4 e7e5 d1h5 b8c6 f1c4 g8f6 h5f7".Split(' ');

    [Fact]
    public async Task Guests_are_matched_play_to_mate_and_game_is_archived()
    {
        var x = await Guest("Anna"); var y = await Guest("Bert");
        var (a, b) = await Match(x, y, new TimeControl(181, 2));
        using (a) using (b)
        {
            await TestPlayer.Play(a, b, ScholarsMate);
            await TestPlayer.Until(() => a.Game.Over != null && b.Game.Over != null, "Ende", 5000, a, b);
            Assert.Equal(("1-0", EndReasons.Checkmate), (a.Game.Over.Result, a.Game.Over.Reason));
            var (_, game) = await Eventually(() => Call(HttpMethod.Get, "games/" + a.Game.Id, x.Token), r => r.Status == HttpStatusCode.OK, "Archiv");
            Assert.Equal(ScholarsMate, game.GetProperty("moves").EnumerateArray().Select(m => m.GetString()));
            Assert.Equal("181+2", game.GetProperty("timeControl").GetString());
            var (_, list) = await Call(HttpMethod.Get, "me/games", y.Token);
            Assert.Equal(a.Game.Id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetString());
            var (_, pgn) = await Call(HttpMethod.Get, "games/" + a.Game.Id + "/pgn", x.Token);
            Assert.Equal(ScholarsMate, Pgn.Read(pgn.GetString()).Game.UciMoves());
        }
    }

    [Fact]
    public async Task Rated_game_updates_rating_leaderboard_and_rematch_swaps_colours()
    {
        var x = await Register(); var y = await Register();
        var (a, b) = await Match(x, y, new TimeControl(301, 0), true);
        using (a) using (b)
        {
            Assert.Equal((1200, 1200), (a.Game.White.Rating, a.Game.Black.Rating));
            var white = a.Game.MySide == Side.White ? a : b; var black = white == a ? b : a;
            string first = a.Game.Id;
            await TestPlayer.Play(a, b, "e2e4", "e7e5");
            black.Game.Resign();
            await TestPlayer.Until(() => a.Last<RatingUpdate>() != null && b.Last<RatingUpdate>() != null, "Wertung", 5000, a, b);
            Assert.Equal((1220, 1180), (white.Last<RatingUpdate>().Rating, black.Last<RatingUpdate>().Rating));
            var (_, me) = await Call(HttpMethod.Get, "me", (white == a ? x : y).Token);
            var blitz = me.GetProperty("ratings").GetProperty("blitz");
            Assert.Equal((1220, 1, 1), (blitz.GetProperty("rating").GetInt32(), blitz.GetProperty("games").GetInt32(), blitz.GetProperty("wins").GetInt32()));
            var (_, leaders) = await Call(HttpMethod.Get, "leaderboard/blitz");
            Assert.Contains(leaders.EnumerateArray(), l => l.GetProperty("id").GetString() == (white == a ? x : y).Id && l.GetProperty("rating").GetInt32() == 1220);

            a.Game.RequestRematch(); b.Game.RequestRematch();
            await TestPlayer.Until(() => a.Last<GameState>().GameId != first && b.Last<GameState>().GameId != first, "Revanche", 5000, a, b);
            var s = a.Last<GameState>();
            Assert.Equal((black.Connection.Me.Id, white.Connection.Me.Id, 1180, 1220, true), (s.White.Id, s.Black.Id, s.White.Rating, s.Black.Rating, s.Rated));
        }
    }

    [Fact]
    public async Task Player_reconnects_after_network_loss_and_continues()
    {
        var (a, b) = await Match(await Guest(), await Guest(), new TimeControl(182, 0));
        using (a) using (b)
        {
            await TestPlayer.Play(a, b, "d2d4", "d7d5");
            a.CutNetwork();
            await TestPlayer.Until(() => !b.Game.OpponentOnline, "Trennung gemeldet", 5000, a, b);
            await TestPlayer.Until(() => a.Connection.State == ConnectionState.Online && b.Game.OpponentOnline, "Wiederverbindung", 10000, a, b);
            await TestPlayer.Play(a, b, "c2c4", "e7e6", "b1c3");
            Assert.Null(a.Game.Over);
        }
    }

    [Fact]
    public async Task Abandoned_game_is_lost_after_grace_period()
    {
        var (a, b) = await Match(await Guest(), await Guest(), new TimeControl(183, 0));
        using (b)
        {
            await TestPlayer.Play(a, b, "e2e4", "e7e5", "g1f3", "b8c6");
            var side = a.Game.MySide;
            a.Dispose();
            // Der Teststack verkuerzt die Frist auf 5 Sekunden.
            await TestPlayer.Until(() => b.Game.Over != null, "Abbruch erkannt", 15000, b);
            Assert.Equal((EndReasons.Abandoned, side == Side.White ? "0-1" : "1-0"), (b.Game.Over.Reason, b.Game.Over.Result));
        }
    }

    [Fact]
    public async Task Simultaneous_and_repeated_moves_are_applied_once()
    {
        var (a, b) = await Match(await Guest(), await Guest(), new TimeControl(184, 0));
        using (a) using (b)
        {
            var white = a.Game.MySide == Side.White ? a : b; var black = white == a ? b : a;
            string id = a.Game.Id;
            for (int i = 0; i < 3; i++) white.Connection.Send(new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
            white.Connection.Send(new MoveRequest { GameId = id, Uci = "d2d4", Ply = 0 });
            black.Connection.Send(new MoveRequest { GameId = id, Uci = "e7e5", Ply = 0 });
            black.Connection.Send(new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
            await TestPlayer.Until(() => white.Log.OfType<ErrorMessage>().Count() >= 3 && black.Log.OfType<ErrorMessage>().Count() >= 1, "Ablehnungen", 5000, a, b);
            white.Connection.Send(new SyncRequest { GameId = id });
            await TestPlayer.Until(() => a.Game.Game.Ply > 0 && b.Game.Game.Ply == a.Game.Game.Ply, "Gleichstand", 5000, a, b);
            await Task.Delay(200); a.Pump(); b.Pump();
            Assert.Equal(a.Game.Game.Fen, b.Game.Game.Fen);
            Assert.Equal("e2e4", a.Game.Game.UciMoves()[0]);
            Assert.InRange(a.Game.Game.Ply, 1, 2);
        }
    }

    [Fact]
    public async Task Illegal_moves_and_foreign_games_are_rejected()
    {
        var (a, b) = await Match(await Guest(), await Guest(), new TimeControl(185, 0));
        using (a) using (b) using (var stranger = await Connect(await Guest("Fremd")))
        {
            var white = a.Game.MySide == Side.White ? a : b;
            white.Connection.Send(new MoveRequest { GameId = a.Game.Id, Uci = "e2e5", Ply = 0 });
            await TestPlayer.Until(() => white.Last<ErrorMessage>()?.Code == ErrorCodes.IllegalMove, "illegal", 5000, a, b);
            white.Connection.Send(new MoveRequest { GameId = a.Game.Id, Uci = "e1e8;DROP", Ply = 0 });
            await TestPlayer.Until(() => white.Log.OfType<ErrorMessage>().Count() == 2, "Unsinn", 5000, a, b);
            foreach (Message m in new Message[] { new MoveRequest { GameId = a.Game.Id, Uci = "e2e4", Ply = 0 }, new Resign { GameId = a.Game.Id }, new SyncRequest { GameId = a.Game.Id }, new DrawAction { GameId = a.Game.Id, Action = "accept" } })
                stranger.Connection.Send(m);
            await TestPlayer.Until(() => stranger.Log.OfType<ErrorMessage>().Count() == 4, "fremd", 5000, stranger, a, b);
            Assert.All(stranger.Log.OfType<ErrorMessage>(), e => Assert.Equal(ErrorCodes.NotInGame, e.Code));
            Assert.Null(stranger.Last<GameState>());
            Assert.Equal((0, (GameOver)null), (a.Game.Game.Ply, a.Game.Over));
        }
    }

    [Fact]
    public async Task Forged_tokens_are_rejected()
    {
        var x = await Guest();
        var parts = x.Token.Split('.');
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string payload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight((parts[1].Length + 3) / 4 * 4, '=')));
        string admin = B64(payload.Replace("\"guest\":\"1\"", "\"role\":\"admin\""));
        foreach (string token in new[] { "", "x", parts[0] + "." + admin + "." + parts[2], B64("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." + admin + "." })
        {
            using var p = new TestPlayer();
            p.Connection.Connect(Socket, () => token, "x");
            await TestPlayer.Until(() => p.EndedWith != null, "Ablehnung", 5000, p);
            Assert.Equal(ErrorCodes.Unauthorized, p.EndedWith);
            if (token.Length > 0) Assert.Equal(HttpStatusCode.Unauthorized, (await Call(HttpMethod.Get, "admin/users", token)).Status);
        }
    }

    [Fact]
    public async Task Garbage_floods_and_oversized_messages_do_not_harm_others()
    {
        var (a, b) = await Match(await Guest(), await Guest(), new TimeControl(186, 0));
        using (a) using (b)
        {
            async Task Attack(Func<ClientWebSocket, Task> attack)
            {
                using var s = new ClientWebSocket();
                await s.ConnectAsync(new Uri(Socket), default);
                using var limit = new CancellationTokenSource(8000);
                try
                {
                    await attack(s);
                    var buffer = new byte[65536];
                    while (s.State == WebSocketState.Open) if ((await s.ReceiveAsync(buffer, limit.Token)).MessageType == WebSocketMessageType.Close) break;
                }
                catch (WebSocketException) { }
                Assert.False(limit.IsCancellationRequested, "Verbindung blieb offen");
            }
            await Task.WhenAll(
                Attack(s => s.SendAsync(new byte[200_000].Select(_ => (byte)'a').ToArray(), WebSocketMessageType.Text, true, default)),
                Attack(s => s.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, default)),
                Attack(async s => { for (int i = 0; i < 200; i++) await s.SendAsync("{\"t\":\"game.move\"}"u8.ToArray(), WebSocketMessageType.Text, true, default); }));
            await TestPlayer.Play(a, b, "e2e4", "c7c5", "g1f3");
        }
    }

    [Fact]
    public async Task Private_room_by_code_and_second_login_replaces_first()
    {
        var x = await Guest("Wirt");
        using var a = await Connect(x); using var b = await Connect(await Guest("Besuch"));
        a.Connection.Send(new RoomCreate { TimeControl = new TimeControl(0, 0), Color = Colors.Black });
        await TestPlayer.Until(() => a.Last<RoomCreated>() != null, "Code", 5000, a);
        b.Connection.Send(new RoomJoin { Code = "" });
        await TestPlayer.Until(() => b.Last<ErrorMessage>() != null, "ohne Code", 5000, b);
        Assert.Equal(ErrorCodes.RoomNotFound, b.Last<ErrorMessage>().Code);
        b.Connection.Send(new RoomJoin { Code = a.Last<RoomCreated>().Code.ToLowerInvariant() });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Start", 5000, a, b);
        Assert.Equal((Side.Black, true), (a.Game.MySide, a.Game.TimeControl.Unlimited));
        await TestPlayer.Play(a, b, "e2e4");

        using var again = await Connect(x);
        await TestPlayer.Until(() => a.EndedWith != null && again.Game != null, "Ablösung", 5000, a, b, again);
        Assert.Equal((ErrorCodes.Superseded, 1), (a.EndedWith, again.Game.Game.Ply));
        await TestPlayer.Play(again, b, "e7e5");
    }

    [Fact]
    public async Task Friends_see_presence_and_invite_each_other()
    {
        var x = await Register(); var y = await Register();
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "friends", x.Token, new { username = y.Name.ToUpperInvariant() })).Status);
        var (_, incoming) = await Call(HttpMethod.Get, "friends", y.Token);
        Assert.Equal("incoming", Assert.Single(incoming.EnumerateArray()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Post, "friends/" + y.Id + "/accept", x.Token)).Status); // eigene Anfrage nicht selbst annehmen
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, "friends/" + x.Id + "/accept", y.Token)).Status);
        using var a = await Connect(x); using var b = await Connect(y);
        await Eventually(() => Call(HttpMethod.Get, "friends", x.Token), r => r.Body[0].GetProperty("online").GetBoolean() && r.Body[0].GetProperty("status").GetString() == "friend", "online");
        a.Connection.Send(new InviteSend { ToPlayerId = y.Id, TimeControl = new TimeControl(600, 5), Color = Colors.White });
        await TestPlayer.Until(() => b.Last<InviteReceived>() != null, "Einladung", 5000, a, b);
        b.Connection.Send(new InviteReply { InviteId = b.Last<InviteReceived>().InviteId, Accept = true });
        await TestPlayer.Until(() => a.Game != null && b.Game != null, "Start", 5000, a, b);
        Assert.Equal(Side.White, a.Game.MySide);
        b.Dispose();
        await Eventually(() => Call(HttpMethod.Get, "friends", x.Token), r => !r.Body[0].GetProperty("online").GetBoolean(), "offline");
    }

    [Fact]
    public async Task Forty_players_in_twenty_parallel_games()
    {
        var accounts = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Guest("Spieler " + i)));
        var players = await Task.WhenAll(accounts.Select(Connect));
        foreach (var p in players) p.Connection.Send(new QueueJoin { TimeControl = new TimeControl(187, 1) });
        await TestPlayer.Until(() => players.All(p => p.Game != null), "alle gepaart", 20000, players);
        var games = players.GroupBy(p => p.Game.Id).ToList();
        Assert.Equal(20, games.Count);
        Assert.All(games, g => Assert.Equal(2, g.Count()));

        var times = new System.Collections.Concurrent.ConcurrentBag<double>();
        await Task.WhenAll(games.Select((g, i) => Task.Run(async () =>
        {
            var rng = new Random(i); var pair = g.ToArray();
            for (int n = 0; n < 40 && !pair[0].Game.Game.IsOver; n++)
            {
                var moves = pair[0].Game.Game.LegalMoves;
                var sw = Stopwatch.StartNew();
                await TestPlayer.Play(pair[0], pair[1], moves[rng.Next(moves.Count)].ToString());
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
        })));
        foreach (var p in players) p.Dispose();
        var sorted = times.Order().ToArray();
        Console.WriteLine($"LATENZ {sorted.Length} Zuege, Median {sorted[sorted.Length / 2]:0.0} ms, 95 % {sorted[(int)(sorted.Length * .95)]:0.0} ms");
        Assert.True(sorted[(int)(sorted.Length * .95)] < 250, "Zuege dauern zu lange");
    }
}
