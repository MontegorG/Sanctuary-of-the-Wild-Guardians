using Microsoft.EntityFrameworkCore;
using Sanctuary.Api.Twitch;
using Sanctuary.Data;
using Sanctuary.Domain.Players;

namespace Sanctuary.Api.Players;

public sealed class PlayerService(SanctuaryDbContext db, TimeProvider clock)
{
    /// <summary>
    /// Finds the player linked to this Twitch user, or creates one on first sign-in.
    /// Twitch login and display name are refreshed every time, since users can rename.
    /// </summary>
    public async Task<Player> SignInWithTwitchAsync(TwitchIdentity identity, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var player = await FindByTwitchIdAsync(identity.UserId, ct);

        if (player is null)
        {
            player = new Player
            {
                DisplayName = Truncate(identity.DisplayName),
                CreatedAt = now,
                LastLoginAt = now,
                TwitchAccount = new TwitchAccount
                {
                    TwitchUserId = identity.UserId,
                    Login = Truncate(identity.Login),
                    DisplayName = Truncate(identity.DisplayName),
                    LinkedAt = now,
                },
            };
            db.Players.Add(player);

            try
            {
                await db.SaveChangesAsync(ct);
                return player;
            }
            catch (DbUpdateException)
            {
                // Two sign-ins for the same new Twitch user raced; the unique index let one win. Use that one.
                db.ChangeTracker.Clear();
                player = await FindByTwitchIdAsync(identity.UserId, ct)
                         ?? throw new InvalidOperationException("Player creation failed.");
            }
        }

        player.LastLoginAt = now;
        player.TwitchAccount!.Login = Truncate(identity.Login);
        player.TwitchAccount.DisplayName = Truncate(identity.DisplayName);
        await db.SaveChangesAsync(ct);
        return player;
    }

    public Task<Player?> GetAsync(Guid playerId, CancellationToken ct) =>
        db.Players.Include(p => p.TwitchAccount).AsNoTracking().FirstOrDefaultAsync(p => p.Id == playerId, ct);

    private Task<Player?> FindByTwitchIdAsync(string twitchUserId, CancellationToken ct) =>
        db.Players.Include(p => p.TwitchAccount).FirstOrDefaultAsync(p => p.TwitchAccount!.TwitchUserId == twitchUserId, ct);

    private static string Truncate(string value) => value.Length <= 64 ? value : value[..64];
}
