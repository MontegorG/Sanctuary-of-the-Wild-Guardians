using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sanctuary.Domain.Content;

/// <summary>
/// All designer-editable game data: buildings, species, missions, gear and tuning rules.
/// Loaded from JSON files (server/content) and validated at startup, so a typo fails fast.
/// </summary>
public sealed class GameContent
{
    public const string Headquarters = "headquarters";
    public const string Clinic = "clinic";
    public const string Storehouse = "storehouse";

    public required IReadOnlyDictionary<string, BuildingDef> Buildings { get; init; }
    public required IReadOnlyDictionary<string, SpeciesDef> Species { get; init; }
    public required IReadOnlyDictionary<string, MissionDef> Missions { get; init; }
    public required IReadOnlyDictionary<string, GearDef> Gear { get; init; }
    public required GameRules Rules { get; init; }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Loads buildings.json, species.json, missions.json, gear.json and rules.json from a folder.</summary>
    public static GameContent LoadFromDirectory(string directory)
    {
        T Read<T>(string file)
        {
            var path = Path.Combine(directory, file);
            if (!File.Exists(path))
            {
                throw new ContentException($"Missing content file: {path}");
            }
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
                       ?? throw new ContentException($"{file} is empty.");
            }
            catch (JsonException ex)
            {
                throw new ContentException($"{file}: {ex.Message}");
            }
        }

        return Create(
            Read<List<BuildingDef>>("buildings.json"),
            Read<List<SpeciesDef>>("species.json"),
            Read<List<MissionDef>>("missions.json"),
            Read<List<GearDef>>("gear.json"),
            Read<GameRules>("rules.json"));
    }

    public static GameContent Create(
        IEnumerable<BuildingDef> buildings,
        IEnumerable<SpeciesDef> species,
        IEnumerable<MissionDef> missions,
        IEnumerable<GearDef> gear,
        GameRules rules)
    {
        var content = new GameContent
        {
            Buildings = ToDictionary(buildings, b => b.Id, "building"),
            Species = ToDictionary(species, s => s.Id, "species"),
            Missions = ToDictionary(missions, m => m.Id, "mission"),
            Gear = ToDictionary(gear, g => g.Id, "gear"),
            Rules = rules,
        };
        content.Validate();
        return content;
    }

    private void Validate()
    {
        var errors = new List<string>();

        if (!Buildings.ContainsKey(Headquarters)) errors.Add($"A building with id '{Headquarters}' is required.");
        if (Rules.CompanionSlots < 0) errors.Add("companionSlots can't be negative.");
        if (Rules.DailySolo.MissionsPerDay < 0) errors.Add("dailySolo.missionsPerDay can't be negative.");
        if (Rules.DailySolo.ResetHour is < 0 or > 23) errors.Add("dailySolo.resetHour must be 0-23.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(Rules.DailySolo.ResetTimeZone, out _))
        {
            errors.Add($"dailySolo.resetTimeZone '{Rules.DailySolo.ResetTimeZone}' isn't a known time zone.");
        }
        if (Rules.MissionRewards.MinRewardPercent is < 0 or > 100) errors.Add("missionRewards.minRewardPercent must be 0-100.");
        if (Missions.Values.Count(m => m.RequiresHeadquarters <= 1) < Rules.DailySolo.MissionsPerDay)
        {
            errors.Add("Not enough HQ-1 missions to fill a new player's Daily Solo Missions.");
        }

        foreach (var b in Buildings.Values)
        {
            if (b.Levels.Count == 0) errors.Add($"Building '{b.Id}' has no levels.");
            for (var i = 0; i < b.Levels.Count; i++)
            {
                var level = b.Levels[i];
                if (level.Level != i + 1) errors.Add($"Building '{b.Id}' levels must be 1,2,3... in order (found {level.Level} at position {i + 1}).");
                if (level.DurationSeconds < 0) errors.Add($"Building '{b.Id}' level {level.Level} has a negative duration.");
                if (level.Cost.Values.Any(v => v < 0)) errors.Add($"Building '{b.Id}' level {level.Level} has a negative cost.");
            }
        }

        foreach (var s in Species.Values)
        {
            if (s.RehabMinutes <= 0) errors.Add($"Species '{s.Id}' needs rehabMinutes > 0.");
            if (s.Names.Count == 0) errors.Add($"Species '{s.Id}' needs at least one name.");
        }

        foreach (var m in Missions.Values)
        {
            if (m.DurationSeconds <= 0) errors.Add($"Mission '{m.Id}' needs durationSeconds > 0.");
            if (m.RecommendedPower < 0) errors.Add($"Mission '{m.Id}' has a negative recommendedPower.");
            if (m.OwnerRewards.AnimalRolls < 0) errors.Add($"Mission '{m.Id}' has negative animalRolls.");
            foreach (var (type, range) in m.OwnerRewards.Resources.Concat(m.RunnerRewards.Resources))
            {
                if (range.Min < 0 || range.Max < range.Min) errors.Add($"Mission '{m.Id}' has a bad {type} range ({range.Min}-{range.Max}).");
            }
            foreach (var drop in m.OwnerRewards.Animals?.Entries ?? [])
            {
                if (!Species.ContainsKey(drop.Id)) errors.Add($"Mission '{m.Id}' drops unknown species '{drop.Id}'.");
            }
            foreach (var drop in m.RunnerRewards.Gear?.Entries ?? [])
            {
                if (!Gear.ContainsKey(drop.Id)) errors.Add($"Mission '{m.Id}' drops unknown gear '{drop.Id}'.");
            }
            foreach (var table in new[] { m.OwnerRewards.Animals, m.RunnerRewards.Gear })
            {
                if (table is null) continue;
                if (table.ChancePercent is < 0 or > 100) errors.Add($"Mission '{m.Id}' has a drop chance outside 0-100.");
                if (table.Entries.Any(e => e.Weight <= 0)) errors.Add($"Mission '{m.Id}' has a drop weight <= 0.");
            }
        }

        foreach (var g in Gear.Values)
        {
            if (g.MaxLevel < 1) errors.Add($"Gear '{g.Id}' needs maxLevel >= 1.");
        }

        foreach (var id in Rules.Starter.Gear)
        {
            if (!Gear.ContainsKey(id)) errors.Add($"Starter kit has unknown gear '{id}'.");
        }
        foreach (var rarity in Enum.GetValues<Rarity>())
        {
            if (!Rules.GearUpgrades.RarityMultiplier.ContainsKey(rarity)) errors.Add($"gearUpgrades.rarityMultiplier is missing '{rarity}'.");
        }

        if (errors.Count > 0)
        {
            throw new ContentException("Game content is invalid:\n- " + string.Join("\n- ", errors));
        }
    }

    private static IReadOnlyDictionary<string, T> ToDictionary<T>(IEnumerable<T> items, Func<T, string> key, string kind)
    {
        var dict = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var id = key(item);
            if (string.IsNullOrWhiteSpace(id)) throw new ContentException($"A {kind} has no id.");
            if (!dict.TryAdd(id, item)) throw new ContentException($"Duplicate {kind} id '{id}'.");
        }
        return dict;
    }
}

public sealed class ContentException(string message) : Exception(message);
