using Sanctuary.Domain.Content;
using Sanctuary.Domain.Missions;

namespace Sanctuary.Api.Game;

public sealed record RewardRangeDto(string Resource, int Min, int Max);

public sealed record DropChanceDto(int ChancePercent, int Rolls, List<string> Names);

public sealed record MissionInfoDto(
    string Id, string Name, string Description, string Type, int DurationSeconds, int RecommendedPower,
    // Owner ranges already include the Headquarters bonus (full power).
    List<RewardRangeDto> OwnerRewards, bool HasAnimals, DropChanceDto Animals,
    List<RewardRangeDto> RunnerRewards, bool HasGear, DropChanceDto Gear);

/// <summary>status: available, running, ready (finished, rewards waiting), claimed.</summary>
public sealed record DailyMissionDto(
    MissionInfoDto Mission, string Status, bool HasRun, Guid RunId, int SecondsRemaining, int TotalSeconds, int PowerPercent);

public sealed record MissionBoardDto(
    int DailiesPerDay, int DailiesUsed, int SecondsUntilReset, int GuardianPower, bool GuardianBusy,
    List<DailyMissionDto> Dailies,
    ResourcesDto Resources);

public sealed record AnimalArrivalDto(Guid Id, string SpeciesId, string SpeciesName, string Name);

public sealed record GearDropDto(Guid Id, string GearId, string Name, string Rarity);

public sealed record ClaimResponse(
    MissionBoardDto Board,
    ResourcesDto OwnerRewards,
    ResourcesDto RunnerRewards,
    ResourcesDto LostToFullStorage,
    List<AnimalArrivalDto> Animals,
    List<GearDropDto> Gear);

public sealed record StartMissionResponse(MissionBoardDto Board, Guid RunId);

public static class MissionDtoMapper
{
    public static MissionBoardDto Board(MissionService.Board b, GameContent content, DateTimeOffset now)
    {
        var rules = content.Rules;
        var guardianPower = b.Sanctuary.Guardian.Power;
        return new MissionBoardDto(
            rules.DailySolo.MissionsPerDay,
            b.Today.Count,
            Seconds(MissionBoard.NextReset(now, rules.DailySolo) - now),
            guardianPower,
            b.Open.Any(r => !r.IsComplete(now) && r.Runners.Any(x => x.PlayerId == b.Sanctuary.PlayerId)),
            b.Offers.Select(m => Daily(m, b, content, now, guardianPower)).ToList(),
            ResourcesDto.From(b.Sanctuary.Wallet.ToDictionary()));
    }

    private static DailyMissionDto Daily(MissionDef m, MissionService.Board b, GameContent content, DateTimeOffset now, int guardianPower)
    {
        var info = Info(m, content, b.Sanctuary.HeadquartersLevel);
        var run = b.Today.FirstOrDefault(r => r.MissionId == m.Id);
        var power = run?.TeamPower ?? guardianPower;
        var powerPercent = (int)Math.Round(MissionRewards.PowerFactor(power, m.RecommendedPower, content.Rules.MissionRewards) * 100);

        if (run is null) return new DailyMissionDto(info, "available", false, Guid.Empty, 0, m.DurationSeconds, powerPercent);

        var status = !run.IsComplete(now) ? "running" : run.IsFullyClaimed ? "claimed" : "ready";
        return new DailyMissionDto(info, status, true, run.Id, Seconds(run.CompletesAt - now),
            Seconds(run.CompletesAt - run.StartedAt), powerPercent);
    }

    public static MissionInfoDto Info(MissionDef m, GameContent content, int headquartersLevel)
    {
        var hq = MissionRewards.HeadquartersFactor(headquartersLevel, content.Rules.MissionRewards);
        var animals = m.OwnerRewards.Animals;
        var gear = m.RunnerRewards.Gear;
        return new MissionInfoDto(
            m.Id, m.Name, m.Description, m.Type.ToString().ToLowerInvariant(), m.DurationSeconds, m.RecommendedPower,
            Ranges(m.OwnerRewards.Resources, hq),
            animals is not null && m.OwnerRewards.AnimalRolls > 0,
            new DropChanceDto(animals?.ChancePercent ?? 0, m.OwnerRewards.AnimalRolls,
                animals?.Entries.Select(e => content.Species.GetValueOrDefault(e.Id)?.Name ?? e.Id).ToList() ?? []),
            Ranges(m.RunnerRewards.Resources, 1.0),
            gear is not null,
            new DropChanceDto(gear?.ChancePercent ?? 0, gear is null ? 0 : 1,
                gear?.Entries.Select(e => content.Gear.GetValueOrDefault(e.Id)?.Name ?? e.Id).ToList() ?? []));
    }

    public static ClaimResponse Claim(MissionService.Board board, ClaimResult r, GameContent content, DateTimeOffset now) => new(
        Board(board, content, now),
        ResourcesDto.From(r.OwnerResources),
        ResourcesDto.From(r.RunnerResources),
        ResourcesDto.From(r.Overflow),
        r.Animals.Select(a => new AnimalArrivalDto(a.Id, a.SpeciesId, content.Species[a.SpeciesId].Name, a.Name)).ToList(),
        r.GearItems.Select(g => new GearDropDto(g.Id, g.GearId, content.Gear[g.GearId].Name,
            content.Gear[g.GearId].Rarity.ToString().ToLowerInvariant())).ToList());

    private static List<RewardRangeDto> Ranges(Dictionary<ResourceType, RewardRange> ranges, double scale) =>
        ranges.OrderBy(r => r.Key).Select(r => new RewardRangeDto(
            JsonName(r.Key),
            (int)Math.Round(r.Value.Min * scale, MidpointRounding.AwayFromZero),
            (int)Math.Round(r.Value.Max * scale, MidpointRounding.AwayFromZero))).ToList();

    private static string JsonName(ResourceType t) => char.ToLowerInvariant(t.ToString()[0]) + t.ToString()[1..];

    private static int Seconds(TimeSpan span) => span <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(span.TotalSeconds);
}
