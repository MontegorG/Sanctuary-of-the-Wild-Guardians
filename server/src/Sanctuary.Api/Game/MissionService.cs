using Microsoft.EntityFrameworkCore;
using Sanctuary.Data;
using Sanctuary.Domain;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Missions;

namespace Sanctuary.Api.Game;

/// <summary>Daily Solo Missions: list today's board, start one, claim rewards.</summary>
public sealed class MissionService(SanctuaryDbContext db, SanctuaryService sanctuaries, GameContent content)
{
    public sealed record Board(PlayerSanctuary Sanctuary, List<MissionDef> Offers, List<MissionRun> Today, List<MissionRun> Open, DateOnly Day);

    public async Task<Board> LoadBoardAsync(Guid playerId, CancellationToken ct)
    {
        var sanctuary = await sanctuaries.LoadAsync(playerId, ct);
        return await BoardForAsync(sanctuary, ct);
    }

    public async Task<(Board Board, MissionRun Run)> StartDailyAsync(Guid playerId, string missionId, CancellationToken ct)
    {
        var sanctuary = await sanctuaries.LoadAsync(playerId, ct);
        var board = await BoardForAsync(sanctuary, ct);
        var run = MissionBoard.StartDaily(content, sanctuary, missionId, board.Today, board.Open, sanctuaries.Now);
        db.MissionRuns.Add(run);
        await sanctuaries.SaveAsync(sanctuary, ct);
        return (await BoardForAsync(sanctuary, ct), run);
    }

    public async Task<(Board Board, ClaimResult Result)> ClaimAsync(Guid playerId, Guid runId, CancellationToken ct)
    {
        var sanctuary = await sanctuaries.LoadAsync(playerId, ct);
        var run = await db.MissionRuns.Include(r => r.Runners).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || (run.OwnerPlayerId != playerId && run.Runners.All(r => r.PlayerId != playerId)))
        {
            throw new GameRuleException("unknown_run", "That mission isn't yours.");
        }

        var result = MissionBoard.Claim(content, run, sanctuary, sanctuaries.Now);
        db.Animals.AddRange(result.Animals);
        db.GearItems.AddRange(result.GearItems);
        await sanctuaries.SaveAsync(sanctuary, ct);
        return (await BoardForAsync(sanctuary, ct), result);
    }

    private async Task<Board> BoardForAsync(PlayerSanctuary sanctuary, CancellationToken ct)
    {
        var playerId = sanctuary.PlayerId;
        var now = sanctuaries.Now;
        var day = MissionBoard.DayKey(now, content.Rules.DailySolo);

        // Today's dailies, plus anything this player still has rewards to collect from (any day).
        var runs = await db.MissionRuns
            .Include(r => r.Runners)
            .Where(r =>
                (r.OwnerPlayerId == playerId && r.Source == MissionSource.DailySolo && r.DayKey == day)
                || (r.OwnerPlayerId == playerId && r.OwnerClaimedAt == null)
                || r.Runners.Any(x => x.PlayerId == playerId && x.ClaimedAt == null))
            .ToListAsync(ct);

        var today = runs.Where(r => r.OwnerPlayerId == playerId && r.Source == MissionSource.DailySolo && r.DayKey == day).ToList();
        var open = runs.Where(r => !IsDoneFor(r, playerId)).ToList();
        var offers = MissionBoard.DailyOffers(content, playerId, sanctuary.HeadquartersLevel, day, today);
        return new Board(sanctuary, offers, today, open, day);
    }

    private static bool IsDoneFor(MissionRun run, Guid playerId) =>
        (run.OwnerPlayerId != playerId || run.OwnerClaimedAt is not null)
        && run.Runners.Where(r => r.PlayerId == playerId).All(r => r.ClaimedAt is not null);
}
