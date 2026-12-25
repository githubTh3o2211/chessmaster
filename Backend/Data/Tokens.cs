using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ChessMaster.Data;

/// <summary>Signierte Zugangstoken fuer REST und WebSocket.</summary>
public sealed class Tokens
{
    private const string Issuer = "chessmaster";
    private readonly SymmetricSecurityKey _key;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };
    public TokenValidationParameters Validation { get; }

    public Tokens(IConfiguration config)
    {
        var secret = Encoding.UTF8.GetBytes(config.Require("Jwt:Secret"));
        if (secret.Length < 32) throw new InvalidOperationException("Jwt:Secret muss mindestens 32 Zeichen lang sein.");
        _key = new SymmetricSecurityKey(secret);
        Validation = new TokenValidationParameters
        {
            ValidIssuer = Issuer, ValidAudience = Issuer, IssuerSigningKey = _key, ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "name", RoleClaimType = "role", ClockSkew = TimeSpan.FromSeconds(30)
        };
    }

    public string Create(string playerId, string name, bool guest, bool admin, int version = 0)
    {
        var claims = new Dictionary<string, object> { ["sub"] = playerId, ["name"] = name };
        if (guest) claims["guest"] = "1";
        else claims["ver"] = version;
        if (admin) claims["role"] = "admin";
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Issuer, Claims = claims, Expires = DateTime.UtcNow.AddDays(guest ? 7 : 30),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        });
    }

    /// <summary>Stand von User.TokenVersion bei der Ausstellung; aeltere Tokens ohne diese Angabe gelten als 0.</summary>
    public static int Version(ClaimsIdentity identity) => int.TryParse(identity.FindFirst("ver")?.Value, out int v) ? v : 0;

    public async Task<ClaimsIdentity?> ValidateAsync(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096) return null;
        var r = await _handler.ValidateTokenAsync(token, Validation);
        return r.IsValid ? r.ClaimsIdentity : null;
    }
}
