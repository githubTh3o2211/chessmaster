using System.Text.Json;
using ChessMaster.Data;
using ChessMaster.GameServer;
using ChessMaster.Protocol;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace ChessMaster.Multiplayer;

/// <summary>Uhrentakt, Speicherung, Paarungen und Praesenz.</summary>
public sealed class Worker(GameHub hub, HubOptions hubOptions, Backend backend, IDbContextFactory<ChessDb> factory, IConnectionMultiplexer redis, ILogger<Worker> log) : BackgroundService
{
    public override async Task StartAsync(CancellationToken ct)
    {
        // Vor der ersten Verbindung: alte Laufzeitdaten verwerfen, laufende Partien uebernehmen.
        foreach (var live in await LoadGames(ct))
        {
            var s = JsonSerializer.Deserialize<Backend.Snapshot>(live.State, Json)!;
            backend.Remember(s.Id, s.StartedAt);
            hub.Restore(new GameSession(s.Id, s.White, s.Black, new TimeControl(s.BaseSeconds, s.IncrementSeconds), s.Rated, hubOptions.Session, backend.Now(),
                s.Moves.Split(' ', StringSplitOptions.RemoveEmptyEntries), s.WhiteMs, s.BlackMs));
        }
        if (hub.ActiveGameCount > 0) log.LogInformation("{Count} laufende Partien wiederhergestellt", hub.ActiveGameCount);
        await base.StartAsync(ct);
    }

    /// <summary>Wartet, bis Redis und Datenbank antworten: Nach einem Neustart des Rechners startet Docker alle Dienste gleichzeitig.</summary>
    private async Task<List<LiveGame>> LoadGames(CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await redis.GetDatabase().KeyDeleteAsync([Bus.Queue, Bus.Matches, Bus.Presence, Bus.Kick]);
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.Database.GetDbConnection().OpenAsync(ct); // direkt, damit EF nicht jeden Versuch ausfuehrlich protokolliert
                return await db.LiveGames.AsNoTracking().ToListAsync(ct);
            }
            catch (Exception e) when (e is Npgsql.NpgsqlException or RedisException or TimeoutException or System.Net.Sockets.SocketException or Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException)
            {
                if (attempt % 15 == 0) log.LogWarning("Warte auf Datenbank und Redis: {Message}", e.GetBaseException().Message);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    /// <summary>PlayerInfo und TimeControl aus dem Spielprotokoll sind Felder, keine Eigenschaften.</summary>
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    protected override Task ExecuteAsync(CancellationToken stop) => Task.WhenAll(
        Loop("Takt", 100, _ => { hub.Tick(); return Task.CompletedTask; }, stop),
        Loop("Paarungen", 150, Matches, stop),
        Loop("Zwischenstände", 1000, SaveLive, stop),
        Loop("Uhrenstände", 10000, _ => { hub.ReportGames(); return Task.CompletedTask; }, stop),
        Loop("Kennzahlen", 2000, Stats, stop),
        RedisQueue(stop), FinishedGames(stop));

    /// <summary>Beim geordneten Herunterfahren den letzten Stand sichern.</summary>
    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        backend.Finished.Writer.TryComplete();
        while (backend.Finished.Reader.TryRead(out var g)) await Save(g, ct);
        hub.ReportGames(); // mit dem Uhrenstand von jetzt
        await SaveLive(ct);
    }

