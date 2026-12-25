using System.Security.Claims;
using ChessMaster.Data;
using ChessMaster.GameServer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ChessMaster.Api;

public sealed record GuestRequest(string? Name);
public sealed record Credentials(string? Username, string? Password);
public sealed record RatingDto(int Rating, int Games, int Wins, int Losses, int Draws);
public sealed record UserDto(string Id, string Username, string? Avatar, bool IsGuest, DateTime CreatedAt, Dictionary<string, RatingDto> Ratings)
{
    public static UserDto From(User u) => new(u.PlayerId, u.Username, u.Avatar, false, u.CreatedAt, u.Ratings.ToDictionary(r => r.Category, r => new RatingDto(r.Value, r.Games, r.Wins, r.Losses, r.Draws)));
    public static UserDto Guest(string id, string name) => new(id, name, null, true, DateTime.UtcNow, []);
}
public sealed record SessionDto(string Token, UserDto User);

internal static class AuthEndpoints
{
    public static IResult Fail(int status, string detail) => Results.Problem(detail, statusCode: status);
    public static string PlayerId(this ClaimsPrincipal p) => p.FindFirstValue("sub")!;
    public static Guid UserId(this ClaimsPrincipal p) => Guid.ParseExact(p.PlayerId(), "N");
    public static bool IsGuest(this ClaimsPrincipal p) => p.HasClaim("guest", "1");
    public static int TokenVersion(this ClaimsPrincipal p) => Tokens.Version((ClaimsIdentity)p.Identity!);

    /// <summary>Lehnt Tokens gesperrter und geloeschter Konten ab sowie solche, die vor dem Zuruecksetzen des Passworts ausgestellt wurden.</summary>
    public static async Task CheckAccount(TokenValidatedContext c)
    {
        var me = c.Principal!;
        if (me.IsGuest()) return;
        await using var db = await c.HttpContext.RequestServices.GetRequiredService<ChessDbFactory>().CreateDbContextAsync();
        Guid id = me.UserId();
        int version = me.TokenVersion();
        if (!await db.Users.AnyAsync(u => u.Id == id && u.TokenVersion == version && !u.IsBanned)) c.Fail("Token widerrufen");
    }

    public static User NewUser(string name) => new()
    {
        Id = Guid.CreateVersion7(), Username = name, NormalizedName = name.ToLowerInvariant(), PasswordHash = "", CreatedAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow
    };

    public static string? Check(string? name, string? password)
    {
        if (name == null || name.Length is < 3 or > 20 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return "Der Benutzername braucht 3 bis 20 Zeichen: Buchstaben, Ziffern, _ oder -.";
        if (password == null || password.Length is < 8 or > 128) return "Das Passwort braucht 8 bis 128 Zeichen.";
        return null;
    }

    public static void MapAuth(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").RequireRateLimiting("auth");

        auth.MapPost("/guest", (GuestRequest r, Tokens tokens) =>
        {
            string id = "g" + Guid.NewGuid().ToString("N"), name = PlayerNames.Clean(r.Name);
            return Results.Ok(new SessionDto(tokens.Create(id, name, true, false), UserDto.Guest(id, name)));
        });

        auth.MapPost("/register", async (Credentials r, ChessDbFactory f, Tokens tokens, IPasswordHasher<User> hasher) =>
        {
            if (Check(r.Username, r.Password) is { } error) return Fail(400, error);
            await using var db = await f.CreateDbContextAsync();
            var user = NewUser(r.Username!);
            user.PasswordHash = hasher.HashPassword(user, r.Password!);
            db.Users.Add(user);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Fail(409, "Dieser Benutzername ist schon vergeben."); }
            return Results.Ok(Session(user, tokens));
        });

        auth.MapPost("/login", async (Credentials r, ChessDbFactory f, Tokens tokens, IPasswordHasher<User> hasher) =>
        {
            const string wrong = "Benutzername oder Passwort stimmt nicht.";
            if (Check(r.Username, r.Password) != null) return Fail(401, wrong);
            await using var db = await f.CreateDbContextAsync();
            string name = r.Username!.ToLowerInvariant();
            var user = await db.Users.Include(u => u.Ratings).SingleOrDefaultAsync(u => u.NormalizedName == name);
            // Auch bei unbekanntem Namen rechnen, damit die Antwortzeit nichts verraet.
            if (user == null) { hasher.HashPassword(NewUser("unbekannt"), r.Password!); return Fail(401, wrong); }
            var result = hasher.VerifyHashedPassword(user, user.PasswordHash, r.Password!);
            if (result == PasswordVerificationResult.Failed) return Fail(401, wrong);
            if (user.IsBanned) return Fail(403, "Dieses Konto ist gesperrt.");
            if (result == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = hasher.HashPassword(user, r.Password!);
            user.LastSeenAt = DateTime.UtcNow;
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { return Fail(401, wrong); } // Passwort wurde gerade zurueckgesetzt
            return Results.Ok(Session(user, tokens));
        });

        // Eigenes Limit genuegt nicht: Die Erneuerung laeuft bei jedem Programmstart und braucht ein gueltiges Token.
        api.MapPost("/auth/refresh", async (ClaimsPrincipal me, ChessDbFactory f, Tokens tokens) =>
        {
            if (me.IsGuest())
            {
                string name = me.Identity!.Name!;
                return Results.Ok(new SessionDto(tokens.Create(me.PlayerId(), name, true, false), UserDto.Guest(me.PlayerId(), name)));
            }
            await using var db = await f.CreateDbContextAsync();
            var id = me.UserId();
            var user = await db.Users.AsNoTracking().Include(u => u.Ratings).SingleOrDefaultAsync(u => u.Id == id);
            return user == null || user.IsBanned || user.TokenVersion != me.TokenVersion() ? Fail(401, "Dieses Konto ist nicht mehr gültig.") : Results.Ok(Session(user, tokens));
        }).RequireAuthorization();
    }

    private static SessionDto Session(User u, Tokens tokens) => new(tokens.Create(u.PlayerId, u.Username, false, u.IsAdmin, u.TokenVersion), UserDto.From(u));
}
