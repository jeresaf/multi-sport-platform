namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>A contest to plan: its place in the stage and the venue it will be played at, if any.</summary>
public sealed record ContestToPlan(Guid ContestId, int RoundNumber, int Sequence, Guid? VenueId);

/// <summary>A kick-off another contest already has at a venue on a day, by the venue's clocks.</summary>
public readonly record struct TakenKickOff(Guid VenueId, DateOnly Date, TimeOnly Time);

/// <summary>A contest's planned local day and time.</summary>
public sealed record PlannedKickOff(Guid ContestId, DateOnly Date, TimeOnly Time, Guid? VenueId);

/// <summary>
/// The bulk plan's days and kick-offs (<c>fixture.schedule</c>, S10 D8): round <c>fromRound + n</c> is played on
/// <c>firstDate + n × intervalDays</c>. A pure function of its arguments.
/// </summary>
public static class RoundSchedulePlan
{
    /// <summary>
    /// Within a round, the contests at one venue take <paramref name="kickOffs"/> (ascending) in turn, in sequence order,
    /// skipping the ones <paramref name="taken"/> there that day; past the last they share it. Contests without a venue all
    /// take the first. Answers in round and sequence order.
    /// </summary>
    public static IReadOnlyList<PlannedKickOff> Of(
        IEnumerable<ContestToPlan> contests,
        int fromRound,
        DateOnly firstDate,
        int intervalDays,
        IReadOnlyList<TimeOnly> kickOffs,
        IReadOnlySet<TakenKickOff> taken)
    {
        ArgumentNullException.ThrowIfNull(contests);
        ArgumentNullException.ThrowIfNull(kickOffs);
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentOutOfRangeException.ThrowIfZero(kickOffs.Count);

        var free = new Dictionary<(Guid Venue, DateOnly Date), Queue<TimeOnly>>();
        return
        [
            .. contests.OrderBy(c => c.RoundNumber).ThenBy(c => c.Sequence).ThenBy(c => c.ContestId).Select(contest =>
            {
                var date = DateOf(contest.RoundNumber, fromRound, firstDate, intervalDays);
                return new PlannedKickOff(
                    contest.ContestId, date, contest.VenueId is { } venue ? NextAt(venue, date) : kickOffs[0], contest.VenueId);
            }),
        ];

        TimeOnly NextAt(Guid venue, DateOnly date)
        {
            if (!free.TryGetValue((venue, date), out var left))
            {
                free[(venue, date)] = left = new(kickOffs.Where(time => !taken.Contains(new(venue, date, time))));
            }

            return left.TryDequeue(out var next) ? next : kickOffs[^1];
        }
    }

    /// <summary>The day of a round.</summary>
    public static DateOnly DateOf(int roundNumber, int fromRound, DateOnly firstDate, int intervalDays) =>
        firstDate.AddDays((roundNumber - fromRound) * intervalDays);
}
