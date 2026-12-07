namespace Sanctuary.Domain.Economy;

/// <summary>
/// Real-time timers. Nothing ticks on the server: each timed thing stores when it
/// started and when it completes, and is settled lazily when the player next asks.
/// That keeps timers correct across restarts and costs nothing while players are away.
/// </summary>
public readonly record struct GameTimer(DateTimeOffset StartedAt, DateTimeOffset CompletesAt)
{
    public static GameTimer Start(DateTimeOffset now, TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        return new GameTimer(now, now + duration);
    }

    public bool IsComplete(DateTimeOffset now) => now >= CompletesAt;

    public TimeSpan Remaining(DateTimeOffset now) =>
        IsComplete(now) ? TimeSpan.Zero : CompletesAt - now;

    /// <summary>0.0 at start, 1.0 when complete. For progress bars.</summary>
    public double Progress(DateTimeOffset now)
    {
        var total = (CompletesAt - StartedAt).TotalSeconds;
        if (total <= 0) return 1.0;
        return Math.Clamp((now - StartedAt).TotalSeconds / total, 0.0, 1.0);
    }

    /// <summary>Applies a percent speed bonus (20 = takes 20% less time), never below zero.</summary>
    public static TimeSpan WithSpeedBonus(TimeSpan baseDuration, int speedPercent) =>
        TimeSpan.FromSeconds(Math.Ceiling(baseDuration.TotalSeconds * Math.Max(0, 100 - speedPercent) / 100.0));
}
