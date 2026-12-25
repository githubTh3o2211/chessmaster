using ChessMaster.GameServer;
using ChessMaster.Protocol;
using Xunit;

namespace UnitTests;

public class GameHubTests
{
    private sealed class Channel : IClientChannel
    {
        public readonly List<Message> Received = new();
        public string Closed;
        public void Send(string json) { Assert.True(MessageCodec.TryDecode(json, out var m)); Received.Add(m); }
        public void Close(string reason) => Closed = reason;
        public T Last<T>() where T : Message => Received.OfType<T>().Last();
        public int Count<T>() => Received.OfType<T>().Count();
        public string LastError => Last<ErrorMessage>().Code;
    }

    private sealed class Backend : IHubBackend
    {
        public readonly List<string> Queue = new();
        public readonly List<GameSession> Finished = new();
        /// <summary>Haelt Anmeldungen an, solange sie nicht abgeschlossen ist.</summary>
        public TaskCompletionSource Gate;
        public async Task<PlayerInfo> AuthenticateAsync(Hello h)
        {
            if (Gate != null) await Gate.Task;
            return h.Token == null ? null : new PlayerInfo { Id = h.Token, Name = h.Name, Rating = 1200, IsGuest = h.Token.StartsWith("guest") };
        }
        public bool SupportsQueue => true;
        public int RatingOf(PlayerInfo player, TimeControl tc) => player.Rating;
        public void QueueJoin(PlayerInfo p, TimeControl tc, bool rated) => Queue.Add(p.Id);
        public void QueueLeave(string id) => Queue.Remove(id);
        public void PresenceChanged(string id, bool online) { }
        public void GameChanged(GameSession s) { }
        public void GameFinished(GameSession s) => Finished.Add(s);
    }

    private long _now;
    private readonly Backend _backend = new();
    private readonly GameHub _hub;
    public GameHubTests() => _hub = new GameHub(new HubOptions { AllowOpenRooms = true }, _backend, () => _now);

    private Channel Join(string id)
    {
        var ch = new Channel();
        Assert.True(_hub.Connect(ch));
        Send(ch, new Hello { Token = id, Name = id });
        return ch;
    }

    private void Send(Channel ch, Message m) => _hub.Receive(ch, MessageCodec.Encode(m));

    private (Channel white, Channel black, string id) StartGame(int seconds = 300)
    {
        var a = Join("a"); var b = Join("b");
        Send(a, new RoomCreate { TimeControl = new TimeControl(seconds, 0), Color = Colors.White });
        Send(b, new RoomJoin { Code = a.Last<RoomCreated>().Code.ToLowerInvariant() });
        Assert.Equal("a", b.Last<GameState>().White.Id);
        return (a, b, a.Last<GameState>().GameId);
    }

    [Fact]
    public void Kick_also_stops_sign_ins_that_are_still_being_checked()
    {
        var gate = _backend.Gate = new TaskCompletionSource();
        var old = Join("a"); var other = Join("b");
        _hub.Kick("a");
        gate.SetResult();
        SpinWait.SpinUntil(() => old.Closed != null && other.Received.Count > 0, 5000);
        Assert.Equal((ErrorCodes.Unauthorized, null), (old.Closed, other.Closed));
        Assert.Equal("b", other.Last<Welcome>().You.Id);
        Assert.Equal("a", Join("a").Last<Welcome>().You.Id);
    }

    [Fact]
    public void Full_game_over_messages()
    {
        var (w, b, id) = StartGame();
        var moves = new[] { "f2f3", "e7e5", "g2g4", "d8h4" };
        for (int i = 0; i < 4; i++) Send(i % 2 == 0 ? w : b, new MoveRequest { GameId = id, Uci = moves[i], Ply = i });
        Assert.Equal("Qh4#", w.Last<MoveMade>().San);
        Assert.Equal((EndReasons.Checkmate, "0-1"), (w.Last<GameOver>().Reason, b.Last<GameOver>().Result));
        Assert.Single(_backend.Finished);
        Assert.Equal(0, _hub.ActiveGameCount);
        Send(w, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 4 });
        Assert.Equal(ErrorCodes.GameOver, w.LastError);

