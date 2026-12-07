using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sanctuary.Api.Twitch;
using Sanctuary.Data;

namespace Sanctuary.Tests.Integration;

/// <summary>
/// Runs the real API against a throwaway SQL Server LocalDB database, with Twitch replaced by a fake.
/// The database is created (via migrations) on startup and deleted when the tests finish.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string TestClientId = "test-client-id";

    private readonly string _databaseName = $"SanctuaryTest_{Guid.NewGuid():N}";

    public FakeTwitchAuthClient Twitch { get; } = new();

    /// <summary>Server clock. Tests that move it forward should use their own fixture instance.</summary>
    public Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={_databaseName};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Sanctuary"] = ConnectionString,
            ["Database:MigrateOnStartup"] = "true",
            ["Twitch:ClientId"] = TestClientId,
            ["Jwt:SigningKey"] = "integration-test-signing-key-long-enough-0123456789",
            ["RateLimits:AuthPerMinute"] = "10000",
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ITwitchAuthClient>();
            services.AddSingleton<ITwitchAuthClient>(Twitch);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public SanctuaryDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SanctuaryDbContext>().UseSqlServer(ConnectionString).Options);

    public override async ValueTask DisposeAsync()
    {
        await using (var db = CreateDbContext())
        {
            await db.Database.EnsureDeletedAsync();
        }
        await base.DisposeAsync();
    }
}

/// <summary>Scriptable stand-in for Twitch. Each device code maps to the identity that will "approve" it.</summary>
public sealed class FakeTwitchAuthClient : ITwitchAuthClient
{
    private int _counter;

    /// <summary>Device code -> remaining "pending" polls before success, and who signs in.</summary>
    private readonly Dictionary<string, (int PendingPolls, TwitchIdentity? Identity, TokenPollStatus Outcome)> _script = [];

    public List<string> Revoked { get; } = [];

    /// <summary>The next sign-in started will be approved by this Twitch user after N pending polls.</summary>
    public (int PendingPolls, TwitchIdentity? Identity, TokenPollStatus Outcome) Next { get; set; }
        = (0, new TwitchIdentity("1001", "wildkeeper", "WildKeeper"), TokenPollStatus.Success);

    public Task<DeviceAuthorization> StartDeviceAuthorizationAsync(CancellationToken ct)
    {
        var code = $"device-{Interlocked.Increment(ref _counter)}";
        lock (_script) _script[code] = Next;
        // Interval 0 so tests can poll immediately.
        return Task.FromResult(new DeviceAuthorization(code, "ABCD1234", "https://www.twitch.tv/activate?device-code=ABCD1234", 1800, 0));
    }

    public Task<TokenPollResult> PollDeviceTokenAsync(string deviceCode, CancellationToken ct)
    {
        lock (_script)
        {
            var entry = _script[deviceCode];
            if (entry.PendingPolls > 0)
            {
                _script[deviceCode] = entry with { PendingPolls = entry.PendingPolls - 1 };
                return Task.FromResult(new TokenPollResult(TokenPollStatus.Pending));
            }
            return Task.FromResult(entry.Outcome == TokenPollStatus.Success
                ? new TokenPollResult(TokenPollStatus.Success, AccessToken: "token-for-" + deviceCode)
                : new TokenPollResult(entry.Outcome));
        }
    }

    public Task<TwitchIdentity?> GetIdentityAsync(string accessToken, CancellationToken ct)
    {
        lock (_script)
        {
            var deviceCode = accessToken["token-for-".Length..];
            return Task.FromResult(_script[deviceCode].Identity);
        }
    }

    public Task RevokeAsync(string accessToken, CancellationToken ct)
    {
        lock (Revoked) Revoked.Add(accessToken);
        return Task.CompletedTask;
    }
}
