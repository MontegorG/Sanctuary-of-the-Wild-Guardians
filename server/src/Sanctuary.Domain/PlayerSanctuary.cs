using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Buildings;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;

namespace Sanctuary.Domain;

/// <summary>
/// One player's sanctuary: wallet, buildings and the animals still in their care.
/// All sanctuary rules live here as plain C# so they can be unit tested without a database.
/// The API loads the rows, calls one method, and saves.
/// </summary>
public sealed class PlayerSanctuary
{
    private readonly GameContent _content;

    public Guid PlayerId { get; }
    public Wallet Wallet { get; }
    public IReadOnlyDictionary<string, PlayerBuilding> Buildings { get; }
    /// <summary>Animals not yet released (waiting, in a pen, or in the grove).</summary>
    public IReadOnlyList<Animal> Animals => _animals.Where(a => a.Status != AnimalStatus.Released).ToList();

    private readonly List<Animal> _animals;

    /// <summary>The player's own character and gear. Shares the wallet with the sanctuary.</summary>
    public Guardian Guardian { get; }

    public PlayerSanctuary(
        GameContent content, Wallet wallet, IEnumerable<PlayerBuilding> buildings, IEnumerable<Animal> animals,
        IEnumerable<GearItem>? gear = null)
    {
        _content = content;
        PlayerId = wallet.PlayerId;
        Wallet = wallet;
        Buildings = buildings.ToDictionary(b => b.BuildingId);
        _animals = animals.Where(a => a.Status != AnimalStatus.Released).ToList();
        Guardian = new Guardian(content, wallet, gear ?? []);
    }

    /// <summary>Rows for a brand-new player: starter wallet and every building at level 1.</summary>
    public static (Wallet Wallet, List<PlayerBuilding> Buildings) NewPlayer(GameContent content, Guid playerId) =>
        (Wallet.ForNewPlayer(playerId, content.Rules.Starter),
         content.Buildings.Keys.Select(id => PlayerBuilding.Create(playerId, id)).ToList());

    // --- derived values ------------------------------------------------------

    public int LevelOf(string buildingId) => Buildings.TryGetValue(buildingId, out var b) ? b.Level : 0;

    private BuildingEffects EffectsOf(string buildingId)
    {
        var level = LevelOf(buildingId);
        return level > 0 && _content.Buildings.TryGetValue(buildingId, out var def)
            ? def.Level(Math.Min(level, def.MaxLevel)).Effects
            : new BuildingEffects();
    }

    public int HeadquartersLevel => LevelOf(GameContent.Headquarters);
    public int StorageCap => EffectsOf(GameContent.Storehouse).StorageCap;
    public int ClinicPens => EffectsOf(GameContent.Clinic).ClinicCapacity;
    public int RehabSpeedPercent => EffectsOf(GameContent.Clinic).RehabSpeedPercent;
    public int MissionSlots => EffectsOf(GameContent.Headquarters).MissionSlots;
    public int CompanionSlots => _content.Rules.CompanionSlots;

    public int PensInUse => Animals.Count(a => a.Status == AnimalStatus.InClinic);
    public int CompanionCount => Animals.Count(a => a.Status == AnimalStatus.Companion);

    // --- actions -------------------------------------------------------------

    /// <summary>Finishes any upgrades whose timers have run out. Call before reading or acting.</summary>
    public void Settle(DateTimeOffset now)
    {
        // HQ first, so other buildings see its new level. Timers are independent, so order is otherwise irrelevant.
        foreach (var b in Buildings.Values.OrderBy(b => b.BuildingId == GameContent.Headquarters ? 0 : 1))
        {
            b.Settle(now);
        }
    }

    public PlayerBuilding StartUpgrade(string buildingId, DateTimeOffset now)
    {
        Settle(now);
        if (!_content.Buildings.TryGetValue(buildingId, out var def) || !Buildings.TryGetValue(buildingId, out var building))
        {
            throw new GameRuleException("unknown_building", $"There's no building called '{buildingId}'.");
        }
        building.StartUpgrade(def, HeadquartersLevel, Wallet, now);
        return building;
    }

    /// <summary>Adds resources, respecting the Storehouse cap. Returns what was actually added.</summary>
    public Dictionary<ResourceType, int> Grant(IReadOnlyDictionary<ResourceType, int> amounts) =>
        Wallet.Add(amounts, StorageCap, _content.Rules.CappedResources);

    public Animal Admit(Guid animalId, DateTimeOffset now)
    {
        Settle(now);
        var animal = Find(animalId);
        if (PensInUse >= ClinicPens)
        {
            throw new GameRuleException("clinic_full", "Every clinic pen is in use. Release a healed animal to make room.");
        }
        animal.Admit(Species(animal), Wallet, RehabSpeedPercent, now);
        return animal;
    }

    /// <summary>Releases a healed animal and pays its release reward.</summary>
    public Dictionary<ResourceType, int> Release(Guid animalId, DateTimeOffset now)
    {
        var animal = Find(animalId);
        animal.Release(now);
        return Grant(Species(animal).ReleaseReward);
    }

    /// <summary>
    /// Moves a healed animal into the Companion Grove. If the grove is full, name a companion
    /// to swap out: it is released (and pays its release reward). Returns that reward, if any.
    /// </summary>
    public Dictionary<ResourceType, int> Keep(Guid animalId, Guid? swapOutCompanionId, DateTimeOffset now)
    {
        var animal = Find(animalId);
        Dictionary<ResourceType, int> reward = [];

        if (swapOutCompanionId is { } swapId)
        {
            var leaving = Find(swapId);
            if (leaving.Status != AnimalStatus.Companion)
            {
                throw new GameRuleException("not_companion", $"{leaving.Name} isn't in the Companion Grove.");
            }
            animal.Keep(now); // validate the new one first so a failed swap changes nothing
            reward = Release(swapId, now);
            return reward;
        }

        if (CompanionCount >= CompanionSlots)
        {
            throw new GameRuleException("grove_full", "The Companion Grove is full. Choose a companion to release in exchange.");
        }
        animal.Keep(now);
        return reward;
    }

    /// <summary>Adds a newly rescued animal (waiting for a pen).</summary>
    public void AddAnimal(Animal animal)
    {
        if (animal.OwnerPlayerId != PlayerId) throw new ArgumentException("Animal belongs to another player.", nameof(animal));
        _animals.Add(animal);
    }

    private Animal Find(Guid animalId) =>
        Animals.FirstOrDefault(a => a.Id == animalId)
        ?? throw new GameRuleException("unknown_animal", "That animal isn't in your sanctuary.");

    private SpeciesDef Species(Animal animal) =>
        _content.Species.TryGetValue(animal.SpeciesId, out var s)
            ? s
            : throw new GameRuleException("unknown_species", $"Species '{animal.SpeciesId}' no longer exists.");
}
