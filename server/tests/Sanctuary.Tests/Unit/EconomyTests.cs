using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Tests.Unit;

public class WalletTests
{
    private static readonly ResourceType[] Capped = [ResourceType.Supplies, ResourceType.Food, ResourceType.Medicine];

    private static Wallet NewWallet(int supplies = 100, int coins = 50) =>
        Wallet.ForNewPlayer(Guid.NewGuid(), new StarterKit
        {
            Resources = new() { [ResourceType.Supplies] = supplies, [ResourceType.Coins] = coins },
        });

    [Fact]
    public void Starter_kit_sets_balances()
    {
        var wallet = NewWallet(supplies: 150, coins: 100);
        Assert.Equal(150, wallet.Supplies);
        Assert.Equal(100, wallet.Coins);
        Assert.Equal(0, wallet.Food);
    }

    [Fact]
    public void Spend_takes_the_whole_cost()
    {
        var wallet = NewWallet();
        wallet.Spend(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 30, [ResourceType.Coins] = 50 });
        Assert.Equal(70, wallet.Supplies);
        Assert.Equal(0, wallet.Coins);
    }

    [Fact]
    public void Spend_takes_nothing_when_anything_is_short()
    {
        var wallet = NewWallet();
        var ex = Assert.Throws<InsufficientResourcesException>(() => wallet.Spend(
            new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 30, [ResourceType.Coins] = 80 }));

        Assert.Equal(30, ex.Shortfall[ResourceType.Coins]);
        Assert.False(ex.Shortfall.ContainsKey(ResourceType.Supplies));
        Assert.Equal(100, wallet.Supplies);
        Assert.Equal(50, wallet.Coins);
    }

    [Fact]
    public void Capped_resources_stop_at_the_storage_cap()
    {
        var wallet = NewWallet(supplies: 180);
        var added = wallet.Add(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 50 }, storageCap: 200, Capped);
        Assert.Equal(200, wallet.Supplies);
        Assert.Equal(20, added[ResourceType.Supplies]);
    }

    [Fact]
    public void Uncapped_resources_ignore_the_storage_cap()
    {
        var wallet = NewWallet(coins: 180);
        wallet.Add(new Dictionary<ResourceType, int> { [ResourceType.Coins] = 500 }, storageCap: 200, Capped);
        Assert.Equal(680, wallet.Coins);
    }

    [Fact]
    public void Already_over_cap_is_kept_but_not_increased()
    {
        // e.g. the starter kit or a release reward put the player above a small cap
        var wallet = NewWallet(supplies: 300);
        var added = wallet.Add(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 10 }, storageCap: 200, Capped);
        Assert.Equal(300, wallet.Supplies);
        Assert.Equal(0, added[ResourceType.Supplies]);
    }

    [Fact]
    public void Negative_amounts_are_rejected()
    {
        var wallet = NewWallet();
        Assert.Throws<ArgumentException>(() => wallet.Add(
            new Dictionary<ResourceType, int> { [ResourceType.Coins] = -5 }, 200, Capped));
        Assert.Throws<ArgumentException>(() => wallet.Spend(
            new Dictionary<ResourceType, int> { [ResourceType.Coins] = -5 }));
    }
}

public class GameTimerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Timer_completes_at_its_end_time()
    {
        var timer = GameTimer.Start(T0, TimeSpan.FromMinutes(10));
        Assert.False(timer.IsComplete(T0.AddMinutes(9)));
        Assert.Equal(TimeSpan.FromMinutes(1), timer.Remaining(T0.AddMinutes(9)));
        Assert.True(timer.IsComplete(T0.AddMinutes(10)));
        Assert.Equal(TimeSpan.Zero, timer.Remaining(T0.AddHours(5)));
    }

    [Fact]
    public void Progress_runs_from_zero_to_one()
    {
        var timer = GameTimer.Start(T0, TimeSpan.FromMinutes(10));
        Assert.Equal(0.0, timer.Progress(T0));
        Assert.Equal(0.5, timer.Progress(T0.AddMinutes(5)), 3);
        Assert.Equal(1.0, timer.Progress(T0.AddDays(1)));
        Assert.Equal(1.0, GameTimer.Start(T0, TimeSpan.Zero).Progress(T0));
    }

    [Theory]
    [InlineData(600, 0, 600)]
    [InlineData(600, 20, 480)]
    [InlineData(600, 100, 0)]
    [InlineData(600, 150, 0)]
    [InlineData(10, 33, 7)] // rounds up so a bonus never makes something instant by accident
    public void Speed_bonus_shortens_durations(int seconds, int percent, int expected)
    {
        Assert.Equal(TimeSpan.FromSeconds(expected), GameTimer.WithSpeedBonus(TimeSpan.FromSeconds(seconds), percent));
    }
}
