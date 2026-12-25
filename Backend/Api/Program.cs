using System.Threading.RateLimiting;
using ChessMaster.Api;
using ChessMaster.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

Hosting.ReportFatalErrors();
if (await Hosting.IsHealthCheck(args)) return;
var builder = WebApplication.CreateBuilder(args);
builder.AddChessDatabase();
builder.AddForwardedHeaders();
builder.Services.AddSingleton<Tokens>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

if (args.Contains("--migrate")) { await using var migration = builder.Build(); await Migration.Run(migration); return; }

builder.AddChessRedis();
builder.WebHost.ConfigureKestrel(k => { k.Limits.MaxRequestBodySize = 16 * 1024; k.AddServerHeader = false; });
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<Tokens>((o, t) => { o.MapInboundClaims = false; o.TokenValidationParameters = t.Validation; o.Events = new JwtBearerEvents { OnTokenValidated = AuthEndpoints.CheckAccount }; });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("account", p => p.RequireAuthenticatedUser().RequireAssertion(c => !c.User.HasClaim("guest", "1")))
    .AddPolicy("admin", p => p.RequireRole("admin"));

int authLimit = builder.Configuration.GetValue("RateLimits:AuthPerMinute", 20), apiLimit = builder.Configuration.GetValue("RateLimits:ApiPerMinute", 300);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static string Address(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "?";
    FixedWindowRateLimiterOptions Window(int n) => new() { PermitLimit = n, Window = TimeSpan.FromMinutes(1) };
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c =>
        c.Request.Path.StartsWithSegments("/health") ? RateLimitPartition.GetNoLimiter("") : RateLimitPartition.GetFixedWindowLimiter(Address(c), _ => Window(apiLimit)));
    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(Address(c), _ => Window(authLimit)));
});

var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (c, next) =>
{
    c.Response.Headers.XContentTypeOptions = "nosniff";
    if (c.Request.Path.StartsWithSegments("/admin"))
    {
        c.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'";
        c.Response.Headers["Referrer-Policy"] = "no-referrer";
    }
    await next();
});
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapChessHealth();
app.MapOpenApi("/api/openapi.json");

var api = app.MapGroup("/api");
api.MapAuth();
api.MapPlayers();
api.MapFriends();
api.MapAdmin();
app.Run();

internal static class Migration
{
    /// <summary>Bringt das Schema auf den aktuellen Stand und legt bei Bedarf das Verwaltungskonto an.</summary>
    public static async Task Run(WebApplication app)
    {
        app.Services.GetRequiredService<Tokens>(); // prueft Jwt:Secret, bevor die uebrigen Dienste starten
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<ChessDb>>().CreateDbContextAsync();
        await db.Database.MigrateAsync();
        app.Logger.LogInformation("Datenbankschema aktuell");
        string? name = app.Configuration["Admin:Username"], password = app.Configuration["Admin:Password"];
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(password)) return;
        if (AuthEndpoints.Check(name, password) is { } error) throw new ConfigurationException("Admin-Konto: " + error);
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedName == name.ToLowerInvariant());
        if (user != null && !user.IsAdmin) throw new ConfigurationException($"Der Name '{name}' gehoert bereits einem gewoehnlichen Konto.");
        if (user == null) db.Users.Add(user = AuthEndpoints.NewUser(name));
        user.IsAdmin = true;
        var hasher = app.Services.GetRequiredService<IPasswordHasher<User>>();
        if (user.PasswordHash == "" || hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed) user.PasswordHash = hasher.HashPassword(user, password);
        await db.SaveChangesAsync();
        app.Logger.LogInformation("Verwaltungskonto bereit");
    }
}
