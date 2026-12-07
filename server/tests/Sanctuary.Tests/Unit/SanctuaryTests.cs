using Sanctuary.Domain;
using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Tests.Unit;

public class SanctuaryTests
{
    private static readonly GameContent Content =
        GameContent.LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "content"));

    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static PlayerSanctuary NewSanctuary(params Animal[] animals)
    {
        var (wallet, buildings) = PlayerSanctuary.NewPlayer(Content, Guid.NewGuid());
        return new PlayerSanctuary(Content, wallet, buildings, animals);
    }

    private static Animal Rescued(PlayerSanctuary s, string species = "fox") =>
        Animal.Rescue(s.PlayerId, Content.Species[species], new Random(1), T0);

    /// <summary>A sanctuary holding the given animals, built with the right owner id.</summary>
    private static (PlayerSanctuary S, Animal[] Animals) WithAnimals(int count, string species = "fox")
    {
        var (wallet, buildings) = PlayerSanctuary.NewPlayer(Content, Guid.NewGuid());
        var animals = Enumerable.Range(0, count)
            .Select(_ => Animal.Rescue(wallet.PlayerId, Content.Species[species], new Random(1), T0))
            .ToArray();
        return (new PlayerSanctuary(Content, wallet, buildings, animals), animals);
    }

    // --- new player ----------------------------------------------------------

    [Fact]
    public void New_player_gets_starter_kit_and_level_1_buildings()
    {
        var s = NewSanctuary();
        Assert.Equal(150, s.Wallet.Supplies);
        Assert.All(s.Buildings.Values, b => Assert.Equal(1, b.Level));
        Assert.Equal(1, s.HeadquartersLevel);
        Assert.Equal(500, s.StorageCap);
        Assert.Equal(2, s.ClinicPens);
        Assert.Equal(2, s.CompanionSlots);
    }

    // --- buildings -----------------------------------------------------------

    [Fact]
    public void Upgrade_costs_resources_and_finishes_after_its_timer()
    {
        var s = NewSanctuary();
        s.StartUpgrade(GameContent.Headquarters, T0); // 100 supplies, 50 coins, 300 s

        Assert.Equal(50, s.Wallet.Supplies);
        Assert.Equal(50, s.Wallet.Coins);
        Assert.True(s.Buildings[GameContent.Headquarters].IsUpgrading);
        Assert.Equal(1, s.HeadquartersLevel);

        s.Settle(T0.AddSeconds(299));
        Assert.Equal(1, s.HeadquartersLevel);

        s.Settle(T0.AddSeconds(300));
        Assert.Equal(2, s.HeadquartersLevel);
        Assert.False(s.Buildings[GameContent.Headquarters].IsUpgrading);
        Assert.Equal(3, s.MissionSlots);
    }

    [Fact]
    public void Cannot_upgrade_twice_at_once()
    {
        var s = NewSanctuary();
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Coins] = 1000 });
        s.StartUpgrade(GameContent.Storehouse, T0);
        var ex = Assert.Throws<GameRuleException>(() => s.StartUpgrade(GameContent.Storehouse, T0.AddSeconds(10)));
        Assert.Equal("already_upgrading", ex.Code);
    }

    [Fact]
    public void Headquarters_level_gates_other_upgrades()
    {
        var s = NewSanctuary();
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Medicine] = 100 });
        // Clinic 2 needs HQ 2
        var ex = Assert.Throws<GameRuleException>(() => s.StartUpgrade(GameContent.Clinic, T0));
        Assert.Equal("requires_headquarters", ex.Code);
        Assert.Equal(150, s.Wallet.Supplies); // nothing spent
    }

    [Fact]
    public void Hq_upgrade_in_progress_does_not_count_yet()
    {
        var s = NewSanctuary();
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 300, [ResourceType.Medicine] = 100 });
        s.StartUpgrade(GameContent.Headquarters, T0);
        Assert.Throws<GameRuleException>(() => s.StartUpgrade(GameContent.Clinic, T0.AddSeconds(60)));

        s.StartUpgrade(GameContent.Clinic, T0.AddSeconds(300)); // HQ done now
        Assert.True(s.Buildings[GameContent.Clinic].IsUpgrading);
    }

    [Fact]
    public void Cannot_upgrade_without_resources()
    {
        var s = NewSanctuary();
        s.Wallet.Spend(new Dictionary<ResourceType, int> { [ResourceType.Coins] = 100 });
        var ex = Assert.Throws<InsufficientResourcesException>(() => s.StartUpgrade(GameContent.Headquarters, T0));
        Assert.Equal(50, ex.Shortfall[ResourceType.Coins]);
        Assert.False(s.Buildings[GameContent.Headquarters].IsUpgrading);
    }

    [Fact]
    public void Cannot_go_past_max_level()
    {
        var s = NewSanctuary();
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Coins] = 100_000 });
        var now = T0;
        for (var i = 0; i < 4; i++)
        {
            // keep supplies topped up past the starter cap by raising the storehouse alongside
            s.Wallet.Add(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 2000 }, int.MaxValue, []);
            s.StartUpgrade(GameContent.Headquarters, now);
            now = now.AddDays(1);
        }
        s.Settle(now);
        Assert.Equal(5, s.HeadquartersLevel);
        var ex = Assert.Throws<GameRuleException>(() => s.StartUpgrade(GameContent.Headquarters, now));
        Assert.Equal("max_level", ex.Code);
    }

    [Fact]
    public void Storehouse_caps_granted_resources()
    {
        var s = NewSanctuary();
        var added = s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 1000, [ResourceType.Coins] = 1000 });
        Assert.Equal(500, s.Wallet.Supplies);
        Assert.Equal(350, added[ResourceType.Supplies]);
        Assert.Equal(1100, s.Wallet.Coins);
    }

    // --- animals -------------------------------------------------------------

    [Fact]
    public void Admitting_pays_care_and_heals_in_real_time()
    {
        var (s, animals) = WithAnimals(1);
        var fox = animals[0];
        s.Admit(fox.Id, T0);

        Assert.Equal(AnimalStatus.InClinic, fox.Status);
        Assert.Equal(50, s.Wallet.Food);      // 60 - 10
        Assert.Equal(35, s.Wallet.Medicine);  // 40 - 5
        Assert.False(fox.IsHealed(T0.AddMinutes(29)));
        Assert.True(fox.IsHealed(T0.AddMinutes(30)));
    }

    [Fact]
    public void Clinic_pens_are_limited()
    {
        var (s, animals) = WithAnimals(3);
        s.Admit(animals[0].Id, T0);
        s.Admit(animals[1].Id, T0);
        var ex = Assert.Throws<GameRuleException>(() => s.Admit(animals[2].Id, T0));
        Assert.Equal("clinic_full", ex.Code);
        Assert.Equal(AnimalStatus.Waiting, animals[2].Status);
    }

    [Fact]
    public void Healed_animals_keep_their_pen_until_released()
    {
        var (s, animals) = WithAnimals(3);
        s.Admit(animals[0].Id, T0);
        s.Admit(animals[1].Id, T0);
        var later = T0.AddHours(1);
        Assert.Throws<GameRuleException>(() => s.Admit(animals[2].Id, later));

        var reward = s.Release(animals[0].Id, later);
        Assert.Equal(40, reward[ResourceType.Coins]);
        Assert.Equal(AnimalStatus.Released, animals[0].Status);

        s.Admit(animals[2].Id, later); // the freed pen is usable again
    }

    [Fact]
    public void Release_pays_the_species_reward()
    {
        var (s, animals) = WithAnimals(1, "badger");
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Food] = 100 });
        s.Admit(animals[0].Id, T0);
        var coinsBefore = s.Wallet.Coins;
        s.Release(animals[0].Id, T0.AddHours(3));
        Assert.Equal(coinsBefore + 200, s.Wallet.Coins);
    }

    [Fact]
    public void Cannot_release_before_healed()
    {
        var (s, animals) = WithAnimals(1);
        s.Admit(animals[0].Id, T0);
        var ex = Assert.Throws<GameRuleException>(() => s.Release(animals[0].Id, T0.AddMinutes(5)));
        Assert.Equal("not_healed", ex.Code);
    }

    [Fact]
    public void Clinic_upgrades_speed_up_healing()
    {
        var (s, animals) = WithAnimals(1, "deer"); // 120 min
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 300, [ResourceType.Medicine] = 100 });
        s.StartUpgrade(GameContent.Headquarters, T0);
        var t = T0.AddMinutes(5);
        s.StartUpgrade(GameContent.Clinic, t);        // +10% at level 2
        t = t.AddMinutes(4);
        s.Admit(animals[0].Id, t);
        Assert.Equal(TimeSpan.FromMinutes(108), animals[0].HealedAt - t);
    }

    [Fact]
    public void Keep_moves_a_healed_animal_to_the_grove_and_frees_its_pen()
    {
        var (s, animals) = WithAnimals(3);
        s.Admit(animals[0].Id, T0);
        s.Admit(animals[1].Id, T0);
        var later = T0.AddHours(1);

        var reward = s.Keep(animals[0].Id, null, later);
        Assert.Empty(reward);
        Assert.Equal(AnimalStatus.Companion, animals[0].Status);
        Assert.Equal(1, s.PensInUse);
        s.Admit(animals[2].Id, later);
    }

    [Fact]
    public void Grove_holds_two_then_needs_a_swap()
    {
        var (s, animals) = WithAnimals(3);
        s.Grant(new Dictionary<ResourceType, int> { [ResourceType.Food] = 100, [ResourceType.Medicine] = 100 });
        var t = T0;
        s.Admit(animals[0].Id, t); s.Admit(animals[1].Id, t);
        t = t.AddHours(1);
        s.Keep(animals[0].Id, null, t); s.Keep(animals[1].Id, null, t);
        s.Admit(animals[2].Id, t);
        t = t.AddHours(1);

        var full = Assert.Throws<GameRuleException>(() => s.Keep(animals[2].Id, null, t));
        Assert.Equal("grove_full", full.Code);

        var coinsBefore = s.Wallet.Coins;
        var reward = s.Keep(animals[2].Id, animals[0].Id, t);
        Assert.Equal(AnimalStatus.Companion, animals[2].Status);
        Assert.Equal(AnimalStatus.Released, animals[0].Status);
        Assert.Equal(40, reward[ResourceType.Coins]);
        Assert.Equal(coinsBefore + 40, s.Wallet.Coins);
        Assert.Equal(2, s.CompanionCount);
    }

    [Fact]
    public void A_companion_can_be_released_for_its_reward()
    {
        var (s, animals) = WithAnimals(1);
        s.Admit(animals[0].Id, T0);
        s.Keep(animals[0].Id, null, T0.AddHours(1));
        var reward = s.Release(animals[0].Id, T0.AddHours(2));
        Assert.Equal(40, reward[ResourceType.Coins]);
    }

    [Fact]
    public void Unhealed_animal_cannot_be_kept()
    {
        var (s, animals) = WithAnimals(1);
        s.Admit(animals[0].Id, T0);
        Assert.Throws<GameRuleException>(() => s.Keep(animals[0].Id, null, T0.AddMinutes(1)));
        Assert.Equal(AnimalStatus.InClinic, animals[0].Status);
    }

    [Fact]
    public void Another_players_animal_is_not_found()
    {
        var s = NewSanctuary();
        var ex = Assert.Throws<GameRuleException>(() => s.Release(Guid.NewGuid(), T0));
        Assert.Equal("unknown_animal", ex.Code);
    }

    [Fact]
    public void Rescued_animals_get_a_name_from_their_species()
    {
        var s = NewSanctuary();
        var owl = Rescued(s, "owl");
        Assert.Contains(owl.Name, Content.Species["owl"].Names);
        Assert.Equal(AnimalStatus.Waiting, owl.Status);
    }
}
