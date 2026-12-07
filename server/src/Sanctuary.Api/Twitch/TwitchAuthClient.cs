using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Sanctuary.Api.Twitch;

/// <summary>
/// Twitch device code flow + token validation.
/// Docs: https://dev.twitch.tv/docs/authentication/getting-tokens-oauth/#device-code-grant-flow
///       https://dev.twitch.tv/docs/authentication/validate-tokens/
/// </summary>
public sealed class TwitchAuthClient(HttpClient http, IOptions<TwitchOptions> options, ILogger<TwitchAuthClient> logger)
    : ITwitchAuthClient
{
    private const string DeviceGrantType = "urn:ietf:params:oauth:grant-type:device_code";
    private readonly TwitchOptions _options = options.Value;

    public async Task<DeviceAuthorization> StartDeviceAuthorizationAsync(CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = _options.ClientId,
            ["scopes"] = _options.PlayerScopes,
        });

        using var response = await http.PostAsync(Url(_options.AuthBaseUrl, "device"), content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Twitch device authorization failed: {Status} {Message}", (int)response.StatusCode, ReadMessage(body));
            throw new TwitchApiException($"Twitch device authorization failed ({(int)response.StatusCode}).");
        }

        var dto = JsonSerializer.Deserialize<DeviceResponse>(body)
                  ?? throw new TwitchApiException("Empty device authorization response from Twitch.");

        return new DeviceAuthorization(dto.DeviceCode, dto.UserCode, dto.VerificationUri, dto.ExpiresIn, Math.Max(1, dto.Interval));
    }

    public async Task<TokenPollResult> PollDeviceTokenAsync(string deviceCode, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = _options.ClientId,
            ["scopes"] = _options.PlayerScopes,
            ["device_code"] = deviceCode,
            ["grant_type"] = DeviceGrantType,
        };
        if (!string.IsNullOrWhiteSpace(_options.ClientSecret))
        {
            form["client_secret"] = _options.ClientSecret;
        }

        using var content = new FormUrlEncodedContent(form);
        using var response = await http.PostAsync(Url(_options.AuthBaseUrl, "token"), content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (response.IsSuccessStatusCode)
        {
            var token = JsonSerializer.Deserialize<TokenResponse>(body);
            return string.IsNullOrEmpty(token?.AccessToken)
                ? new TokenPollResult(TokenPollStatus.Failed, Error: "Twitch returned no access token.")
                : new TokenPollResult(TokenPollStatus.Success, token.AccessToken);
        }

        var message = ReadMessage(body);
        return message switch
        {
            "authorization_pending" => new TokenPollResult(TokenPollStatus.Pending),
            "slow_down" => new TokenPollResult(TokenPollStatus.SlowDown),
            "invalid device code" or "expired_token" or "access_denied" => new TokenPollResult(TokenPollStatus.Expired, Error: message),
            _ => LogAndFail(response.StatusCode, message),
        };
    }

    public async Task<TwitchIdentity?> GetIdentityAsync(string accessToken, CancellationToken ct)
    {
        using var validateRequest = new HttpRequestMessage(HttpMethod.Get, Url(_options.AuthBaseUrl, "validate"));
        validateRequest.Headers.Authorization = new AuthenticationHeaderValue("OAuth", accessToken);
        using var validateResponse = await http.SendAsync(validateRequest, ct);
        if (validateResponse.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }
        if (!validateResponse.IsSuccessStatusCode)
        {
            throw new TwitchApiException($"Twitch token validation failed ({(int)validateResponse.StatusCode}).");
        }

        var validated = JsonSerializer.Deserialize<ValidateResponse>(await validateResponse.Content.ReadAsStringAsync(ct));
        if (validated is null || string.IsNullOrEmpty(validated.UserId) || string.IsNullOrEmpty(validated.Login))
        {
            return null; // app access token or malformed response: not a player
        }
        if (!string.Equals(validated.ClientId, _options.ClientId, StringComparison.Ordinal))
        {
            logger.LogWarning("Rejected a Twitch token issued to a different client id.");
            return null;
        }

        var displayName = await TryGetDisplayNameAsync(accessToken, validated.UserId, ct) ?? validated.Login;
        return new TwitchIdentity(validated.UserId, validated.Login, displayName);
    }

    public async Task RevokeAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _options.ClientId,
                ["token"] = accessToken,
            });
            using var _ = await http.PostAsync(Url(_options.AuthBaseUrl, "revoke"), content, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation(ex, "Twitch token revoke failed (ignored).");
        }
    }

    private async Task<string?> TryGetDisplayNameAsync(string accessToken, string userId, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Url(_options.HelixBaseUrl, $"users?id={Uri.EscapeDataString(userId)}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("Client-Id", _options.ClientId);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var users = JsonSerializer.Deserialize<HelixUsersResponse>(await response.Content.ReadAsStringAsync(ct));
            var name = users?.Data?.FirstOrDefault()?.DisplayName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogInformation(ex, "Could not read Twitch display name; falling back to login.");
            return null;
        }
    }

    private TokenPollResult LogAndFail(HttpStatusCode status, string? message)
    {
        logger.LogWarning("Twitch token poll failed: {Status} {Message}", (int)status, message);
        return new TokenPollResult(TokenPollStatus.Failed, Error: message);
    }

    private static Uri Url(string baseUrl, string path) => new(new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"), path);

    /// <summary>Twitch errors look like {"status":400,"message":"..."}; standard OAuth uses {"error":"..."}.</summary>
    internal static string? ReadMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) return m.GetString();
            if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) return e.GetString();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class DeviceResponse
    {
        [JsonPropertyName("device_code")] public string DeviceCode { get; set; } = "";
        [JsonPropertyName("user_code")] public string UserCode { get; set; } = "";
        [JsonPropertyName("verification_uri")] public string VerificationUri { get; set; } = "";
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("interval")] public int Interval { get; set; }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
    }

    private sealed class ValidateResponse
    {
        [JsonPropertyName("client_id")] public string? ClientId { get; set; }
        [JsonPropertyName("login")] public string? Login { get; set; }
        [JsonPropertyName("user_id")] public string? UserId { get; set; }
    }

    private sealed class HelixUsersResponse
    {
        [JsonPropertyName("data")] public List<HelixUser>? Data { get; set; }
    }

    private sealed class HelixUser
    {
        [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    }
}

public sealed class TwitchApiException(string message) : Exception(message);
