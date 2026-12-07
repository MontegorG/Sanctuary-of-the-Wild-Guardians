using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sanctuary.Api.Twitch;
using Sanctuary.Tests.Fakes;

namespace Sanctuary.Tests.Unit;

public class TwitchAuthClientTests
{
    private const string ClientId = "our-client-id";

    private static (TwitchAuthClient Client, FakeHttpHandler Handler) Create(string? secret = null)
    {
        var handler = new FakeHttpHandler();
        var options = Options.Create(new TwitchOptions { ClientId = ClientId, ClientSecret = secret, PlayerScopes = "" });
        return (new TwitchAuthClient(new HttpClient(handler), options, NullLogger<TwitchAuthClient>.Instance), handler);
    }

    [Fact]
    public async Task StartDevice_parses_response_and_sends_client_id()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Post, "/oauth2/device", HttpStatusCode.OK,
            """{"device_code":"dev-123","user_code":"ABCDEFGH","verification_uri":"https://www.twitch.tv/activate?device-code=ABCDEFGH","expires_in":1800,"interval":5}""");

        var result = await client.StartDeviceAuthorizationAsync(CancellationToken.None);

        Assert.Equal("dev-123", result.DeviceCode);
        Assert.Equal("ABCDEFGH", result.UserCode);
        Assert.Equal(1800, result.ExpiresInSeconds);
        Assert.Equal(5, result.IntervalSeconds);
        Assert.Contains("client_id=our-client-id", handler.Requests.Single().Body);
    }

    [Fact]
    public async Task StartDevice_throws_when_twitch_errors()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Post, "/oauth2/device", HttpStatusCode.BadRequest, """{"status":400,"message":"invalid client"}""");

        await Assert.ThrowsAsync<TwitchApiException>(() => client.StartDeviceAuthorizationAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"status":400,"message":"authorization_pending"}""", TokenPollStatus.Pending)]
    [InlineData("""{"status":400,"message":"slow_down"}""", TokenPollStatus.SlowDown)]
    [InlineData("""{"status":400,"message":"invalid device code"}""", TokenPollStatus.Expired)]
    [InlineData("""{"error":"expired_token"}""", TokenPollStatus.Expired)]
    [InlineData("""{"status":400,"message":"something unexpected"}""", TokenPollStatus.Failed)]
    [InlineData("not json", TokenPollStatus.Failed)]
    public async Task Poll_maps_twitch_errors(string body, TokenPollStatus expected)
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Post, "/oauth2/token", HttpStatusCode.BadRequest, body);

        var result = await client.PollDeviceTokenAsync("dev-123", CancellationToken.None);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.AccessToken);
    }

    [Fact]
    public async Task Poll_returns_token_on_success_and_uses_device_grant()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Post, "/oauth2/token", HttpStatusCode.OK,
            """{"access_token":"tok","expires_in":14400,"refresh_token":"r","scope":[],"token_type":"bearer"}""");

        var result = await client.PollDeviceTokenAsync("dev-123", CancellationToken.None);

        Assert.Equal(TokenPollStatus.Success, result.Status);
        Assert.Equal("tok", result.AccessToken);
        var sent = handler.Requests.Single().Body;
        Assert.Contains("device_code=dev-123", sent);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", sent);
        Assert.DoesNotContain("client_secret", sent);
    }

    [Fact]
    public async Task Poll_sends_client_secret_only_when_configured()
    {
        var (client, handler) = Create(secret: "shh");
        handler.On(HttpMethod.Post, "/oauth2/token", HttpStatusCode.BadRequest, """{"status":400,"message":"authorization_pending"}""");

        await client.PollDeviceTokenAsync("dev-123", CancellationToken.None);

        Assert.Contains("client_secret=shh", handler.Requests.Single().Body);
    }

    [Fact]
    public async Task GetIdentity_returns_user_with_helix_display_name()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Get, "/oauth2/validate", HttpStatusCode.OK,
            $$"""{"client_id":"{{ClientId}}","login":"wildkeeper","scopes":[],"user_id":"141981764","expires_in":5000}""");
        handler.On(HttpMethod.Get, "/helix/users", HttpStatusCode.OK, """{"data":[{"id":"141981764","display_name":"WildKeeper"}]}""");

        var identity = await client.GetIdentityAsync("tok", CancellationToken.None);

        Assert.Equal(new TwitchIdentity("141981764", "wildkeeper", "WildKeeper"), identity);
        var validate = handler.Requests.First().Request;
        Assert.Equal("OAuth", validate.Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task GetIdentity_rejects_tokens_issued_to_another_app()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Get, "/oauth2/validate", HttpStatusCode.OK,
            """{"client_id":"someone-elses-app","login":"wildkeeper","scopes":[],"user_id":"141981764","expires_in":5000}""");

        Assert.Null(await client.GetIdentityAsync("tok", CancellationToken.None));
    }

    [Fact]
    public async Task GetIdentity_returns_null_for_invalid_token()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Get, "/oauth2/validate", HttpStatusCode.Unauthorized, """{"status":401,"message":"invalid access token"}""");

        Assert.Null(await client.GetIdentityAsync("tok", CancellationToken.None));
    }

    [Fact]
    public async Task GetIdentity_falls_back_to_login_when_helix_fails()
    {
        var (client, handler) = Create();
        handler.On(HttpMethod.Get, "/oauth2/validate", HttpStatusCode.OK,
            $$"""{"client_id":"{{ClientId}}","login":"wildkeeper","scopes":[],"user_id":"1","expires_in":5000}""");
        handler.On(HttpMethod.Get, "/helix/users", HttpStatusCode.InternalServerError, "{}");

        var identity = await client.GetIdentityAsync("tok", CancellationToken.None);

        Assert.Equal("wildkeeper", identity!.DisplayName);
    }
}
