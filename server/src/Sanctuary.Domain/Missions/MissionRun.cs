namespace Sanctuary.Domain.Missions;

public enum MissionSource
{
    /// <summary>A player's own Daily Solo Mission: they are both owner and runner.</summary>
    DailySolo,
    /// <summary>Run by Twitch viewers for a streamer's sanctuary (Phase 4).</summary>
    Queue,
}

/// <summary>
/// One mission in progress (or finished) for one sanctuary. Real time: nothing happens until
/// someone claims after <see cref="CompletesAt"/>; rewards are rolled at claim time from a
/// seed fixed at start, so a retried claim can never re-roll a better result.
/// </summary>
public sealed class MissionRun
{
    public Guid Id { get; set; }
    public Guid OwnerPlayerId { get; set; }
    public string MissionId { get; set; } = "";
    public MissionSource Source { get; set; }
    /// <summary>For Daily Solo Missions: which daily period it counted against.</summary>
    public DateOnly? DayKey { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset CompletesAt { get; set; }
    /// <summary>Combined power of the runners when it started.</summary>
    public int TeamPower { get; set; }
    public int Seed { get; set; }
    public DateTimeOffset? OwnerClaimedAt { get; set; }

    public List<MissionRunner> Runners { get; set; } = [];

    public bool IsComplete(DateTimeOffset now) => now >= CompletesAt;

    public bool IsFullyClaimed => OwnerClaimedAt is not null && Runners.All(r => r.ClaimedAt is not null);
}

/// <summary>A player who ran a mission (up to 3 for queue missions; the owner for dailies).</summary>
public sealed class MissionRunner
{
    public Guid MissionRunId { get; set; }
    public Guid PlayerId { get; set; }
    public int Power { get; set; }
    public DateTimeOffset? ClaimedAt { get; set; }
}
