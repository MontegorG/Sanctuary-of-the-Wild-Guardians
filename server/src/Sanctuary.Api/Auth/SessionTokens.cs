using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Sanctuary.Domain.Players;

namespace Sanctuary.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "sanctuary-api";

    public string Audience { get; set; } = "sanctuary-game";

    /// <summary>HMAC key, at least 32 bytes. Lives in user secrets / App Service settings only.</summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Lifetime of the short access token. The game refreshes it silently.</summary>
    public int AccessTokenMinutes { get; set; } = 60;

    /// <summary>"Remember this device": the session lasts this long since the player last played.</summary>
    public int RememberDeviceDays { get; set; } = 30;

    /// <summary>Without "Remember this device": the session ends after this long (and isn't saved on the device).</summary>
    public int SessionHours { get; set; } = 12;

    public SymmetricSecurityKey GetKey()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey ?? string.Empty);
        if (bytes.Length < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is missing or shorter than 32 bytes. Set it with 'dotnet user-secrets set Jwt:SigningKey <value>' (see server/README.md).");
        }
        return new SymmetricSecurityKey(bytes);
    }

    public TokenValidationParameters ToValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = GetKey(),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = "name",
    };
}

public sealed record SessionToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues the game's own session tokens (JWT) after a player proves who they are.</summary>
public sealed class SessionTokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JwtOptions _options = options.Value;

    public const string SessionIdClaim = "sid";

    public SessionToken Issue(Player player, Guid sessionId)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(_options.AccessTokenMinutes);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, player.Id.ToString()),
                new Claim("name", player.DisplayName),
                new Claim(SessionIdClaim, sessionId.ToString()),
            ]),
            SigningCredentials = new SigningCredentials(_options.GetKey(), SecurityAlgorithms.HmacSha256),
        };

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        return new SessionToken(handler.WriteToken(handler.CreateToken(descriptor)), expires);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid? GetPlayerId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return Guid.TryParse(sub, out var id) ? id : null;
    }

    public static Guid? GetSessionId(this ClaimsPrincipal user)
    {
        var sid = user.FindFirstValue(SessionTokenService.SessionIdClaim);
        return Guid.TryParse(sid, out var id) ? id : null;
    }
}
