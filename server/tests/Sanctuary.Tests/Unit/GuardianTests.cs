using Sanctuary.Domain;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;

namespace Sanctuary.Tests.Unit;

public class GuardianTests
{
    private static readonly GameContent Content =
        GameContent.LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "content"));

    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static PlayerSanctuary NewPlayer()
    {
        var (wallet, buildings) = PlayerSanctuary.NewPlayer(Content, Guid.NewGuid());
        return new PlayerSanctuary(Content, wallet, buildings, [], Guardian.StarterGear(Content, wallet.PlayerId, T0));
    }

    private static GearItem Give(PlayerSanctuary s, string gearId)
    {
        var item = GearItem.Create(s.PlayerId, gearId, T0);
        s.Guardian.Add(item);
        return item;
    }

    [Fact]
    public void Starter_gear_is_equipped_and_sets_power()
    {
        var s = NewPlayer();
        Assert.Equal(5, s.Guardian.Items.Count);
        Assert.All(s.Guardian.Items, i => Assert.True(i.Equipped));
        Assert.Equal(3 + 4 + 2 + 3 + 4, s.Guardian.Power);
    }

    [Fact]
    public void Equipping_swaps_out_the_item_in_the_same_slot()
    {
        var s = NewPlayer();
        var hood = Give(s, "scout-hood"); // head, power 6 vs cap's 3
        Assert.False(hood.Equipped);

        s.Guardian.Equip(hood.Id);

        Assert.True(hood.Equipped);
        var cap = s.Guardian.Items.Single(i => i.GearId == "ranger-cap");
        Assert.False(cap.Equipped);
        Assert.Equal(16 - 3 + 6, s.Guardian.Power);
        Assert.Single(s.Guardian.EquippedItems, i => Content.Gear[i.GearId].Slot == GearSlot.Head);
    }

    [Fact]
    public void Unequip_lowers_power()
    {
        var s = NewPlayer();
        var staff = s.Guardian.Items.Single(i => i.GearId == "walking-staff");
        s.Guardian.Unequip(staff.Id);
        Assert.Equal(12, s.Guardian.Power);
    }

    [Fact]
    public void Upgrade_cost_scales_with_level_and_rarity()
    {
        var rules = Content.Rules.GearUpgrades;
        var common = GearItem.UpgradeCost(Content.Gear["ranger-cap"], 1, rules);
        Assert.Equal(10, common[ResourceType.GearParts]);
        Assert.Equal(20, common[ResourceType.Coins]);

        var epicLevel3 = GearItem.UpgradeCost(Content.Gear["antler-crown"], 3, rules);
        Assert.Equal(10 * 3 * 5, epicLevel3[ResourceType.GearParts]);
    }

    [Fact]
    public void Upgrade_spends_resources_and_raises_power()
    {
        var s = NewPlayer();
        var cap = s.Guardian.Items.Single(i => i.GearId == "ranger-cap");
        s.Guardian.Upgrade(cap.Id);

        Assert.Equal(2, cap.Level);
        Assert.Equal(10, s.Wallet.GearParts);  // 20 - 10
        Assert.Equal(80, s.Wallet.Coins);      // 100 - 20
        Assert.Equal(17, s.Guardian.Power);
    }

    [Fact]
    public void Upgrade_fails_cleanly_without_resources()
    {
        var s = NewPlayer();
        var cap = s.Guardian.Items.Single(i => i.GearId == "ranger-cap");
        s.Guardian.Upgrade(cap.Id); // level 2, 10 parts left
        Assert.Throws<InsufficientResourcesException>(() => s.Guardian.Upgrade(cap.Id)); // needs 20
        Assert.Equal(2, cap.Level);
        Assert.Equal(10, s.Wallet.GearParts);
    }

    [Fact]
    public void Upgrade_stops_at_max_level()
    {
        var s = NewPlayer();
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.GearParts] = 10_000, [ResourceType.Coins] = 10_000 });
        var cap = s.Guardian.Items.Single(i => i.GearId == "ranger-cap");
        for (var i = 1; i < 10; i++) s.Guardian.Upgrade(cap.Id);

        Assert.Equal(10, cap.Level);
        var ex = Assert.Throws<GameRuleException>(() => s.Guardian.Upgrade(cap.Id));
        Assert.Equal("max_level", ex.Code);
    }

    [Fact]
    public void Unknown_items_are_rejected()
    {
        var s = NewPlayer();
        Assert.Equal("unknown_item", Assert.Throws<GameRuleException>(() => s.Guardian.Equip(Guid.NewGuid())).Code);
        Assert.Equal("unknown_gear", Assert.Throws<GameRuleException>(() => Give(s, "laser-sword")).Code);
    }
}
