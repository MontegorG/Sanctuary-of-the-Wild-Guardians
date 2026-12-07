using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Domain.Buildings;

/// <summary>One building in one player's sanctuary. Upgrades run in real time.</summary>
public sealed class PlayerBuilding
{
    public Guid PlayerId { get; set; }
    public string BuildingId { get; set; } = "";
    public int Level { get; private set; } = 1;
    public DateTimeOffset? UpgradeStartedAt { get; private set; }
    public DateTimeOffset? UpgradeCompletesAt { get; private set; }

    public bool IsUpgrading => UpgradeCompletesAt is not null;

    public static PlayerBuilding Create(Guid playerId, string buildingId) =>
        new() { PlayerId = playerId, BuildingId = buildingId };

    /// <summary>Finishes the upgrade if its timer has run out. Returns true if the level went up.</summary>
    public bool Settle(DateTimeOffset now)
    {
        if (UpgradeCompletesAt is not { } done || now < done) return false;
        Level++;
        UpgradeStartedAt = null;
        UpgradeCompletesAt = null;
        return true;
    }

    /// <summary>
    /// Pays for and starts the next level. <paramref name="headquartersLevel"/> is the HQ's
    /// finished level (an HQ upgrade in progress doesn't count yet).
    /// </summary>
    public void StartUpgrade(BuildingDef def, int headquartersLevel, Wallet wallet, DateTimeOffset now)
    {
        if (def.Id != BuildingId) throw new ArgumentException("Definition doesn't match this building.", nameof(def));
        Settle(now);

        if (IsUpgrading) throw new GameRuleException("already_upgrading", $"{def.Name} is already being upgraded.");
        if (Level >= def.MaxLevel) throw new GameRuleException("max_level", $"{def.Name} is already at its highest level.");

        var next = def.Level(Level + 1);
        if (headquartersLevel < next.RequiresHeadquarters)
        {
            throw new GameRuleException("requires_headquarters",
                $"{def.Name} level {next.Level} needs Headquarters level {next.RequiresHeadquarters}.");
        }

        wallet.Spend(next.Cost);
        var timer = GameTimer.Start(now, TimeSpan.FromSeconds(next.DurationSeconds));
        UpgradeStartedAt = timer.StartedAt;
        UpgradeCompletesAt = timer.CompletesAt;
        Settle(now); // zero-length upgrades finish at once
    }
}
