using Microsoft.EntityFrameworkCore;
using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Buildings;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;
using Sanctuary.Domain.Missions;
using Sanctuary.Domain.Players;

namespace Sanctuary.Data;

public class SanctuaryDbContext(DbContextOptions<SanctuaryDbContext> options) : DbContext(options)
{
    public DbSet<Player> Players => Set<Player>();

    public DbSet<TwitchAccount> TwitchAccounts => Set<TwitchAccount>();

    public DbSet<PlayerSession> PlayerSessions => Set<PlayerSession>();

    public DbSet<Wallet> Wallets => Set<Wallet>();

    public DbSet<PlayerBuilding> PlayerBuildings => Set<PlayerBuilding>();

    public DbSet<Animal> Animals => Set<Animal>();

    public DbSet<GearItem> GearItems => Set<GearItem>();

    public DbSet<MissionRun> MissionRuns => Set<MissionRun>();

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

        modelBuilder.Entity<Wallet>(e =>
        {
            e.ToTable("Wallets");
            e.HasKey(w => w.PlayerId);
            // Every sanctuary action rewrites the wallet row, so this row version serializes
            // a player's actions: two racing requests can't both spend or both fill the last slot.
            e.Property(w => w.RowVersion).IsRowVersion();
            e.HasOne<Player>().WithOne().HasForeignKey<Wallet>(w => w.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerBuilding>(e =>
        {
            e.ToTable("PlayerBuildings");
            e.HasKey(b => new { b.PlayerId, b.BuildingId });
            e.Property(b => b.BuildingId).HasMaxLength(64);
            e.Ignore(b => b.IsUpgrading);
            e.HasOne<Player>().WithMany().HasForeignKey(b => b.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Animal>(e =>
        {
            e.ToTable("Animals");
            e.HasKey(a => a.Id);
            e.Property(a => a.SpeciesId).HasMaxLength(64).IsRequired();
            e.Property(a => a.Name).HasMaxLength(64).IsRequired();
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(a => new { a.OwnerPlayerId, a.Status });
            e.HasOne<Player>().WithMany().HasForeignKey(a => a.OwnerPlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MissionRun>(e =>
        {
            e.ToTable("MissionRuns");
            e.HasKey(r => r.Id);
            e.Property(r => r.MissionId).HasMaxLength(64).IsRequired();
            e.Property(r => r.Source).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(r => new { r.OwnerPlayerId, r.DayKey });
            e.HasIndex(r => new { r.OwnerPlayerId, r.OwnerClaimedAt });
            e.HasMany(r => r.Runners).WithOne().HasForeignKey(x => x.MissionRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Player>().WithMany().HasForeignKey(r => r.OwnerPlayerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MissionRunner>(e =>
        {
            e.ToTable("MissionRunners");
            e.HasKey(x => new { x.MissionRunId, x.PlayerId });
            e.HasIndex(x => new { x.PlayerId, x.ClaimedAt });
            // No FK to Players here: SQL Server rejects a second cascade path to the same table.
        });

        modelBuilder.Entity<GearItem>(e =>
        {
            e.ToTable("GearItems");
            e.HasKey(g => g.Id);
            e.Property(g => g.GearId).HasMaxLength(64).IsRequired();
            e.HasIndex(g => g.PlayerId);
            e.HasOne<Player>().WithMany().HasForeignKey(g => g.PlayerId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
