using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>What a contest's planned start says of it now (S11 D2, D23): derived for each answer, never stored (ADR-0007).</summary>
public static class ContestTiming
{
    /// <summary>How long after its planned start a contest that hasn't started is late (S11 D2).</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(15);

    /// <summary>It hasn't started and does so within <paramref name="window"/>: from the window's first instant until the planned start.</summary>
    public static bool IsStartingSoon(ContestStatus status, DateTimeOffset? startsAt, DateTimeOffset now, TimeSpan window) =>
        status == ContestStatus.NotStarted && startsAt > now && startsAt - now <= window;

    /// <summary>It hasn't started more than <see cref="LateAfter"/> after its planned start; a delayed one says so by its status.</summary>
    public static bool IsLate(ContestStatus status, DateTimeOffset? startsAt, DateTimeOffset now) =>
        status == ContestStatus.NotStarted && now - startsAt > LateAfter;
}
