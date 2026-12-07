using Sanctuary.Domain;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;
using Sanctuary.Domain.Missions;

namespace Sanctuary.Tests.Unit;

public class MissionTests
{
    private static readonly GameContent Content =
        GameContent.LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "content"));

    private static readonly MissionRewardRules RewardRules = Content.Rules.MissionRewards;

    // 2026-12-07 12:00 UTC; daily reset is 00:00 UTC
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static PlayerSanctuary NewPlayer(Guid? id = null)
    {
        var (wallet, buildings) = PlayerSanctuary.NewPlayer(Content, id ?? Guid.NewGuid());
        return new PlayerSanctuary(Content, wallet, buildings, [], Guardian.StarterGear(Content, wallet.PlayerId, T0));
    }

    private static List<MissionDef> Offers(PlayerSanctuary p, DateTimeOffset now, IEnumerable<MissionRun>? done = null) =>
        MissionBoard.DailyOffers(Content, p.PlayerId, p.HeadquartersLevel, MissionBoard.DayKey(now, Content.Rules.DailySolo), done ?? []);

    // --- reward maths --------------------------------------------------------

    [Theory]
    [InlineData(20, 20, 1.0)]
    [InlineData(40, 20, 1.0)]  // overpowered doesn't exceed full rewards
    [InlineData(15, 20, 0.75)]
    [InlineData(5, 20, 0.5)]   // floor
    [InlineData(0, 0, 1.0)]
    public void Power_factor_scales_down_to_the_floor(int team, int recommended, double expected)
    {
        Assert.Equal(expected, MissionRewards.PowerFactor(team, recommended, RewardRules), 3);
    }

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(2, 1.25)]
    [InlineData(5, 2.0)]
    public void Owner_rewards_grow_with_headquarters(int hq, double expected)
    {
        Assert.Equal(expected, MissionRewards.HeadquartersFactor(hq, RewardRules), 3);
    }

    [Fact]
    public void Owner_rolls_stay_inside_the_range_and_curve()
    {
        var def = Content.Missions["berry-gathering"]; // supplies 50-80, food 20-35
        for (var seed = 0; seed < 200; seed++)
        {
            var hq1 = MissionRewards.RollOwner(def, 1, 1.0, RewardRules, new Random(seed));
            Assert.InRange(hq1.Resources[ResourceType.Supplies], 50, 80);
            Assert.InRange(hq1.Resources[ResourceType.Food], 20, 35);

            var hq5 = MissionRewards.RollOwner(def, 5, 1.0, RewardRules, new Random(seed));
            Assert.InRange(hq5.Resources[ResourceType.Supplies], 100, 160); // x2 at HQ 5
            Assert.Equal(hq1.Resources[ResourceType.Supplies] * 2, hq5.Resources[ResourceType.Supplies]);
        }
    }

    [Fact]
    public void Same_seed_gives_the_same_result()
    {
        var def = Content.Missions["poacher-camp"];
        var a = MissionRewards.RollOwner(def, 3, 1.0, RewardRules, new Random(42));
        var b = MissionRewards.RollOwner(def, 3, 1.0, RewardRules, new Random(42));
        Assert.Equal(a.Resources, b.Resources);
        Assert.Equal(a.SpeciesIds, b.SpeciesIds);
    }

    [Fact]
    public void Guaranteed_rescues_always_bring_animals()
    {
        var def = Content.Missions["poacher-camp"]; // 100% chance, 2 rolls
        for (var seed = 0; seed < 50; seed++)
        {
            var roll = MissionRewards.RollOwner(def, 3, 1.0, RewardRules, new Random(seed));
            Assert.Equal(2, roll.SpeciesIds.Count);
        }
    }

    [Fact]
    public void Non_rescue_missions_bring_no_animals()
    {
        foreach (var def in Content.Missions.Values.Where(m => m.Type != MissionType.Rescue))
        {
            Assert.Empty(MissionRewards.RollOwner(def, 1, 1.0, RewardRules, new Random(1)).SpeciesIds);
        }
    }

    // --- daily offers --------------------------------------------------------

    [Fact]
    public void Daily_offers_are_three_hq_appropriate_missions_stable_within_a_day()
    {
        var p = NewPlayer();
        var morning = Offers(p, T0);
        var evening = Offers(p, T0.AddHours(11));

        Assert.Equal(3, morning.Count);
        Assert.All(morning, m => Assert.Equal(1, m.RequiresHeadquarters));
        Assert.Equal(morning.Select(m => m.Id), evening.Select(m => m.Id));
        Assert.Equal(3, morning.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void Day_rolls_over_at_4am_eastern()
    {
        var rules = Content.Rules.DailySolo;
        // December is EST (UTC-5): 4 AM Eastern = 09:00 UTC.
        Assert.Equal(new DateOnly(2026, 12, 7), MissionBoard.DayKey(T0, rules));
        Assert.Equal(new DateOnly(2026, 12, 7), MissionBoard.DayKey(new DateTimeOffset(2026, 12, 8, 8, 59, 0, TimeSpan.Zero), rules));
        Assert.Equal(new DateOnly(2026, 12, 8), MissionBoard.DayKey(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), rules));
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), MissionBoard.NextReset(T0, rules));
    }

    [Fact]
    public void Reset_stays_at_4am_eastern_in_summer()
    {
        var rules = Content.Rules.DailySolo;
        // July is EDT (UTC-4): 4 AM Eastern = 08:00 UTC.
        var july = new DateTimeOffset(2027, 7, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2027, 7, 2, 8, 0, 0, TimeSpan.Zero), MissionBoard.NextReset(july, rules));
        Assert.Equal(new DateOnly(2027, 7, 1), MissionBoard.DayKey(new DateTimeOffset(2027, 7, 2, 7, 59, 0, TimeSpan.Zero), rules));
    }

    [Fact]
    public void Daylight_saving_change_days_still_reset_once()
    {
        var rules = Content.Rules.DailySolo;
        // US clocks spring forward on 2027-03-14 at 2 AM; reset is 4 AM EDT = 08:00 UTC.
        var before = new DateTimeOffset(2027, 3, 13, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 8, 0, 0, TimeSpan.Zero), MissionBoard.NextReset(before, rules));
        // Fall back on 2027-11-07; reset is 4 AM EST = 09:00 UTC.
        var fall = new DateTimeOffset(2027, 11, 6, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 9, 0, 0, TimeSpan.Zero), MissionBoard.NextReset(fall, rules));
    }

    [Fact]
    public void Different_players_get_different_shuffles()
    {
        var day = MissionBoard.DayKey(T0, Content.Rules.DailySolo);
        var distinct = Enumerable.Range(0, 20)
            .Select(_ => string.Join(",", MissionBoard.DailyOffers(Content, Guid.NewGuid(), 1, day, []).Select(m => m.Id)))
            .Distinct()
            .Count();
        Assert.True(distinct > 1);
    }

    // --- start ---------------------------------------------------------------

    [Fact]
    public void Starting_a_daily_records_the_guardians_power()
    {
        var p = NewPlayer();
        var mission = Offers(p, T0)[0];
        var run = MissionBoard.StartDaily(Content, p, mission.Id, [], [], T0);

        Assert.Equal(MissionSource.DailySolo, run.Source);
        Assert.Equal(16, run.TeamPower);
        Assert.Equal(T0.AddSeconds(mission.DurationSeconds), run.CompletesAt);
        Assert.Equal(p.PlayerId, Assert.Single(run.Runners).PlayerId);
    }

    [Fact]
    public void Only_offered_missions_can_be_started()
    {
        var p = NewPlayer();
        var ex = Assert.Throws<GameRuleException>(() => MissionBoard.StartDaily(Content, p, "mountain-rescue", [], [], T0));
        Assert.Equal("not_offered", ex.Code);
    }

    [Fact]
    public void Guardian_runs_one_mission_at_a_time()
    {
        var p = NewPlayer();
        var offers = Offers(p, T0);
        var first = MissionBoard.StartDaily(Content, p, offers[0].Id, [], [], T0);

        var ex = Assert.Throws<GameRuleException>(() =>
            MissionBoard.StartDaily(Content, p, offers[1].Id, [first], [first], T0.AddSeconds(10)));
        Assert.Equal("guardian_busy", ex.Code);

        // once the first has finished the guardian is free again
        MissionBoard.StartDaily(Content, p, offers[1].Id, [first], [first], first.CompletesAt);
    }

    [Fact]
    public void Each_daily_runs_once_and_three_per_day()
    {
        var p = NewPlayer();
        var offers = Offers(p, T0);
        var done = new List<MissionRun>();
        var now = T0;
        foreach (var m in offers)
        {
            var run = MissionBoard.StartDaily(Content, p, m.Id, done, done, now);
            done.Add(run);
            now = run.CompletesAt;
        }

        var again = Assert.Throws<GameRuleException>(() => MissionBoard.StartDaily(Content, p, offers[0].Id, done, done, now));
        Assert.Equal("already_done", again.Code);

        // offers still list today's three (all done), nothing new
        Assert.Equal(offers.Select(o => o.Id), Offers(p, now, done).Select(o => o.Id));

        // next day: fresh offers, nothing counted yet
        var tomorrow = MissionBoard.NextReset(now, Content.Rules.DailySolo);
        var fresh = Offers(p, tomorrow);
        MissionBoard.StartDaily(Content, p, fresh[0].Id, [], done, tomorrow);
    }

    // --- claim ---------------------------------------------------------------

    private static (PlayerSanctuary P, MissionRun Run, MissionDef Def) StartedDaily(string? preferType = null)
    {
        var p = NewPlayer();
        var offers = Offers(p, T0);
        var def = offers.FirstOrDefault(m => preferType is null || m.Type.ToString() == preferType) ?? offers[0];
        return (p, MissionBoard.StartDaily(Content, p, def.Id, [], [], T0), def);
    }

    [Fact]
    public void Cannot_claim_before_the_mission_finishes()
    {
        var (p, run, _) = StartedDaily();
        var ex = Assert.Throws<GameRuleException>(() => MissionBoard.Claim(Content, run, p, run.CompletesAt.AddSeconds(-1)));
        Assert.Equal("not_finished", ex.Code);
    }

    [Fact]
    public void Daily_claim_pays_both_owner_and_runner_shares_once()
    {
        var (p, run, def) = StartedDaily();
        var partsBefore = p.Wallet.GearParts;

        var result = MissionBoard.Claim(Content, run, p, run.CompletesAt);

        Assert.NotEmpty(result.OwnerResources);
        Assert.True(result.RunnerResources[ResourceType.GearParts] > 0);
        Assert.Equal(partsBefore + result.RunnerResources[ResourceType.GearParts], p.Wallet.GearParts);
        Assert.True(run.IsFullyClaimed);

        var again = Assert.Throws<GameRuleException>(() => MissionBoard.Claim(Content, run, p, run.CompletesAt));
        Assert.Equal("already_claimed", again.Code);
    }

    [Fact]
    public void Rescued_animals_join_the_waiting_list()
    {
        // Find a player/day whose offers include a rescue; creek-cleanup / woodland-patrol are HQ 1 rescues.
        for (var i = 0; i < 50; i++)
        {
            var (p, run, def) = StartedDaily("Rescue");
            if (def.Type != MissionType.Rescue) continue;
            for (var tries = 0; tries < 20; tries++)
            {
                // re-seed until an animal drops (chance is 70-85%)
                run.Seed = tries;
                run.OwnerClaimedAt = null;
                run.Runners[0].ClaimedAt = null;
                var result = MissionBoard.Claim(Content, run, p, run.CompletesAt);
                if (result.Animals.Count == 0) continue;
                Assert.All(result.Animals, a => Assert.Equal(Sanctuary.Domain.Animals.AnimalStatus.Waiting, a.Status));
                Assert.Contains(result.Animals[0], p.Animals);
                return;
            }
        }
        Assert.Fail("No rescue produced an animal.");
    }

    [Fact]
    public void Someone_elses_run_cannot_be_claimed()
    {
        var (_, run, _) = StartedDaily();
        var stranger = NewPlayer();
        var ex = Assert.Throws<GameRuleException>(() => MissionBoard.Claim(Content, run, stranger, run.CompletesAt));
        Assert.Equal("unknown_run", ex.Code);
    }

    [Fact]
    public void Queue_runs_pay_owner_and_runners_separately()
    {
        // Shape for Phase 4: owner gets materials, each runner gets character rewards.
        var owner = NewPlayer();
        var viewer = NewPlayer();
        var def = Content.Missions["creek-cleanup"];
        var run = new MissionRun
        {
            Id = Guid.NewGuid(), OwnerPlayerId = owner.PlayerId, MissionId = def.Id, Source = MissionSource.Queue,
            StartedAt = T0, CompletesAt = T0.AddSeconds(def.DurationSeconds), TeamPower = 16, Seed = 7,
        };
        run.Runners.Add(new MissionRunner { MissionRunId = run.Id, PlayerId = viewer.PlayerId, Power = 16 });

        var ownerResult = MissionBoard.Claim(Content, run, owner, run.CompletesAt);
        Assert.NotEmpty(ownerResult.OwnerResources);
        Assert.Empty(ownerResult.RunnerResources);

        var viewerResult = MissionBoard.Claim(Content, run, viewer, run.CompletesAt);
        Assert.Empty(viewerResult.OwnerResources);
        Assert.NotEmpty(viewerResult.RunnerResources);
        Assert.Empty(viewer.Animals);
        Assert.True(run.IsFullyClaimed);
    }

    [Fact]
    public void Full_storehouse_reports_overflow()
    {
        var (p, run, def) = StartedDaily("Gather");
        p.Grant(new Dictionary<ResourceType, int> { [ResourceType.Supplies] = 1000, [ResourceType.Food] = 1000, [ResourceType.Medicine] = 1000 });
        var result = MissionBoard.Claim(Content, run, p, run.CompletesAt);
        var cappedRewards = def.OwnerRewards.Resources.Keys.Where(Content.Rules.CappedResources.Contains).ToList();
        if (cappedRewards.Count > 0) Assert.NotEmpty(result.Overflow);
        Assert.Equal(500, p.Wallet.Supplies);
    }
}
