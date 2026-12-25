global using ChessDbFactory = Microsoft.EntityFrameworkCore.IDbContextFactory<ChessMaster.Data.ChessDb>;
using System.Security.Claims;
using ChessMaster.ChessCore;
using ChessMaster.Data;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace ChessMaster.Api;

public sealed record AvatarRequest(string? Avatar);
public sealed record NameRequest(string? Username);
public sealed record GameDto(string Id, string White, string Black, string WhiteId, string BlackId, string Result, string Reason, string TimeControl, string Category, bool Rated,
    DateTime StartedAt, int Plies, int? RatingDelta, string[]? Moves);
public sealed record LeaderDto(int Rank, string Id, string Username, string Avatar, int Rating, int Games);
public sealed record FriendDto(string Id, string Username, string Avatar, string Status, bool Online, int Rating);

internal static class PlayerEndpoints
{
    private static readonly HashSet<string> Avatars = [.. from side in new[] { "w", "b" } from kind in new[] { "pawn", "knight", "bishop", "rook", "queen", "king" } select side + "_" + kind];
    private static readonly HashSet<string> Categories = ["bullet", "blitz", "rapid", "classical"];

    private static GameDto Dto(Data.Game g, string? me, bool moves) => new(g.Id, g.WhiteName, g.BlackName, g.WhiteId, g.BlackId, g.Result, g.Reason, g.BaseSeconds + "+" + g.IncrementSeconds, g.Category, g.Rated,
        g.StartedAt, g.Plies, g.WhiteId == me ? g.WhiteDelta : g.BlackId == me ? g.BlackDelta : null, moves ? g.Moves.Split(' ', StringSplitOptions.RemoveEmptyEntries) : null);

