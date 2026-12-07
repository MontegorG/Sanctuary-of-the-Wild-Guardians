using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Domain.Gear;

/// <summary>
/// A player's own character: the gear they own and what's equipped (one item per slot).
/// Power is the sum of equipped gear power and drives mission rewards.
/// </summary>
public sealed class Guardian
{
    private readonly GameContent _content;
    private readonly Wallet _wallet;
    private readonly List<GearItem> _items;

    public Guardian(GameContent content, Wallet wallet, IEnumerable<GearItem> items)
    {
        _content = content;
        _wallet = wallet;
        _items = items.ToList();
    }

    public IReadOnlyList<GearItem> Items => _items;

    public IEnumerable<GearItem> EquippedItems => _items.Where(i => i.Equipped);

    public int Power => EquippedItems.Sum(i => Def(i).PowerAt(i.Level));

    /// <summary>Starter gear for a brand-new player, all equipped.</summary>
    public static List<GearItem> StarterGear(GameContent content, Guid playerId, DateTimeOffset now)
    {
        var items = new List<GearItem>();
        foreach (var gearId in content.Rules.Starter.Gear)
        {
            var item = GearItem.Create(playerId, gearId, now);
            var slot = content.Gear[gearId].Slot;
            item.Equipped = !items.Any(i => i.Equipped && content.Gear[i.GearId].Slot == slot);
            items.Add(item);
        }
        return items;
    }

    public void Add(GearItem item)
    {
        if (!_content.Gear.ContainsKey(item.GearId)) throw new GameRuleException("unknown_gear", $"There's no gear called '{item.GearId}'.");
        _items.Add(item);
    }

    /// <summary>Equips an item, taking off whatever was in that slot.</summary>
    public void Equip(Guid itemId)
    {
        var item = Find(itemId);
        var slot = Def(item).Slot;
        foreach (var other in _items.Where(i => i.Equipped && Def(i).Slot == slot)) other.Equipped = false;
        item.Equipped = true;
    }

    public void Unequip(Guid itemId) => Find(itemId).Equipped = false;

    public GearItem Upgrade(Guid itemId)
    {
        var item = Find(itemId);
        item.Upgrade(Def(item), _content.Rules.GearUpgrades, _wallet);
        return item;
    }

    public GearDef Def(GearItem item) =>
        _content.Gear.TryGetValue(item.GearId, out var def)
            ? def
            : throw new GameRuleException("unknown_gear", $"Gear '{item.GearId}' no longer exists.");

    private GearItem Find(Guid itemId) =>
        _items.FirstOrDefault(i => i.Id == itemId)
        ?? throw new GameRuleException("unknown_item", "You don't own that item.");
}
