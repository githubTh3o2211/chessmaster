using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using ChessMaster.ChessCore;
using ChessMaster.Data;
using ChessMaster.GameServer;
using ChessMaster.Protocol;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace ChessMaster.Multiplayer;

/// <summary>
/// Bindet den GameHub an Datenbank und Redis. Der Hub ruft diese Methoden unter seiner Sperre auf,
/// deshalb landet jede Ein-/Ausgabe in einer Warteschlange und laeuft im Worker.
/// </summary>
public sealed class Backend(IDbContextFactory<ChessDb> factory, Tokens tokens) : IHubBackend
{
    public sealed record Snapshot(string Id, PlayerInfo White, PlayerInfo Black, int BaseSeconds, int IncrementSeconds, bool Rated, string Moves, long WhiteMs, long BlackMs, DateTime StartedAt);

    private readonly ConcurrentDictionary<string, Dictionary<string, int>> _ratings = new();
    private readonly ConcurrentDictionary<string, DateTime> _started = new();
    public ConcurrentDictionary<string, Snapshot> Dirty { get; } = new();
    public ConcurrentDictionary<string, bool> Online { get; } = new();
    public Channel<Func<IDatabase, Task>> RedisWork { get; } = Channel.CreateUnbounded<Func<IDatabase, Task>>();
    public Channel<Game> Finished { get; } = Channel.CreateUnbounded<Game>();
    public Func<long> Now { get; } = () => System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000);

    public bool SupportsQueue => true;

    public async Task<PlayerInfo?> AuthenticateAsync(Hello hello)
    {
        var identity = await tokens.ValidateAsync(hello.Token);
        if (identity == null) return null;
        string id = identity.FindFirst("sub")!.Value;
        if (identity.HasClaim("guest", "1")) return new PlayerInfo { Id = id, Name = PlayerNames.Clean(identity.Name), IsGuest = true };
        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.Include(u => u.Ratings).SingleOrDefaultAsync(u => u.Id == Guid.ParseExact(id, "N"));
        if (user == null || user.IsBanned || user.TokenVersion != Tokens.Version(identity)) return null;
        user.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        _ratings[id] = user.Ratings.ToDictionary(r => r.Category, r => r.Value);
        return new PlayerInfo { Id = id, Name = user.Username, Avatar = user.Avatar, Rating = user.Ratings.FirstOrDefault(r => r.Category == "blitz")?.Value ?? Rating.Initial };
    }

    public int RatingOf(PlayerInfo player, TimeControl tc) =>
        player.IsGuest ? 0 : _ratings.TryGetValue(player.Id, out var r) && r.TryGetValue(tc.Category, out int v) ? v : Rating.Initial;

    public void SetRating(string playerId, string category, int value)
    {
        // Austausch statt Aenderung: RatingOf liest ohne Sperre.
        if (_ratings.TryGetValue(playerId, out var r)) _ratings[playerId] = new Dictionary<string, int>(r) { [category] = value };
    }

    public void QueueJoin(PlayerInfo player, TimeControl tc, bool rated)
    {
        // Gaeste gelten beim Paaren als durchschnittlich stark.
        int rating = player.IsGuest ? Rating.Initial : RatingOf(player, tc);
        string json = JsonSerializer.Serialize(new QueueEntry(player.Id, rating, tc.BaseSeconds, tc.IncrementSeconds, rated, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        RedisWork.Writer.TryWrite(db => db.HashSetAsync(Bus.Queue, player.Id, json));
    }

    public void QueueLeave(string playerId) => RedisWork.Writer.TryWrite(db => db.HashDeleteAsync(Bus.Queue, playerId));

    public void PresenceChanged(string playerId, bool online)
    {
        if (online) Online[playerId] = true;
        else { Online.TryRemove(playerId, out _); _ratings.TryRemove(playerId, out _); }
        RedisWork.Writer.TryWrite(db => online ? db.SetAddAsync(Bus.Presence, playerId) : db.SetRemoveAsync(Bus.Presence, playerId));
    }

    public void Remember(string gameId, DateTime startedAt) => _started[gameId] = startedAt;

    public void GameChanged(GameSession s)
    {
        long now = Now();
        Dirty[s.Id] = new Snapshot(s.Id, s.White, s.Black, s.TimeControl.BaseSeconds, s.TimeControl.IncrementSeconds, s.Rated, string.Join(' ', s.Game.UciMoves()),
            s.RemainingMs(Side.White, now), s.RemainingMs(Side.Black, now), _started.GetOrAdd(s.Id, _ => DateTime.UtcNow));
    }

    public void GameFinished(GameSession s)
    {
        Dirty.TryRemove(s.Id, out _);
        _started.TryRemove(s.Id, out var started);
        Finished.Writer.TryWrite(new Game
        {
            Id = s.Id, WhiteId = s.White.Id, BlackId = s.Black.Id, WhiteName = s.White.Name, BlackName = s.Black.Name,
            BaseSeconds = s.TimeControl.BaseSeconds, IncrementSeconds = s.TimeControl.IncrementSeconds, Category = s.TimeControl.Category, Rated = s.Rated,
            Result = s.Over.Result, Reason = s.Over.Reason, Moves = string.Join(' ', s.Game.UciMoves()), Plies = s.Game.Ply,
            StartedAt = started == default ? DateTime.UtcNow : started, EndedAt = DateTime.UtcNow
        });
    }
}
