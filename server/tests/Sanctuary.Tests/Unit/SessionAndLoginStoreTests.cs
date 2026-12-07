using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Sanctuary.Api.Auth;
using Sanctuary.Domain.Players;

namespace Sanctuary.Tests.Unit;

public class SessionTokenServiceTests
{
    private static readonly JwtOptions Options = new()
    {
        SigningKey = "unit-test-signing-key-that-is-long-enough-123456",
        AccessTokenMinutes = 60,
    };

    [Fact]
    public void Issued_token_validates_and_carries_player_and_session_ids()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var service = new SessionTokenService(Microsoft.Extensions.Options.Options.Create(Options), clock);
        var player = new Player { DisplayName = "WildKeeper" };
        var sessionId = Guid.NewGuid();

        var session = service.Issue(player, sessionId);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(session.Token, Options.ToValidationParameters(), out _);
        Assert.Equal(player.Id, principal.GetPlayerId());
        Assert.Equal(sessionId, principal.GetSessionId());
        Assert.Equal("WildKeeper", principal.Identity!.Name);
        Assert.Equal(clock.GetUtcNow().AddMinutes(60), session.ExpiresAt);
    }

    [Fact]
    public void Token_signed_with_another_key_is_rejected()
    {
        var service = new SessionTokenService(Microsoft.Extensions.Options.Options.Create(Options), TimeProvider.System);
        var session = service.Issue(new Player { DisplayName = "x" }, Guid.NewGuid());
        var otherKey = new JwtOptions { SigningKey = "a-completely-different-signing-key-0987654321" };

        Assert.ThrowsAny<Exception>(() =>
            new JwtSecurityTokenHandler().ValidateToken(session.Token, otherKey.ToValidationParameters(), out _));
    }

    [Fact]
    public void Short_signing_key_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => new JwtOptions { SigningKey = "too-short" }.GetKey());
    }
}

public class PendingLoginStoreTests
{
    [Fact]
    public void Login_can_be_found_until_it_expires()
    {
        var store = new PendingLoginStore(new MemoryCache(new MemoryCacheOptions()));
        var now = DateTimeOffset.UtcNow;
        var login = store.Add("dev-1", now, TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(5));

        Assert.Same(login, store.Get(login.LoginId, now.AddMinutes(29)));
        Assert.Null(store.Get(login.LoginId, now.AddMinutes(31)));
        Assert.Null(store.Get("not-a-real-id", now));
    }

    [Fact]
    public void Login_ids_are_unique_and_unguessable_length()
    {
        var store = new PendingLoginStore(new MemoryCache(new MemoryCacheOptions()));
        var a = store.Add("d", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1));
        var b = store.Add("d", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1));

        Assert.NotEqual(a.LoginId, b.LoginId);
        Assert.Equal(48, a.LoginId.Length);
    }
}
