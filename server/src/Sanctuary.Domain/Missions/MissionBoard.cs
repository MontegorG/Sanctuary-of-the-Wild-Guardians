using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;

namespace Sanctuary.Domain.Missions;

public sealed record ClaimResult(
    Dictionary<ResourceType, int> OwnerResources,
    List<Animal> Animals,
    Dictionary<ResourceType, int> RunnerResources,
    List<GearItem> GearItems,
    Dictionary<ResourceType, int> Overflow); // resources lost because the Storehouse was full

/// <summary>Mission rules: which Daily Solo Missions are offered, starting them, and claiming rewards.</summary>
public static class MissionBoard
{
    /// <summary>
    /// The daily period <paramref name="now"/> falls in: days start at the reset hour, local time
    /// in the reset time zone (so a 4 AM Eastern reset stays at 4 AM through daylight saving).
    /// </summary>
    public static DateOnly DayKey(DateTimeOffset now, DailySoloRules rules)
    {
        var local = TimeZoneInfo.ConvertTime(now, Zone(rules));
        return DateOnly.FromDateTime(local.DateTime.AddHours(-rules.ResetHour));
    }

    public static DateTimeOffset NextReset(DateTimeOffset now, DailySoloRules rules)
    {
        var zone = Zone(rules);
        var localReset = DayKey(now, rules).AddDays(1).ToDateTime(new TimeOnly(rules.ResetHour, 0));
        // If the reset hour falls in a skipped daylight-saving hour, move it an hour later.
        if (zone.IsInvalidTime(localReset)) localReset = localReset.AddHours(1);
        return new DateTimeOffset(localReset, zone.GetUtcOffset(localReset)).ToUniversalTime();
    }

    private static TimeZoneInfo Zone(DailySoloRules rules) => TimeZoneInfo.FindSystemTimeZoneById(rules.ResetTimeZone);

    /// <summary>
    /// Today's Daily Solo Missions for a player: the ones already started today, topped up
    /// from a per-player, per-day shuffle of the missions their Headquarters allows.
    /// </summary>
    public static List<MissionDef> DailyOffers(
        GameContent content, Guid playerId, int headquartersLevel, DateOnly day, IEnumerable<MissionRun> todaysDailies)
    {
        var started = todaysDailies.OrderBy(r => r.StartedAt)
            .Select(r => content.Missions.GetValueOrDefault(r.MissionId))
            .OfType<MissionDef>()
            .ToList();
        var startedIds = started.Select(m => m.Id).ToHashSet();

        var random = new Random(StableSeed(playerId, day.DayNumber));
        // Shuffle the whole eligible set first, then skip started ones, so starting a mission
        // doesn't reshuffle the others.
        var pool = content.Missions.Values
            .Where(m => m.RequiresHeadquarters <= headquartersLevel)
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ToArray();
        random.Shuffle(pool);

        return started.Concat(pool.Where(m => !startedIds.Contains(m.Id))).Take(Math.Max(content.Rules.DailySolo.MissionsPerDay, started.Count)).ToList();
    }

    /// <summary>
    /// Starts one of today's Daily Solo Missions with the player's own guardian.
    /// <paramref name="todaysDailies"/>: the player's daily runs in today's period.
    /// <paramref name="activeRuns"/>: unfinished runs the player owns or is running.
    /// </summary>
    public static MissionRun StartDaily(
        GameContent content, PlayerSanctuary player, string missionId,
        IReadOnlyCollection<MissionRun> todaysDailies, IReadOnlyCollection<MissionRun> activeRuns, DateTimeOffset now)
    {
        var rules = content.Rules.DailySolo;
        var day = DayKey(now, rules);
        var offers = DailyOffers(content, player.PlayerId, player.HeadquartersLevel, day, todaysDailies);
        var def = offers.FirstOrDefault(m => m.Id == missionId)
                  ?? throw new GameRuleException("not_offered", "That mission isn't one of today's Daily Solo Missions.");

        if (todaysDailies.Any(r => r.MissionId == missionId))
        {
            throw new GameRuleException("already_done", $"You've already run {def.Name} today.");
        }
        if (todaysDailies.Count >= rules.MissionsPerDay)
        {
            throw new GameRuleException("dailies_used", "You've used today's Daily Solo Missions. New ones arrive at the daily reset.");
        }
        if (activeRuns.Any(r => !r.IsComplete(now) && r.Runners.Any(x => x.PlayerId == player.PlayerId)))
        {
            throw new GameRuleException("guardian_busy", "Your guardian is already out on a mission.");
        }
        if (activeRuns.Count(r => !r.IsComplete(now) && r.OwnerPlayerId == player.PlayerId) >= player.MissionSlots)
        {
            throw new GameRuleException("no_mission_slot", "Every mission slot is in use. Upgrade Headquarters for more.");
        }

        var run = new MissionRun
        {
            Id = Guid.NewGuid(),
            OwnerPlayerId = player.PlayerId,
            MissionId = def.Id,
            Source = MissionSource.DailySolo,
            DayKey = day,
            StartedAt = now,
            CompletesAt = GameTimer.Start(now, TimeSpan.FromSeconds(def.DurationSeconds)).CompletesAt,
            TeamPower = player.Guardian.Power,
            Seed = Random.Shared.Next(),
        };
        run.Runners.Add(new MissionRunner { MissionRunId = run.Id, PlayerId = player.PlayerId, Power = run.TeamPower });
        return run;
    }

