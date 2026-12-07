using Sanctuary.Domain.Content;

namespace Sanctuary.Domain.Missions;

public sealed record OwnerRoll(Dictionary<ResourceType, int> Resources, List<string> SpeciesIds);

public sealed record RunnerRoll(Dictionary<ResourceType, int> Resources, string? GearId);

/// <summary>
/// Reward maths. Rolls are random within each mission's ranges, so results vary but stay
/// predictable: the ranges are shown to players, the owner's share rises with Headquarters
/// level, and an under-powered team gets a proportionally smaller share (never below the floor).
/// </summary>
public static class MissionRewards
{
    /// <summary>1.0 at or above recommended power, scaling down linearly to the floor.</summary>
    public static double PowerFactor(int teamPower, int recommendedPower, MissionRewardRules rules)
    {
        if (recommendedPower <= 0) return 1.0;
        var floor = rules.MinRewardPercent / 100.0;
        return Math.Clamp((double)teamPower / recommendedPower, floor, 1.0);
    }

    /// <summary>Owner resource multiplier from Headquarters level (1.0 at HQ 1).</summary>
    public static double HeadquartersFactor(int headquartersLevel, MissionRewardRules rules) =>
        1.0 + rules.OwnerBonusPercentPerHqLevel / 100.0 * Math.Max(0, headquartersLevel - 1);

    public static OwnerRoll RollOwner(MissionDef def, int headquartersLevel, double powerFactor, MissionRewardRules rules, Random random)
    {
        var scale = powerFactor * HeadquartersFactor(headquartersLevel, rules);
        var resources = RollResources(def.OwnerRewards.Resources, scale, random);

        var species = new List<string>();
        if (def.OwnerRewards.Animals is { } table)
        {
            for (var i = 0; i < def.OwnerRewards.AnimalRolls; i++)
            {
                if (Pick(table, powerFactor, random) is { } id) species.Add(id);
            }
        }
        return new OwnerRoll(resources, species);
    }

    public static RunnerRoll RollRunner(MissionDef def, double powerFactor, Random random) =>
        new(RollResources(def.RunnerRewards.Resources, powerFactor, random),
            def.RunnerRewards.Gear is { } table ? Pick(table, powerFactor, random) : null);

    /// <summary>Deterministic random source for one recipient of one run.</summary>
    public static Random RandomFor(MissionRun run, Guid recipientId, bool ownerShare)
    {
        // Stable across restarts (HashCode.Combine is randomized per process, so not used here).
        var bytes = recipientId.ToByteArray();
        var hash = run.Seed;
        for (var i = 0; i < bytes.Length; i += 4) hash = unchecked(hash * 31 + BitConverter.ToInt32(bytes, i));
        hash = unchecked(hash * 31 + (ownerShare ? 1 : 2));
        return new Random(hash);
    }

    private static Dictionary<ResourceType, int> RollResources(
        Dictionary<ResourceType, RewardRange> ranges, double scale, Random random)
    {
        var result = new Dictionary<ResourceType, int>();
        foreach (var (type, range) in ranges.OrderBy(r => r.Key)) // fixed order keeps rolls deterministic
        {
            var rolled = random.Next(range.Min, range.Max + 1);
            var amount = (int)Math.Round(rolled * scale, MidpointRounding.AwayFromZero);
            if (amount > 0) result[type] = amount;
        }
        return result;
    }

    /// <summary>Rolls the table's chance (reduced by low power), then picks an entry by weight.</summary>
    private static string? Pick(DropTable table, double powerFactor, Random random)
    {
        var roll = random.Next(100);
        if (table.Entries.Count == 0 || roll >= table.ChancePercent * powerFactor) return null;
        var total = table.Entries.Sum(e => e.Weight);
        var pick = random.Next(total);
        foreach (var entry in table.Entries)
        {
            if (pick < entry.Weight) return entry.Id;
            pick -= entry.Weight;
        }
        return table.Entries[^1].Id;
    }
}
