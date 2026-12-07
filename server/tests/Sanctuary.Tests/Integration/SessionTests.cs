using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Sanctuary.Api.Auth;
using Sanctuary.Api.Twitch;

namespace Sanctuary.Tests.Integration;

internal static class SignIn
{
    public static async Task<PollLoginResponse> AsAsync(HttpClient client, ApiFactory factory, string twitchUserId, bool rememberDevice)
    {
        factory.Twitch.Next = (0, new TwitchIdentity(twitchUserId, "user" + twitchUserId, "User" + twitchUserId), TokenPollStatus.Success);
        var start = await client.PostAsJsonAsync("/auth/twitch/device", new StartLoginRequest(rememberDevice));
        start.EnsureSuccessStatusCode();
        var loginId = (await start.Content.ReadFromJsonAsync<StartLoginResponse>())!.LoginId;
        var poll = await client.PostAsJsonAsync("/auth/twitch/device/poll", new PollLoginRequest(loginId));
        poll.EnsureSuccessStatusCode();
        return (await poll.Content.ReadFromJsonAsync<PollLoginResponse>())!;
    }

    public static async Task<(HttpStatusCode Status, PollLoginResponse? Body)> RefreshAsync(HttpClient client, string refreshToken)
    {
        var response = await client.PostAsJsonAsync("/auth/refresh", new RefreshRequest(refreshToken));
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<PollLoginResponse>());
    }
}

[Trait("Category", "Integration")]
public class SessionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Remember_device_gives_a_30_day_session()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5001", rememberDevice: true);

        Assert.True(signedIn.RememberDevice);
        Assert.False(string.IsNullOrEmpty(signedIn.RefreshToken));
        Assert.Equal(factory.Clock.GetUtcNow().AddDays(30), signedIn.RefreshExpiresAt);
        Assert.Equal(factory.Clock.GetUtcNow().AddMinutes(60), signedIn.ExpiresAt);
    }

    [Fact]
    public async Task Without_remember_device_the_session_is_short()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5002", rememberDevice: false);

        Assert.False(signedIn.RememberDevice);
        Assert.Equal(factory.Clock.GetUtcNow().AddHours(12), signedIn.RefreshExpiresAt);
    }

    [Fact]
    public async Task Start_without_a_body_defaults_to_not_remembering()
    {
        factory.Twitch.Next = (0, new TwitchIdentity("5003", "u", "U"), TokenPollStatus.Success);
        var start = await _client.PostAsync("/auth/twitch/device", null);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_the_new_session_works()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5004", rememberDevice: true);

        var (status, refreshed) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.NotEqual(signedIn.RefreshToken, refreshed!.RefreshToken);
        Assert.Equal(signedIn.Player!.Id, refreshed.Player!.Id);

        var me = new HttpRequestMessage(HttpMethod.Get, "/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.SessionToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(me)).StatusCode);
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_revokes_the_session()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5005", rememberDevice: true);
        var (_, refreshed) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);

        // Someone replays the first token (e.g. it was copied off the machine).
        var (replayStatus, _) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, replayStatus);

        // The legitimate device's newest token no longer works either; it must sign in again.
        var (status, _) = await SignIn.RefreshAsync(_client, refreshed!.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Logout_revokes_the_session()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5006", rememberDevice: true);

        var logout = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.SessionToken);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(logout)).StatusCode);

        var (status, _) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Garbage_refresh_token_is_rejected()
    {
        var (status, body) = await SignIn.RefreshAsync(_client, "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("expired", body!.Status);
    }

    [Fact]
    public async Task Only_a_hash_of_the_refresh_token_is_stored()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "5007", rememberDevice: true);

        await using var db = factory.CreateDbContext();
        Assert.False(await db.PlayerSessions.AnyAsync(s => s.TokenHash == signedIn.RefreshToken));
    }
}

/// <summary>Moves the clock, so it gets its own server and database.</summary>
[Trait("Category", "Integration")]
public class SessionExpiryTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Remembered_session_slides_with_play_and_expires_after_30_idle_days()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "6001", rememberDevice: true);

        // Playing every 20 days keeps the player signed in well past the first 30 days.
        factory.Clock.Advance(TimeSpan.FromDays(20));
        var (s1, r1) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, s1);
        factory.Clock.Advance(TimeSpan.FromDays(20));
        var (s2, r2) = await SignIn.RefreshAsync(_client, r1!.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, s2);
        Assert.Equal(factory.Clock.GetUtcNow().AddDays(30), r2!.RefreshExpiresAt);

        // 31 days without playing: sign in again.
        factory.Clock.Advance(TimeSpan.FromDays(31));
        var (s3, _) = await SignIn.RefreshAsync(_client, r2.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, s3);
    }

    [Fact]
    public async Task Short_session_does_not_slide()
    {
        var signedIn = await SignIn.AsAsync(_client, factory, "6002", rememberDevice: false);

        factory.Clock.Advance(TimeSpan.FromHours(6));
        var (s1, r1) = await SignIn.RefreshAsync(_client, signedIn.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, s1);
        Assert.Equal(signedIn.RefreshExpiresAt, r1!.RefreshExpiresAt);

        factory.Clock.Advance(TimeSpan.FromHours(7));
        var (s2, _) = await SignIn.RefreshAsync(_client, r1.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, s2);
    }
}
