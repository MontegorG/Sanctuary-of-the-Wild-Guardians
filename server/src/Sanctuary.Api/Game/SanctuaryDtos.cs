using Sanctuary.Domain;
using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Gear;

namespace Sanctuary.Api.Game;

// Shapes sent to the Unity client. Unity's JsonUtility can't read dictionaries or nulls well,
// so resources are plain fields and optional parts come with a has* flag.
// Times are also sent as "seconds remaining" so the client never depends on its own clock.

public sealed record ResourcesDto(int Supplies, int Food, int Medicine, int Coins, int GearParts)
{
    public static ResourcesDto From(IReadOnlyDictionary<ResourceType, int> r) => new(
        r.GetValueOrDefault(ResourceType.Supplies),
        r.GetValueOrDefault(ResourceType.Food),
        r.GetValueOrDefault(ResourceType.Medicine),
        r.GetValueOrDefault(ResourceType.Coins),
        r.GetValueOrDefault(ResourceType.GearParts));

    public static readonly ResourcesDto None = new(0, 0, 0, 0, 0);
}

public sealed record BuildingLevelDto(int Level, ResourcesDto Cost, int DurationSeconds, int RequiresHeadquarters);

public sealed record BuildingDto(
    string Id, string Name, string Description, int Level, int MaxLevel,
    bool Upgrading, int UpgradeSecondsRemaining, int UpgradeTotalSeconds,
    bool HasNext, BuildingLevelDto Next);

public sealed record AnimalDto(
    Guid Id, string SpeciesId, string SpeciesName, string Rarity, string Name, string Status,
    bool Healed, int SecondsUntilHealed, ResourcesDto CareCost, ResourcesDto ReleaseReward);

public sealed record SanctuaryDto(
    DateTimeOffset ServerTime,
    ResourcesDto Resources,
    int StorageCap,
    int ClinicPens,
    int PensInUse,
    int CompanionSlots,
    int MissionSlots,
    int HeadquartersLevel,
    List<BuildingDto> Buildings,
    List<AnimalDto> Animals,
    GuardianDto Guardian)
{
    public static SanctuaryDto From(PlayerSanctuary s, GameContent content, DateTimeOffset now) => new(
        now,
        ResourcesDto.From(s.Wallet.ToDictionary()),
        s.StorageCap,
        s.ClinicPens,
        s.PensInUse,
        s.CompanionSlots,
        s.MissionSlots,
        s.HeadquartersLevel,
        content.Buildings.Values
            .Where(def => s.Buildings.ContainsKey(def.Id))
            .Select(def => Building(s, def, now))
            .ToList(),
        s.Animals.Select(a => Animal(a, content, now)).ToList(),
        new GuardianDto(s.Guardian.Power, s.Guardian.Items.Select(i => Gear(s.Guardian, i, content)).ToList()));

    private static GearItemDto Gear(Guardian guardian, GearItem item, GameContent content)
    {
        var def = guardian.Def(item);
        var canUpgrade = item.Level < def.MaxLevel;
        return new GearItemDto(
            item.Id, def.Id, def.Name,
            def.Slot.ToString().ToLowerInvariant(),
            def.Rarity.ToString().ToLowerInvariant(),
            item.Level, def.MaxLevel, def.PowerAt(item.Level), item.Equipped,
            canUpgrade,
            canUpgrade ? ResourcesDto.From(GearItem.UpgradeCost(def, item.Level, content.Rules.GearUpgrades)) : ResourcesDto.None,
            canUpgrade ? def.PowerAt(item.Level + 1) : def.PowerAt(item.Level));
    }

    private static BuildingDto Building(PlayerSanctuary s, BuildingDef def, DateTimeOffset now)
    {
        var b = s.Buildings[def.Id];
        var hasNext = b.Level < def.MaxLevel;
        var next = hasNext ? def.Level(b.Level + 1) : null;
        return new BuildingDto(
            def.Id, def.Name, def.Description, b.Level, def.MaxLevel,
            b.IsUpgrading,
            b.UpgradeCompletesAt is { } done ? Seconds(done - now) : 0,
            b.UpgradeCompletesAt is { } end && b.UpgradeStartedAt is { } start ? Seconds(end - start) : 0,
            hasNext,
            next is null
                ? new BuildingLevelDto(0, ResourcesDto.None, 0, 0)
                : new BuildingLevelDto(next.Level, ResourcesDto.From(next.Cost), next.DurationSeconds, next.RequiresHeadquarters));
    }

    private static AnimalDto Animal(Animal a, GameContent content, DateTimeOffset now)
    {
        var species = content.Species.GetValueOrDefault(a.SpeciesId);
        return new AnimalDto(
            a.Id, a.SpeciesId, species?.Name ?? a.SpeciesId,
            (species?.Rarity ?? Rarity.Common).ToString().ToLowerInvariant(),
            a.Name,
            a.Status.ToString().ToLowerInvariant(),
            a.IsHealed(now),
            a.Status == AnimalStatus.InClinic && a.HealedAt is { } healed ? Seconds(healed - now) : 0,
            ResourcesDto.From(species?.CareCost ?? []),
            ResourcesDto.From(species?.ReleaseReward ?? []));
    }

    private static int Seconds(TimeSpan span) => span <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(span.TotalSeconds);
}

public sealed record GearItemDto(
    Guid Id, string GearId, string Name, string Slot, string Rarity,
    int Level, int MaxLevel, int Power, bool Equipped,
    bool CanUpgrade, ResourcesDto UpgradeCost, int NextPower);

public sealed record GuardianDto(int Power, List<GearItemDto> Items);

public sealed record DevGearRequest(string GearId);

/// <summary>Result of an action: the updated sanctuary, plus anything the action paid out.</summary>
public sealed record SanctuaryActionResponse(SanctuaryDto Sanctuary, ResourcesDto Reward);

public sealed record KeepRequest(Guid? SwapOutAnimalId);

public sealed record DevRescueRequest(string SpeciesId);

public sealed record GameErrorResponse(string Code, string Message, ResourcesDto Shortfall);