    public static void MapPlayers(this RouteGroupBuilder api)
    {
        api.MapGet("/me", async (ClaimsPrincipal me, ChessDbFactory f) =>
        {
            if (me.IsGuest()) return Results.Ok(UserDto.Guest(me.PlayerId(), me.Identity!.Name!));
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            var user = await db.Users.AsNoTracking().Include(u => u.Ratings).SingleOrDefaultAsync(u => u.Id == id);
            return user == null || user.IsBanned ? Results.Unauthorized() : Results.Ok(UserDto.From(user));
        }).RequireAuthorization();

        api.MapPatch("/me", async (AvatarRequest r, ClaimsPrincipal me, ChessDbFactory f) =>
        {
            if (r.Avatar == null || !Avatars.Contains(r.Avatar)) return AuthEndpoints.Fail(400, "Dieses Profilbild gibt es nicht.");
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            var user = await db.Users.Include(u => u.Ratings).SingleOrDefaultAsync(u => u.Id == id);
            if (user == null) return Results.Unauthorized();
            user.Avatar = r.Avatar;
            await db.SaveChangesAsync();
            return Results.Ok(UserDto.From(user));
        }).RequireAuthorization("account");

        // Entfernt Konto, Wertungen und Freundschaften; archivierte Partien behalten nur noch einen neutralen Namen.
        api.MapDelete("/me", async (ClaimsPrincipal me, ChessDbFactory f, IConnectionMultiplexer redis) =>
        {
            await using var db = await f.CreateDbContextAsync();
            string player = me.PlayerId();
            var id = me.UserId();
            await db.Games.Where(g => g.WhiteId == player).ExecuteUpdateAsync(s => s.SetProperty(g => g.WhiteName, "Gelöscht"));
            await db.Games.Where(g => g.BlackId == player).ExecuteUpdateAsync(s => s.SetProperty(g => g.BlackName, "Gelöscht"));
            await db.Users.Where(u => u.Id == id && !u.IsAdmin).ExecuteDeleteAsync();
            await redis.GetDatabase().ListLeftPushAsync(Bus.Kick, player);
            return Results.NoContent();
        }).RequireAuthorization("account");

        api.MapGet("/me/games", async (ClaimsPrincipal me, ChessDbFactory f, int page = 1) =>
        {
            await using var db = await f.CreateDbContextAsync();
            string id = me.PlayerId();
            var list = await db.Games.AsNoTracking().Where(g => g.WhiteId == id || g.BlackId == id).OrderByDescending(g => g.EndedAt)
                .Skip((Math.Clamp(page, 1, 1000) - 1) * 30).Take(30).ToListAsync();
            return list.Select(g => Dto(g, id, false));
        }).RequireAuthorization();

        api.MapGet("/games/{id}", async (string id, ClaimsPrincipal me, ChessDbFactory f) =>
        {
            await using var db = await f.CreateDbContextAsync();
            var g = await db.Games.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            return g == null ? AuthEndpoints.Fail(404, "Diese Partie gibt es nicht.") : Results.Ok(Dto(g, me.PlayerId(), true));
        }).RequireAuthorization();

        api.MapGet("/games/{id}/pgn", async (string id, ChessDbFactory f) =>
        {
            await using var db = await f.CreateDbContextAsync();
            var g = await db.Games.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            if (g == null) return AuthEndpoints.Fail(404, "Diese Partie gibt es nicht.");
            var tags = new Dictionary<string, string>
            {
                ["Event"] = g.Rated ? "Gewertete Partie" : "Freie Partie", ["Site"] = "ChessMaster", ["Date"] = g.StartedAt.ToString("yyyy.MM.dd"),
                ["White"] = g.WhiteName, ["Black"] = g.BlackName, ["TimeControl"] = g.BaseSeconds == 0 ? "-" : g.BaseSeconds + "+" + g.IncrementSeconds
            };
            var game = ChessGame.FromUciMoves(g.Moves.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            return Results.Text(Pgn.Write(game, tags, g.Result), "application/x-chess-pgn");
        }).RequireAuthorization();

        api.MapGet("/users/{name}", async (string name, ChessDbFactory f) =>
        {
            await using var db = await f.CreateDbContextAsync();
            string n = name.ToLowerInvariant();
            var user = await db.Users.AsNoTracking().Include(u => u.Ratings).SingleOrDefaultAsync(u => u.NormalizedName == n && !u.IsBanned);
            return user == null ? AuthEndpoints.Fail(404, "Diesen Spieler gibt es nicht.") : Results.Ok(UserDto.From(user));
        }).RequireAuthorization();

        api.MapGet("/leaderboard/{category}", async (string category, ChessDbFactory f) =>
        {
            if (!Categories.Contains(category)) return AuthEndpoints.Fail(404, "Diese Rangliste gibt es nicht.");
            await using var db = await f.CreateDbContextAsync();
            var rows = await db.Ratings.AsNoTracking().Where(r => r.Category == category && r.Games > 0 && !r.User!.IsBanned)
                .OrderByDescending(r => r.Value).ThenByDescending(r => r.Games).Take(50).Select(r => new { r.User!.Id, r.User.Username, r.User.Avatar, r.Value, r.Games }).ToListAsync();
            return Results.Ok(rows.Select((r, i) => new LeaderDto(i + 1, r.Id.ToString("N"), r.Username, r.Avatar, r.Value, r.Games)));
        });
    }

    public static void MapFriends(this RouteGroupBuilder api)
    {
        var friends = api.MapGroup("/friends").RequireAuthorization("account");

        friends.MapGet("/", async (ClaimsPrincipal me, ChessDbFactory f, IConnectionMultiplexer redis) =>
        {
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            var links = await db.Friendships.AsNoTracking().AsSplitQuery().Where(x => x.RequesterId == id || x.AddresseeId == id)
                .Include(x => x.Requester!.Ratings).Include(x => x.Addressee!.Ratings).ToListAsync();
            var rows = links.Select(x => new { x.Accepted, Mine = x.RequesterId == id, Other = x.RequesterId == id ? x.Addressee! : x.Requester! }).ToList();
            var online = rows.Count == 0 ? [] : await redis.GetDatabase().SetContainsAsync(Bus.Presence, [.. rows.Select(r => (RedisValue)r.Other.PlayerId)]);
            return rows.Select((r, i) => new FriendDto(r.Other.PlayerId, r.Other.Username, r.Other.Avatar, r.Accepted ? "friend" : r.Mine ? "outgoing" : "incoming", r.Accepted && online[i], r.Other.Ratings.Find(x => x.Category == "blitz")?.Value ?? Rating.Initial))
                .OrderBy(r => r.Status == "incoming" ? 0 : r.Status == "friend" ? 1 : 2).ThenByDescending(r => r.Online).ThenBy(r => r.Username);
        });

        friends.MapPost("/", async (NameRequest r, ClaimsPrincipal me, ChessDbFactory f) =>
        {
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            string name = (r.Username ?? "").ToLowerInvariant();
            var other = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedName == name && !u.IsBanned);
            if (other == null) return AuthEndpoints.Fail(404, "Diesen Spieler gibt es nicht.");
            if (other.Id == id) return AuthEndpoints.Fail(400, "Du kannst dich nicht selbst hinzufügen.");
            var existing = await db.Friendships.SingleOrDefaultAsync(x => (x.RequesterId == id && x.AddresseeId == other.Id) || (x.RequesterId == other.Id && x.AddresseeId == id));
            if (existing is { Accepted: true }) return AuthEndpoints.Fail(409, "Ihr seid schon befreundet.");
            if (existing != null && existing.RequesterId == id) return AuthEndpoints.Fail(409, "Deine Anfrage ist schon unterwegs.");
            if (existing != null) existing.Accepted = true; // Gegenanfrage gilt als Zusage
            else
            {
                if (await db.Friendships.CountAsync(x => x.RequesterId == id) >= 200) return AuthEndpoints.Fail(400, "Du hast zu viele offene Anfragen und Freunde.");
                db.Friendships.Add(new Friendship { RequesterId = id, AddresseeId = other.Id, CreatedAt = DateTime.UtcNow });
            }
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        friends.MapPost("/{other}/accept", async (string other, ClaimsPrincipal me, ChessDbFactory f) =>
        {
            if (!Guid.TryParseExact(other, "N", out var from)) return Results.NotFound();
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            int n = await db.Friendships.Where(x => x.RequesterId == from && x.AddresseeId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Accepted, true));
            return n == 0 ? AuthEndpoints.Fail(404, "Diese Anfrage gibt es nicht mehr.") : Results.NoContent();
        });

        friends.MapDelete("/{other}", async (string other, ClaimsPrincipal me, ChessDbFactory f) =>
        {
            if (!Guid.TryParseExact(other, "N", out var o)) return Results.NotFound();
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            await db.Friendships.Where(x => (x.RequesterId == id && x.AddresseeId == o) || (x.RequesterId == o && x.AddresseeId == id)).ExecuteDeleteAsync();
            return Results.NoContent();
        });
    }
}