    private async Task Loop(string name, int ms, Func<CancellationToken, Task> step, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ms));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                try { await step(stop); }
                catch (Exception e) when (!stop.IsCancellationRequested) { log.LogError(e, "Fehler: {Name}", name); }
        }
        catch (OperationCanceledException) { }
    }

    private async Task RedisQueue(CancellationToken stop)
    {
        try
        {
            await foreach (var work in backend.RedisWork.Reader.ReadAllAsync(stop))
                try { await work(redis.GetDatabase()); }
                catch (Exception e) when (e is RedisException or RedisTimeoutException) { log.LogError("Redis: {Message}", e.Message); }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Matches(CancellationToken stop)
    {
        var db = redis.GetDatabase();
        while (await db.ListRightPopAsync(Bus.Matches) is { HasValue: true } v)
        {
            var m = JsonSerializer.Deserialize<MatchEntry>((string)v!)!;
            hub.StartMatched(m.First, m.Second, new TimeControl(m.BaseSeconds, m.IncrementSeconds), m.Rated);
        }
        while (await db.ListRightPopAsync(Bus.Kick) is { HasValue: true } id) hub.Kick((string)id!);
    }

    private async Task Stats(CancellationToken stop)
    {
        var db = redis.GetDatabase();
        await db.StringSetAsync(Bus.Stats, JsonSerializer.Serialize(new HubStats(hub.ConnectionCount, hub.OnlineCount, hub.ActiveGameCount, DateTime.UtcNow)), TimeSpan.FromSeconds(10));
        // Nach einem Redis-Neustart fehlt die Menge; deshalb jedes Mal vollstaendig auffrischen.
        var online = backend.Online.Keys.Select(k => (RedisValue)k).ToArray();
        if (online.Length > 0) await db.SetAddAsync(Bus.Presence, online);
        await db.KeyExpireAsync(Bus.Presence, TimeSpan.FromSeconds(30));
    }

    private async Task SaveLive(CancellationToken stop)
    {
        if (backend.Dirty.IsEmpty) return;
        await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
        foreach (string id in backend.Dirty.Keys)
        {
            if (!backend.Dirty.TryRemove(id, out var s)) continue;
            string state = JsonSerializer.Serialize(s, Json);
            // Eine inzwischen beendete Partie darf nicht wieder auftauchen, daher die Pruefung auf games.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "LiveGames" ("Id", "State", "StartedAt", "UpdatedAt") SELECT {s.Id}, {state}::jsonb, {s.StartedAt}, now()
                WHERE NOT EXISTS (SELECT 1 FROM "Games" WHERE "Id" = {s.Id})
                ON CONFLICT ("Id") DO UPDATE SET "State" = excluded."State", "UpdatedAt" = now()
                """, CancellationToken.None);
        }
    }

    private async Task FinishedGames(CancellationToken stop)
    {
        try { await foreach (var g in backend.Finished.Reader.ReadAllAsync(stop)) await Save(g, stop); }
        catch (OperationCanceledException) { }
    }

    private async Task Save(Game g, CancellationToken stop)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { await Persist(g); return; }
            catch (Exception e) when (e is DbUpdateException or Npgsql.NpgsqlException or TimeoutException or InvalidOperationException)
            {
                log.LogError(e, "Partie {Id} nicht gespeichert (Versuch {Attempt})", g.Id, attempt);
                if (attempt >= 8) return;
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, attempt * 2)), stop);
            }
        }
    }

    private async Task Persist(Game g)
    {
        var updates = new List<(string Player, int Rating, int Delta)>();
        await using (var outer = await factory.CreateDbContextAsync())
            await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                updates.Clear();
                await using var db = await factory.CreateDbContextAsync();
                await using var t = await db.Database.BeginTransactionAsync();
                await db.LiveGames.Where(l => l.Id == g.Id).ExecuteDeleteAsync();
                if (!await db.Games.AnyAsync(x => x.Id == g.Id) && g.Result != "*") // abgebrochene Partien nicht archivieren
                {
                    if (g.Rated) updates.AddRange(await Rate(db, g));
                    db.Games.Add(g);
                    await db.SaveChangesAsync();
                }
                await t.CommitAsync();
            });
        foreach (var (player, rating, delta) in updates)
        {
            backend.SetRating(player, g.Category, rating);
            hub.NotifyRating(g.Id, player, rating, delta);
        }
    }

    private static async Task<List<(string, int, int)>> Rate(ChessDb db, Game g)
    {
        Guid white = Guid.ParseExact(g.WhiteId, "N"), black = Guid.ParseExact(g.BlackId, "N");
        // Feste Reihenfolge beim Sperren verhindert Verklemmungen zwischen gleichzeitig endenden Partien.
        foreach (var id in new[] { white, black }.Order())
        {
            await db.Database.ExecuteSqlAsync($"""INSERT INTO "Ratings" ("UserId", "Category", "Value", "Games", "Wins", "Losses", "Draws") VALUES ({id}, {g.Category}, {Rating.Initial}, 0, 0, 0, 0) ON CONFLICT DO NOTHING""");
            await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "Ratings" WHERE "UserId" = {id} AND "Category" = {g.Category} FOR UPDATE""");
        }
        var w = await db.Ratings.SingleAsync(r => r.UserId == white && r.Category == g.Category);
        var b = await db.Ratings.SingleAsync(r => r.UserId == black && r.Category == g.Category);
        double score = g.Result == "1-0" ? 1 : g.Result == "0-1" ? 0 : .5;
        int dw = Elo.Delta(w.Value, b.Value, score, w.Games), dbk = Elo.Delta(b.Value, w.Value, 1 - score, b.Games);
        Apply(w, dw, score); Apply(b, dbk, 1 - score);
        g.WhiteDelta = dw; g.BlackDelta = dbk;
        return [(g.WhiteId, w.Value, dw), (g.BlackId, b.Value, dbk)];
    }

    private static void Apply(Rating r, int delta, double score)
    {
        r.Value += delta; r.Games++;
        if (score == 1) r.Wins++; else if (score == 0) r.Losses++; else r.Draws++;
    }
}
