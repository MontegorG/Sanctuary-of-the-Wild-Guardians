using Sanctuary.Domain.Content;

namespace Sanctuary.Domain.Economy;

/// <summary>
/// A player's resources. One row per player; each resource is its own column so the
/// database stays readable. Capped resources (from rules.json) never go above the
/// Storehouse cap; anything over the cap is lost, and the caller is told how much.
/// </summary>
public sealed class Wallet
{
    public Guid PlayerId { get; set; }

    public int Supplies { get; private set; }
    public int Food { get; private set; }
    public int Medicine { get; private set; }
    public int Coins { get; private set; }
    public int GearParts { get; private set; }

    /// <summary>Optimistic concurrency: two requests spending at once can't both succeed.</summary>
    public byte[] RowVersion { get; set; } = [];

    public int Get(ResourceType type) => type switch
    {
        ResourceType.Supplies => Supplies,
        ResourceType.Food => Food,
        ResourceType.Medicine => Medicine,
        ResourceType.Coins => Coins,
        ResourceType.GearParts => GearParts,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private void Set(ResourceType type, int value)
    {
        switch (type)
        {
            case ResourceType.Supplies: Supplies = value; break;
            case ResourceType.Food: Food = value; break;
            case ResourceType.Medicine: Medicine = value; break;
            case ResourceType.Coins: Coins = value; break;
            case ResourceType.GearParts: GearParts = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    public IReadOnlyDictionary<ResourceType, int> ToDictionary() =>
        Enum.GetValues<ResourceType>().ToDictionary(t => t, Get);

    public bool CanAfford(IReadOnlyDictionary<ResourceType, int> cost) =>
        cost.All(c => Get(c.Key) >= c.Value);

    /// <summary>Resources still needed to afford <paramref name="cost"/> (empty if affordable).</summary>
    public Dictionary<ResourceType, int> Shortfall(IReadOnlyDictionary<ResourceType, int> cost) =>
        cost.Where(c => Get(c.Key) < c.Value).ToDictionary(c => c.Key, c => c.Value - Get(c.Key));

    /// <summary>Takes the whole cost, or nothing at all.</summary>
    public void Spend(IReadOnlyDictionary<ResourceType, int> cost)
    {
        if (cost.Any(c => c.Value < 0)) throw new ArgumentException("Costs can't be negative.", nameof(cost));
        var shortfall = Shortfall(cost);
        if (shortfall.Count > 0) throw new InsufficientResourcesException(shortfall);
        foreach (var (type, amount) in cost) Set(type, Get(type) - amount);
    }

    /// <summary>
    /// Adds resources, clamping capped ones to <paramref name="storageCap"/>.
    /// Returns what was actually added (less than asked when the storehouse is full).
    /// </summary>
    public Dictionary<ResourceType, int> Add(
        IReadOnlyDictionary<ResourceType, int> amounts,
        int storageCap,
        IReadOnlyCollection<ResourceType> cappedResources)
    {
        if (amounts.Any(a => a.Value < 0)) throw new ArgumentException("Amounts can't be negative.", nameof(amounts));
        var added = new Dictionary<ResourceType, int>();
        foreach (var (type, amount) in amounts)
        {
            var current = Get(type);
            long target = (long)current + amount;
            if (cappedResources.Contains(type)) target = Math.Min(target, Math.Max(current, storageCap));
            target = Math.Min(target, int.MaxValue);
            Set(type, (int)target);
            added[type] = (int)target - current;
        }
        return added;
    }

    public static Wallet ForNewPlayer(Guid playerId, StarterKit starter)
    {
        var wallet = new Wallet { PlayerId = playerId };
        foreach (var (type, amount) in starter.Resources) wallet.Set(type, amount);
        return wallet;
    }
}

public sealed class InsufficientResourcesException(IReadOnlyDictionary<ResourceType, int> shortfall)
    : GameRuleException("insufficient_resources", "Not enough resources: " + string.Join(", ", shortfall.Select(s => $"{s.Key} {s.Value}")))
{
    public IReadOnlyDictionary<ResourceType, int> Shortfall { get; } = shortfall;
}
