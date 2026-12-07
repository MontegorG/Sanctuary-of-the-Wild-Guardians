using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sanctuary.Api.Auth;
using Sanctuary.Api.Players;
using Sanctuary.Api.Twitch;
using Sanctuary.Data;

var builder = WebApplication.CreateBuilder(args);

// ---------- Configuration ----------
// Local development convenience: if no signing key is configured (user secrets), use a random one
// for this run. Sessions then end when the server restarts, which is fine locally.
// Any other environment must configure Jwt:SigningKey explicitly.
if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["Jwt:SigningKey"]))
{
    builder.Configuration["Jwt:SigningKey"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
    Console.WriteLine("warn: Jwt:SigningKey not set; using a temporary development key. Sessions reset when the server restarts.");
}

builder.Services.AddOptions<TwitchOptions>()
    .Bind(builder.Configuration.GetSection(TwitchOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.ClientId), "Twitch:ClientId is required.")
    .ValidateOnStart();

builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.Section))
    .Validate(o => System.Text.Encoding.UTF8.GetByteCount(o.SigningKey ?? "") >= 32,
        "Jwt:SigningKey must be set (at least 32 bytes). See server/README.md.")
    .ValidateOnStart();

// ---------- Infrastructure ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddDbContext<SanctuaryDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Sanctuary"),
        sql => sql.EnableRetryOnFailure()));
builder.Services.AddHttpClient<ITwitchAuthClient, TwitchAuthClient>(c => c.Timeout = TimeSpan.FromSeconds(15));

// ---------- Game services ----------
builder.Services.AddSingleton<PendingLoginStore>();
builder.Services.AddSingleton<SessionTokenService>();
builder.Services.AddScoped<PlayerService>();

// ---------- Auth ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = jwt.Value.ToValidationParameters();
    });
builder.Services.AddAuthorization();

// Sign-in endpoints are public, so cap how fast one address can call them.
var authPermitsPerMinute = builder.Configuration.GetValue("RateLimits:AuthPerMinute", 60);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// The WebGL build (Phase 3) will call the API from a browser, so allow configured origins only.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<SanctuaryDbContext>().Database.Migrate();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (SanctuaryDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ok", database = "ok" })
        : Results.Json(new { status = "degraded", database = "unreachable" }, statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapAuthEndpoints();

app.MapGet("/me", async (System.Security.Claims.ClaimsPrincipal user, PlayerService players, CancellationToken ct) =>
{
    var id = user.GetPlayerId();
    var player = id is null ? null : await players.GetAsync(id.Value, ct);
    return player is null
        ? Results.Unauthorized()
        : Results.Ok(new PlayerDto(player.Id, player.DisplayName, player.TwitchAccount?.Login, player.CreatedAt));
}).RequireAuthorization();

app.Run();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
