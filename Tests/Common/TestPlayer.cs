using System.Diagnostics;
using ChessMaster.ChessCore;
using ChessMaster.GameClient;
using ChessMaster.Protocol;
using Xunit;

namespace TestCommon;

/// <summary>Spieler auf Basis des echten Spielclients (gleicher Code wie im Unity-Client).</summary>
public sealed class TestPlayer : IDisposable
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DotNetSocketTransport _transport;
    public readonly ServerConnection Connection;
    public readonly List<Message> Log = new();
    public RemoteGame Game;
    public string EndedWith;

    public TestPlayer()
    {
        Connection = new ServerConnection(() => _transport = new DotNetSocketTransport());
        Connection.Received += m =>
        {
            Log.Add(m);
            if (Game != null && Game.Handle(m)) return;
            if (m is GameState s) Game = new RemoteGame(Connection, s, () => _clock.ElapsedMilliseconds);
        };
        Connection.Ended += c => EndedWith = c ?? "self";
    }

    public T Last<T>() where T : Message => Log.OfType<T>().LastOrDefault();
    public void Pump() => Connection.Update(_clock.ElapsedMilliseconds);

    /// <summary>Kappt die TCP-Verbindung wie bei einem Netzausfall.</summary>
    public void CutNetwork() => _transport.GetType().GetField("_socket", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
        .GetValue(_transport).As<System.Net.WebSockets.ClientWebSocket>().Abort();

    public static async Task Until(Func<bool> condition, string what, int timeoutMs, params TestPlayer[] players)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            foreach (var p in players) p.Pump();
            if (condition()) return;
            Assert.True(sw.ElapsedMilliseconds < timeoutMs, "Zeitlimit: " + what + " | " + string.Join(" || ", players.Select(p => $"{p.Connection.State} {p.EndedWith} " + string.Join(",", p.Log.TakeLast(3).Select(MessageCodec.Encode)))));
            await Task.Delay(5);
        }
    }

    public async Task Online(string url, string token, string name)
    {
        Connection.Connect(url, () => token, name);
        await Until(() => Connection.State == ConnectionState.Online, "online", 10000, this);
    }

    /// <summary>Spielt eine Zugfolge zwischen zwei Clients und prueft nach jedem Zug beide Stellungen.</summary>
    public static async Task Play(TestPlayer a, TestPlayer b, params string[] ucis)
    {
        foreach (var uci in ucis)
        {
            var mover = a.Game.MySide == a.Game.Game.SideToMove ? a : b;
            var other = mover == a ? b : a;
            int ply = mover.Game.Game.Ply;
            Assert.True(ChessMove.TryParseUci(uci, out var move));
            Assert.True(mover.Game.TryMove(move, out _), uci);
            await Until(() => other.Game.Game.Ply == ply + 1 && !mover.Game.Pending, "Zug " + uci, 5000, a, b);
            Assert.Equal(mover.Game.Game.Fen, other.Game.Game.Fen);
        }
    }

    public void Dispose() => Connection.Dispose();
}

internal static class CastExtensions { public static T As<T>(this object o) => (T)o; }