    /// <summary>
    /// Claims whatever <paramref name="claimant"/> is owed from a finished run: the owner's share
    /// if they own it, the runner's share if they ran it (both, for a Daily Solo Mission).
    /// </summary>
    public static ClaimResult Claim(GameContent content, MissionRun run, PlayerSanctuary claimant, DateTimeOffset now)
    {
        var def = content.Missions.GetValueOrDefault(run.MissionId)
                  ?? throw new GameRuleException("unknown_mission", $"Mission '{run.MissionId}' no longer exists.");
        if (!run.IsComplete(now)) throw new GameRuleException("not_finished", $"{def.Name} hasn't finished yet.");

        var isOwner = run.OwnerPlayerId == claimant.PlayerId;
        var runner = run.Runners.FirstOrDefault(r => r.PlayerId == claimant.PlayerId);
        if (!isOwner && runner is null) throw new GameRuleException("unknown_run", "That mission isn't yours.");

        var ownerDue = isOwner && run.OwnerClaimedAt is null;
        var runnerDue = runner is { ClaimedAt: null };
        if (!ownerDue && !runnerDue) throw new GameRuleException("already_claimed", "You've already collected these rewards.");

        var powerFactor = MissionRewards.PowerFactor(run.TeamPower, def.RecommendedPower, content.Rules.MissionRewards);
        var result = new ClaimResult([], [], [], [], []);

        if (ownerDue)
        {
            var roll = MissionRewards.RollOwner(def, claimant.HeadquartersLevel, powerFactor, content.Rules.MissionRewards,
                MissionRewards.RandomFor(run, claimant.PlayerId, ownerShare: true));
            Merge(result.OwnerResources, Grant(claimant, roll.Resources, result.Overflow));
            var nameRandom = MissionRewards.RandomFor(run, run.Id, ownerShare: true);
            foreach (var speciesId in roll.SpeciesIds)
            {
                var animal = Animal.Rescue(claimant.PlayerId, content.Species[speciesId], nameRandom, now);
                claimant.AddAnimal(animal);
                result.Animals.Add(animal);
            }
            run.OwnerClaimedAt = now;
        }

        if (runnerDue)
        {
            var roll = MissionRewards.RollRunner(def, powerFactor,
                MissionRewards.RandomFor(run, claimant.PlayerId, ownerShare: false));
            Merge(result.RunnerResources, Grant(claimant, roll.Resources, result.Overflow));
            if (roll.GearId is { } gearId)
            {
                var item = GearItem.Create(claimant.PlayerId, gearId, now);
                claimant.Guardian.Add(item);
                result.GearItems.Add(item);
            }
            runner!.ClaimedAt = now;
        }

        return result;
    }

    private static Dictionary<ResourceType, int> Grant(
        PlayerSanctuary s, Dictionary<ResourceType, int> amounts, Dictionary<ResourceType, int> overflow)
    {
        var added = s.Grant(amounts);
        foreach (var (type, amount) in amounts)
        {
            var lost = amount - added.GetValueOrDefault(type);
            if (lost > 0) overflow[type] = overflow.GetValueOrDefault(type) + lost;
        }
        return added;
    }

    private static void Merge(Dictionary<ResourceType, int> into, Dictionary<ResourceType, int> add)
    {
        foreach (var (type, amount) in add) into[type] = into.GetValueOrDefault(type) + amount;
    }

    private static int StableSeed(Guid playerId, int day)
    {
        var bytes = playerId.ToByteArray();
        var hash = day;
        for (var i = 0; i < bytes.Length; i += 4) hash = unchecked(hash * 31 + BitConverter.ToInt32(bytes, i));
        return hash;
    }
}
