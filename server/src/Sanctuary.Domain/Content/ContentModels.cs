namespace Sanctuary.Domain.Content;

public enum ResourceType
{
    Supplies,
    Food,
    Medicine,
    Coins,
    GearParts,
}

public enum Rarity
{
    Common,
    Uncommon,
    Rare,
    Epic,
}

public enum GearSlot
{
    Head,
    Body,
    Hands,
    Feet,
    Tool,
}

public enum MissionType
{
    /// <summary>Bring new animals back to the sanctuary.</summary>
    Rescue,
    /// <summary>Care for the animals already there.</summary>
    Tend,
    /// <summary>Collect materials for the sanctuary.</summary>
    Gather,
    /// <summary>Drive off invaders threatening the sanctuary.</summary>
    Defend,
}

/// <summary>What a building level does. Values are totals at that level, not increments.</summary>
public sealed class BuildingEffects
{
    public int MissionSlots { get; init; }
    public int ClinicCapacity { get; init; }
    /// <summary>Percent faster animal recovery (20 = recovery takes 20% less time).</summary>
    public int RehabSpeedPercent { get; init; }
    /// <summary>Storage cap for every capped resource.</summary>
    public int StorageCap { get; init; }
}

public sealed class BuildingLevelDef
{
    public int Level { get; init; }
    /// <summary>Cost to upgrade INTO this level. Level 1 is free (every player starts with it).</summary>
    public Dictionary<ResourceType, int> Cost { get; init; } = [];
    /// <summary>Real-time duration of the upgrade into this level.</summary>
    public int DurationSeconds { get; init; }
    /// <summary>Headquarters level needed before upgrading into this level.</summary>
    public int RequiresHeadquarters { get; init; }
    public BuildingEffects Effects { get; init; } = new();
}

public sealed class BuildingDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public List<BuildingLevelDef> Levels { get; init; } = [];

    public int MaxLevel => Levels.Count;

    public BuildingLevelDef Level(int level) => Levels[level - 1];
}

public sealed class SpeciesDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public Rarity Rarity { get; init; }
    /// <summary>Base recovery time before clinic speed bonuses.</summary>
    public int RehabMinutes { get; init; }
    /// <summary>Paid when the animal is admitted to the clinic.</summary>
    public Dictionary<ResourceType, int> CareCost { get; init; } = [];
    /// <summary>Given every time a healed animal is released (including one leaving the Companion Grove).</summary>
    public Dictionary<ResourceType, int> ReleaseReward { get; init; } = [];
    /// <summary>Names given to rescued animals of this species (one picked at random).</summary>
    public List<string> Names { get; init; } = [];
}

public sealed class WeightedDrop
{
    /// <summary>Species id (animal drops) or gear id (gear drops).</summary>
    public string Id { get; init; } = "";
    public int Weight { get; init; } = 1;
}

public sealed class DropTable
{
    /// <summary>Percent chance (0-100) that this table drops anything at all.</summary>
    public int ChancePercent { get; init; } = 100;
    public List<WeightedDrop> Entries { get; init; } = [];
}

/// <summary>An amount rolled uniformly between Min and Max (inclusive).</summary>
public sealed class RewardRange
{
    public int Min { get; init; }
    public int Max { get; init; }
}

/// <summary>What the sanctuary's owner gets: materials, and sometimes animals.</summary>
public sealed class OwnerRewards
{
    public Dictionary<ResourceType, RewardRange> Resources { get; init; } = [];
    public DropTable? Animals { get; init; }
    /// <summary>How many animal rolls (each rolls the table's chance separately).</summary>
    public int AnimalRolls { get; init; } = 1;
}

/// <summary>What each player who runs the mission gets: character materials, coins, gear.</summary>
public sealed class RunnerRewards
{
    public Dictionary<ResourceType, RewardRange> Resources { get; init; } = [];
    public DropTable? Gear { get; init; }
}

public sealed class MissionDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public MissionType Type { get; init; }
    public int DurationSeconds { get; init; }
    /// <summary>Combined power of the runners for full rewards. Below it, rewards shrink (see rules).</summary>
    public int RecommendedPower { get; init; }
    /// <summary>The owner's Headquarters level needed for this mission to be offered.</summary>
    public int RequiresHeadquarters { get; init; } = 1;
    public OwnerRewards OwnerRewards { get; init; } = new();
    public RunnerRewards RunnerRewards { get; init; } = new();
}

public sealed class DailySoloRules
{
    /// <summary>Daily Solo Missions offered to each player per day.</summary>
    public int MissionsPerDay { get; init; } = 3;
    /// <summary>Local hour (0-23) in <see cref="ResetTimeZone"/> when the daily missions refresh.</summary>
    public int ResetHour { get; init; } = 4;
    /// <summary>IANA time zone id for the reset (daylight saving is followed).</summary>
    public string ResetTimeZone { get; init; } = "America/New_York";
}

public sealed class GearDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public GearSlot Slot { get; init; }
    public Rarity Rarity { get; init; }
    public int BasePower { get; init; }
    public int PowerPerLevel { get; init; }
    public int MaxLevel { get; init; } = 10;

    public int PowerAt(int level) => BasePower + PowerPerLevel * (level - 1);
}

public sealed class GearUpgradeRules
{
    /// <summary>Cost to go from level L to L+1 = base cost * L * rarity multiplier.</summary>
    public Dictionary<ResourceType, int> BaseCost { get; init; } = [];
    public Dictionary<Rarity, int> RarityMultiplier { get; init; } = [];
}

public sealed class MissionRewardRules
{
    /// <summary>Under recommended power, rewards scale down linearly to this floor (percent).</summary>
    public int MinRewardPercent { get; init; } = 50;
    /// <summary>Owner resource rewards grow by this percent for each Headquarters level above 1.</summary>
    public int OwnerBonusPercentPerHqLevel { get; init; } = 25;
}

public sealed class StarterKit
{
    public Dictionary<ResourceType, int> Resources { get; init; } = [];
    public List<string> Gear { get; init; } = [];
}

public sealed class GameRules
{
    /// <summary>How many healed animals a player may keep (cosmetic Companion Grove).</summary>
    public int CompanionSlots { get; init; } = 2;
    /// <summary>Resources limited by the Storehouse cap. Others (e.g. coins) are uncapped.</summary>
    public List<ResourceType> CappedResources { get; init; } = [];
    public GearUpgradeRules GearUpgrades { get; init; } = new();
    public MissionRewardRules MissionRewards { get; init; } = new();
    public DailySoloRules DailySolo { get; init; } = new();
    public StarterKit Starter { get; init; } = new();
}