        Send(w, new RematchRequest { GameId = id });
        Assert.Equal(Colors.White, b.Last<RematchState>().OfferedBy);
        Send(b, new RematchRequest { GameId = id });
        Assert.NotEqual(id, w.Last<GameState>().GameId);
        Assert.Equal("b", w.Last<GameState>().White.Id);
    }

    [Fact]
    public void Manipulated_messages_never_change_state()
    {
        var (w, b, id) = StartGame();
        var intruder = Join("c");
        Send(intruder, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
        Assert.Equal(ErrorCodes.NotInGame, intruder.LastError);
        Send(intruder, new Resign { GameId = id });
        Assert.Equal(ErrorCodes.NotInGame, intruder.LastError);
        Send(b, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
        Assert.Equal(ErrorCodes.NotYourTurn, b.LastError);
        foreach (var raw in new[] { "", "{", "[]", "null", "{\"t\":5}", "{\"t\":\"nope\"}", "{\"t\":\"game.move\",\"ply\":\"x\"}", "{\"t\":\"welcome\"}", "{\"t\":\"game.move\",\"game\":{\"a\":1}}", new string('x', 9000) })
        {
            _now += 1000;
            _hub.Receive(w, raw);
            Assert.Equal(ErrorCodes.BadMessage, w.LastError);
        }
        Send(w, new SyncRequest { GameId = id });
        Assert.Empty(w.Last<GameState>().Moves);
    }

    [Fact]
    public void Duplicate_simultaneous_moves_are_applied_once()
    {
        var (w, b, id) = StartGame();
        for (int i = 0; i < 3; i++) Send(w, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
        Assert.Equal(1, b.Count<MoveMade>());
        Assert.Equal(ErrorCodes.StalePosition, w.LastError);
        Assert.Single(w.Last<GameState>().Moves);
    }

    [Fact]
    public void Parallel_senders_are_serialized()
    {
        var (w, b, id) = StartGame();
        Parallel.For(0, 20, _ => Send(w, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 }));
        Assert.Equal(1, b.Count<MoveMade>());
    }

    [Fact]
    public void Reconnect_resumes_running_game()
    {
        var (w, b, id) = StartGame();
        Send(w, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
        _hub.Disconnect(w);
        Assert.False(b.Last<OpponentStatus>().Online);
        _now += 10_000;
        var again = Join("a");
        Assert.Equal(id, again.Last<Welcome>().ActiveGameId);
        Assert.Equal(new[] { "e2e4" }, again.Last<GameState>().Moves);
        Assert.Equal(290_000, again.Last<GameState>().Clock.BlackMs);
        Assert.True(b.Last<OpponentStatus>().Online);
    }

    [Fact]
    public void Abandoned_game_is_decided_after_grace_period()
    {
        var (w, b, id) = StartGame();
        Send(w, new MoveRequest { GameId = id, Uci = "e2e4", Ply = 0 });
        Send(b, new MoveRequest { GameId = id, Uci = "e7e5", Ply = 1 });
        _hub.Disconnect(w);
        for (int i = 0; i < 61; i++) { _now += 1000; if (i % 10 == 0) Send(b, new Ping()); _hub.Tick(); }
        Assert.Equal((EndReasons.Abandoned, "0-1"), (b.Last<GameOver>().Reason, b.Last<GameOver>().Result));
    }

    [Fact]
    public void Second_connection_supersedes_first()
    {
        var first = Join("a"); var second = Join("a");
        Assert.Equal(ErrorCodes.Superseded, first.Closed);
        _hub.Disconnect(first);
        Assert.Equal(1, _hub.OnlineCount);
        Assert.Null(second.Closed);
    }

    [Fact]
    public void Unauthenticated_wrong_version_and_flooding_clients_are_cut_off()
    {
        var ch = new Channel(); _hub.Connect(ch);
        Send(ch, new RoomCreate { TimeControl = new TimeControl(60, 0) });
        Assert.Equal(ErrorCodes.Unauthorized, ch.LastError);
        Send(ch, new Hello { Token = null });
        Assert.Equal(ErrorCodes.Unauthorized, ch.Closed);

        var old = new Channel(); _hub.Connect(old);
        Send(old, new Hello { Token = "x", Version = 99 });
        Assert.Equal(ErrorCodes.Version, old.Closed);

        var spam = Join("spam");
        for (int i = 0; i < 40; i++) Send(spam, new Ping());
        Assert.Equal(ErrorCodes.RateLimited, spam.Closed);
    }

    [Fact]
    public void Silent_connections_time_out()
    {
        var a = Join("a");
        _now += 36_000; _hub.Tick();
        Assert.Equal("timeout", a.Closed);
        Assert.Equal(0, _hub.ConnectionCount);
    }

    [Fact]
    public void Queue_requires_account_for_rated_and_pairs()
    {
        var g = Join("guest1"); var a = Join("a"); var b = Join("b");
        var tc = new TimeControl(180, 2);
        Send(g, new QueueJoin { TimeControl = tc, Rated = true });
        Assert.Equal(ErrorCodes.RatedNeedsAccount, g.LastError);
        Send(a, new QueueJoin { TimeControl = tc, Rated = true });
        Send(b, new QueueJoin { TimeControl = tc, Rated = true });
        Assert.Equal(new[] { "a", "b" }, _backend.Queue);
        Assert.True(_hub.StartMatched("a", "b", tc, true));
        Assert.True(a.Last<GameState>().Rated);
        Assert.False(_hub.StartMatched("a", "b", tc, true));
        Send(a, new QueueJoin { TimeControl = tc });
        Assert.Equal(ErrorCodes.AlreadyPlaying, a.LastError);
    }

    [Fact]
    public void Invites_open_rooms_and_codes()
    {
        var a = Join("a"); var b = Join("b");
        Send(a, new InviteSend { ToPlayerId = "b", TimeControl = new TimeControl(300, 0), Color = Colors.Black });
        var invite = b.Last<InviteReceived>();
        Assert.Equal(Colors.White, invite.Color);
        Send(a, new InviteReply { InviteId = invite.InviteId, Accept = true });
        Assert.Equal(ErrorCodes.RoomNotFound, a.LastError);
        Send(b, new InviteReply { InviteId = invite.InviteId, Accept = true });
        Assert.Equal("b", a.Last<GameState>().White.Id);

        var c = Join("c"); var d = Join("d");
        Send(d, new RoomJoin { Code = "" });
        Assert.Equal(ErrorCodes.RoomNotFound, d.LastError);
        Send(c, new RoomCreate { TimeControl = new TimeControl(0, 0), Private = true });
        Send(d, new RoomJoin { Code = "" });
        Assert.Equal(ErrorCodes.CodeRequired, d.LastError);
        Send(c, new RoomCreate { TimeControl = new TimeControl(0, 0), Private = false });
        Send(d, new RoomJoin { Code = "" });
        Assert.Equal(2, _hub.ActiveGameCount);
    }
}
