using Microsoft.EntityFrameworkCore;
using Sanctuary.Domain.Players;

namespace Sanctuary.Data;

public class SanctuaryDbContext(DbContextOptions<SanctuaryDbContext> options) : DbContext(options)
{
    public DbSet<Player> Players => Set<Player>();

    public DbSet<TwitchAccount> TwitchAccounts => Set<TwitchAccount>();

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
    }
}
