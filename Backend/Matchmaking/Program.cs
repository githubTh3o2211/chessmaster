using System.Text.Json;
using ChessMaster.Data;
using ChessMaster.Matchmaking;
using StackExchange.Redis;

Hosting.ReportFatalErrors();
if (await Hosting.IsHealthCheck(args)) return;
var builder = WebApplication.CreateBuilder(args);
builder.AddChessRedis();
builder.Services.AddHostedService<Worker>();
var app = builder.Build();
app.MapChessHealth();
app.Run();

/// <summary>Bildet zweimal je Sekunde Paarungen. Zustandslos: Die Warteschlange liegt in Redis und uebersteht einen Neustart.</summary>
internal sealed class Worker(IConnectionMultiplexer redis, ILogger<Worker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await Step(redis.GetDatabase()); }
            catch (Exception e) when (e is RedisException or RedisTimeoutException) { log.LogWarning("Redis nicht erreichbar: {Message}", e.Message); }
        }
    }

    private async Task Step(IDatabase db)
    {
        var entries = (await db.HashGetAllAsync(Bus.Queue)).ToDictionary(e => (string)e.Name!, e => e.Value);
        if (entries.Count < 2) return;
        var queue = entries.Values.Select(v => JsonSerializer.Deserialize<QueueEntry>((string)v!)!).ToList();
        foreach (var (a, b) in Matcher.Pair(queue, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
        {
            // Nur wenn beide unveraendert warten, atomar entnehmen und paaren.
            var t = db.CreateTransaction();
            t.AddCondition(Condition.HashEqual(Bus.Queue, a.PlayerId, entries[a.PlayerId]));
            t.AddCondition(Condition.HashEqual(Bus.Queue, b.PlayerId, entries[b.PlayerId]));
            _ = t.HashDeleteAsync(Bus.Queue, [a.PlayerId, b.PlayerId]);
            _ = t.ListLeftPushAsync(Bus.Matches, JsonSerializer.Serialize(new MatchEntry(a.PlayerId, b.PlayerId, a.BaseSeconds, a.IncrementSeconds, a.Rated)));
            if (await t.ExecuteAsync()) log.LogInformation("Paarung {Base}+{Inc}, gewertet {Rated}, Abstand {Gap}", a.BaseSeconds, a.IncrementSeconds, a.Rated, Math.Abs(a.Rating - b.Rating));
        }
    }
}
