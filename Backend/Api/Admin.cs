using System.Security.Cryptography;
using System.Text.Json;
using ChessMaster.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace ChessMaster.Api;

internal static class AdminEndpoints
{
    public static void MapAdmin(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization("admin");

        admin.MapGet("/overview", async (ChessDbFactory f, IConnectionMultiplexer redis) =>
        {
            await using var db = await f.CreateDbContextAsync();
            var r = redis.GetDatabase();
            string? stats = await r.StringGetAsync(Bus.Stats);
            var since = DateTime.UtcNow.AddDays(-1);
            return new
            {
                Hub = stats == null ? null : JsonSerializer.Deserialize<HubStats>(stats), Waiting = await r.HashLengthAsync(Bus.Queue),
                Users = await db.Users.CountAsync(), NewUsers = await db.Users.CountAsync(u => u.CreatedAt > since),
                Games = await db.Games.CountAsync(), GamesToday = await db.Games.CountAsync(g => g.EndedAt > since)
            };
        });

        admin.MapGet("/users", async (ChessDbFactory f, string? q, int page = 1) =>
        {
            await using var db = await f.CreateDbContextAsync();
            string like = (q ?? "").ToLowerInvariant();
            return await db.Users.AsNoTracking().Where(u => u.NormalizedName.Contains(like)).OrderByDescending(u => u.LastSeenAt).Skip((Math.Clamp(page, 1, 10000) - 1) * 50).Take(50)
                .Select(u => new { Id = u.Id.ToString("N"), u.Username, u.IsAdmin, u.IsBanned, u.CreatedAt, u.LastSeenAt, Games = u.Ratings.Sum(r => r.Games) }).ToListAsync();
        });

        admin.MapGet("/games", async (ChessDbFactory f) =>
        {
            await using var db = await f.CreateDbContextAsync();
            return await db.Games.AsNoTracking().OrderByDescending(g => g.EndedAt).Take(50)
                .Select(g => new { g.Id, g.WhiteName, g.BlackName, g.Result, g.Reason, g.Category, g.Rated, g.Plies, g.EndedAt }).ToListAsync();
        });

        admin.MapPost("/users/{id}/ban", (string id, ChessDbFactory f, IConnectionMultiplexer redis) => SetBan(id, true, f, redis));
        admin.MapPost("/users/{id}/unban", (string id, ChessDbFactory f, IConnectionMultiplexer redis) => SetBan(id, false, f, redis));

        admin.MapPost("/users/{id}/reset-password", async (string id, ChessDbFactory f, IConnectionMultiplexer redis, IPasswordHasher<User> hasher) =>
        {
            if (!Guid.TryParseExact(id, "N", out var user)) return Results.NotFound();
            string password = NewPassword(), hash = hasher.HashPassword(null!, password);
            await using var db = await f.CreateDbContextAsync();
            int n = await db.Users.Where(u => u.Id == user && !u.IsAdmin).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash).SetProperty(u => u.TokenVersion, u => u.TokenVersion + 1));
            if (n == 0) return AuthEndpoints.Fail(404, "Konto nicht gefunden oder Verwaltungskonto.");
            // Erst speichern, dann trennen: Sonst koennte sich der Client mit dem alten Token gleich wieder verbinden.
            await redis.GetDatabase().ListLeftPushAsync(Bus.Kick, user.ToString("N"));
            return Results.Ok(new { Password = password });
        });
    }

    /// <summary>Rund 74 Bit Zufall in drei Fuenfergruppen, ohne leicht verwechselbare Zeichen.</summary>
    private static string NewPassword()
    {
        string s = RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 15);
        return s[..5] + "-" + s[5..10] + "-" + s[10..];
    }

    private static async Task<IResult> SetBan(string id, bool banned, ChessDbFactory f, IConnectionMultiplexer redis)
    {
        if (!Guid.TryParseExact(id, "N", out var user)) return Results.NotFound();
        await using var db = await f.CreateDbContextAsync();
        int n = await db.Users.Where(u => u.Id == user && !u.IsAdmin).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsBanned, banned));
        if (n == 0) return AuthEndpoints.Fail(404, "Konto nicht gefunden oder Verwaltungskonto.");
        if (banned) await redis.GetDatabase().ListLeftPushAsync(Bus.Kick, id);
        return Results.NoContent();
    }
}
