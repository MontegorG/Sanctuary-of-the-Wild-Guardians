using Microsoft.EntityFrameworkCore;
using Sanctuary.Domain.Players;

namespace Sanctuary.Data;

public class SanctuaryDbContext(DbContextOptions<SanctuaryDbContext> options) : DbContext(options)
{
    public DbSet<Player> Players => Set<Player>();

    public DbSet<TwitchAccount> TwitchAccounts => Set<TwitchAccount>();

    public DbSet<PlayerSession> PlayerSessions => Set<PlayerSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Player>(e =>
        {
            e.ToTable("Players");
            e.HasKey(p => p.Id);
            e.Property(p => p.DisplayName).HasMaxLength(64).IsRequired();
            e.HasOne(p => p.TwitchAccount)
                .WithOne(t => t.Player)
                .HasForeignKey<TwitchAccount>(t => t.PlayerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TwitchAccount>(e =>
        {
            e.ToTable("TwitchAccounts");
            e.HasKey(t => t.Id);
            e.Property(t => t.TwitchUserId).HasMaxLength(32).IsRequired();
            e.Property(t => t.Login).HasMaxLength(64).IsRequired();
            e.Property(t => t.DisplayName).HasMaxLength(64).IsRequired();
            e.HasIndex(t => t.TwitchUserId).IsUnique();
            e.HasIndex(t => t.PlayerId).IsUnique();
        });

        modelBuilder.Entity<PlayerSession>(e =>
        {
            e.ToTable("PlayerSessions");
            e.HasKey(s => s.Id);
            // Concurrency token: two refreshes racing with the same token can't both win.
            e.Property(s => s.TokenHash).HasMaxLength(64).IsRequired().IsConcurrencyToken();
            e.Property(s => s.PreviousTokenHash).HasMaxLength(64);
            e.HasIndex(s => s.TokenHash).IsUnique();
            e.HasIndex(s => s.PreviousTokenHash);
            e.HasIndex(s => s.PlayerId);
            e.HasOne(s => s.Player).WithMany().HasForeignKey(s => s.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
