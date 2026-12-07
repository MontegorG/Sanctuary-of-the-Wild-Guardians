using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Sanctuary.Api.Auth;
using Sanctuary.Api.Twitch;

namespace Sanctuary.Tests.Integration;

[Trait("Category", "Integration")]
public class AuthFlowTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<StartLoginResponse> StartAsync()
    {
        var response = await _client.PostAsync("/auth/twitch/device", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StartLoginResponse>())!;
    }

    private async Task<(HttpStatusCode Status, PollLoginResponse Body)> PollAsync(string loginId)
    {
        var response = await _client.PostAsJsonAsync("/auth/twitch/device/poll", new PollLoginRequest(loginId));
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<PollLoginResponse>())!);
    }

    [Fact]
    public async Task Health_reports_database_ok()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Full_sign_in_creates_player_and_session_works_for_me()
    {
        factory.Twitch.Next = (2, new TwitchIdentity("2001", "fernwarden", "FernWarden"), TokenPollStatus.Success);

        var start = await StartAsync();
        Assert.False(string.IsNullOrEmpty(start.LoginId));
        Assert.StartsWith("https://www.twitch.tv/activate", start.VerificationUri);

        Assert.Equal("pending", (await PollAsync(start.LoginId)).Body.Status);
        Assert.Equal("pending", (await PollAsync(start.LoginId)).Body.Status);
        var (status, done) = await PollAsync(start.LoginId);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("complete", done.Status);
        Assert.Equal("FernWarden", done.Player!.DisplayName);
        Assert.Equal("fernwarden", done.Player.TwitchLogin);
        Assert.False(string.IsNullOrEmpty(done.SessionToken));

        // The Twitch token was only used to identify the player, then revoked.
        Assert.Contains(factory.Twitch.Revoked, t => t.StartsWith("token-for-"));

        var me = new HttpRequestMessage(HttpMethod.Get, "/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", done.SessionToken);
        var meResponse = await _client.SendAsync(me);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var player = await meResponse.Content.ReadFromJsonAsync<PlayerDto>();
        Assert.Equal(done.Player.Id, player!.Id);

        // A finished login can't be reused.
        Assert.Equal(HttpStatusCode.Gone, (await PollAsync(start.LoginId)).Status);
    }

    [Fact]
    public async Task Same_twitch_user_signing_in_twice_gets_the_same_player()
    {
        factory.Twitch.Next = (0, new TwitchIdentity("3001", "mossguard", "MossGuard"), TokenPollStatus.Success);
        var first = (await PollAsync((await StartAsync()).LoginId)).Body;

        factory.Twitch.Next = (0, new TwitchIdentity("3001", "mossguard_renamed", "MossGuardRenamed"), TokenPollStatus.Success);
        var second = (await PollAsync((await StartAsync()).LoginId)).Body;

        Assert.Equal(first.Player!.Id, second.Player!.Id);
        Assert.Equal("mossguard_renamed", second.Player.TwitchLogin);

        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.TwitchAccounts.CountAsync(t => t.TwitchUserId == "3001"));
    }

    [Fact]
    public async Task Token_from_another_app_is_refused()
    {
        factory.Twitch.Next = (0, null, TokenPollStatus.Success); // GetIdentity returns null = wrong client id / invalid

        var (status, body) = await PollAsync((await StartAsync()).LoginId);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("failed", body.Status);
    }

    [Fact]
    public async Task Expired_device_code_reports_expired()
    {
        factory.Twitch.Next = (0, null, TokenPollStatus.Expired);

        var (status, body) = await PollAsync((await StartAsync()).LoginId);

        Assert.Equal(HttpStatusCode.Gone, status);
        Assert.Equal("expired", body.Status);
    }

    [Fact]
    public async Task Unknown_login_id_reports_expired()
    {
        var (status, _) = await PollAsync("does-not-exist");
        Assert.Equal(HttpStatusCode.Gone, status);
    }

    [Fact]
    public async Task Me_requires_a_session()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/me")).StatusCode);

        var forged = new HttpRequestMessage(HttpMethod.Get, "/me");
        forged.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not.a.real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(forged)).StatusCode);
    }
}
