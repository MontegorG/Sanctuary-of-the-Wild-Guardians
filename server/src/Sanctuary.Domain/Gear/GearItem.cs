using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Domain.Gear;

/// <summary>One piece of gear a player owns. Players can own duplicates.</summary>
public sealed class GearItem
{
    public Guid Id { get; set; }
    public Guid PlayerId { get; set; }
    public string GearId { get; set; } = "";
    public int Level { get; private set; } = 1;
    public bool Equipped { get; internal set; }
    public DateTimeOffset AcquiredAt { get; set; }

    public static GearItem Create(Guid playerId, string gearId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        PlayerId = playerId,
        GearId = gearId,
        AcquiredAt = now,
    };

    /// <summary>Cost to go from the current level to the next: base cost x level x rarity multiplier.</summary>
    public static Dictionary<ResourceType, int> UpgradeCost(GearDef def, int currentLevel, GearUpgradeRules rules)
    {
        var multiplier = rules.RarityMultiplier.GetValueOrDefault(def.Rarity, 1);
        return rules.BaseCost.ToDictionary(c => c.Key, c => c.Value * currentLevel * multiplier);
    }

    public void Upgrade(GearDef def, GearUpgradeRules rules, Wallet wallet)
    {
        if (Level >= def.MaxLevel) throw new GameRuleException("max_level", $"{def.Name} is already at its highest level.");
        wallet.Spend(UpgradeCost(def, Level, rules));
        Level++;
    }
}
