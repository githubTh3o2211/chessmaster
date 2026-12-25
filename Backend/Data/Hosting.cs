using System.Net;
using System.Text;
using ChessMaster.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using StackExchange.Redis;

namespace ChessMaster.Data;

/// <summary>Falsche Angabe in der Konfiguration; die Meldung allein genuegt zum Beheben.</summary>
public sealed class ConfigurationException(string message) : Exception(message);

/// <summary>Gemeinsame Einrichtung aller drei Dienste.</summary>
public static class Hosting
{
    public static string Require(this IConfiguration config, string key) =>
        config[key] is { Length: > 0 } v ? v : throw new ConfigurationException($"Konfiguration '{key}' fehlt (siehe .env.example).");

    /// <summary>
    /// Beendet den Dienst bei einem unbehandelten Fehler mit Meldung und Code 1. Ohne das bricht .NET den Prozess ab,
    /// und das Betriebssystem legt ein Speicherabbild samt Geheimnissen an (unter Docker Desktop rund 200 MB in %TEMP%\wsl-crashes).
    /// </summary>
    public static void ReportFatalErrors() => AppDomain.CurrentDomain.UnhandledException += (_, a) =>
    {
        if (a.ExceptionObject is OperationCanceledException) Environment.Exit(0); // waehrend des Starts angehalten
        Console.Error.WriteLine("Abbruch: " + Describe((Exception)a.ExceptionObject));
        Environment.Exit(1);
    };

    /// <summary>Nur bei Fehlern, die der Betreiber beheben kann, genuegt die Meldung; sonst hilft der Aufrufverlauf.</summary>
    private static string Describe(Exception e)
    {
        if (e is ConfigurationException) return e.Message;
        for (var i = e; i != null; i = i.InnerException)
            if (i is PostgresException p ? p.SqlState[..2] is "08" or "28" or "3D" or "53" or "57" : i is NpgsqlException) return "Datenbank: " + i.GetBaseException().Message;
        return e.ToString();
    }

    public static void AddChessDatabase(this WebApplicationBuilder b)
    {
        string connection = b.Configuration.Require("ConnectionStrings:Postgres");
        b.Services.AddDbContextFactory<ChessDb>(o => o.UseNpgsql(connection, n => n.EnableRetryOnFailure(3)));
        b.Services.AddHealthChecks().AddCheck<DatabaseCheck>("postgres");
    }

    public static void AddChessRedis(this WebApplicationBuilder b)
    {
        var options = ConfigurationOptions.Parse(b.Configuration.Require("ConnectionStrings:Redis"));
        options.AbortOnConnectFail = false;
        b.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
        b.Services.AddHealthChecks().AddCheck<RedisCheck>("redis");
    }

    public static void AddForwardedHeaders(this WebApplicationBuilder b) => b.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        // Die Dienste sind nur ueber das Gateway im internen Docker-Netz erreichbar, dessen Adresse wechselt.
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });

    public static void MapChessHealth(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
    }

    /// <summary>Selbsttest fuer den Docker-Healthcheck; die Laufzeit-Images enthalten weder curl noch wget.</summary>
    public static async Task<bool> IsHealthCheck(string[] args)
    {
        if (!args.Contains("--healthcheck")) return false;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try { Environment.ExitCode = (await http.GetAsync("http://127.0.0.1:8080/health/ready")).StatusCode == HttpStatusCode.OK ? 0 : 1; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Environment.ExitCode = 1; }
        return true;
    }

    private sealed class DatabaseCheck(IDbContextFactory<ChessDb> factory) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            return await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
    }

    private sealed class RedisCheck(IConnectionMultiplexer redis) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
            Task.FromResult(redis.IsConnected ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy());
    }
}

/// <summary>Redis-Schluessel und Nachrichten zwischen den Diensten.</summary>
public static class Bus
{
    /// <summary>Hash: Spieler-Id -> QueueEntry. Schreibt der Multiplayer-Dienst, liest und leert das Matchmaking.</summary>
    public const string Queue = "cm:queue";
    /// <summary>Liste fertiger Paarungen, geleert vom Multiplayer-Dienst.</summary>
    public const string Matches = "cm:matches";
    /// <summary>Menge aller verbundenen Spieler; laeuft ab, wenn der Multiplayer-Dienst ausfaellt.</summary>
    public const string Presence = "cm:presence";
    /// <summary>Kennzahlen des Multiplayer-Dienstes als HubStats.</summary>
    public const string Stats = "cm:stats";
    /// <summary>Liste zu trennender Spieler.</summary>
    public const string Kick = "cm:kick";
}

public sealed record QueueEntry(string PlayerId, int Rating, int BaseSeconds, int IncrementSeconds, bool Rated, long Since)
{
    public TimeControl TimeControl => new(BaseSeconds, IncrementSeconds);
}
public sealed record MatchEntry(string First, string Second, int BaseSeconds, int IncrementSeconds, bool Rated);
public sealed record HubStats(int Connections, int Online, int Games, DateTime At);
