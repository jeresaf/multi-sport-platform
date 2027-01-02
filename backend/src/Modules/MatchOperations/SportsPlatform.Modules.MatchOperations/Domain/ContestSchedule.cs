namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// When a contest is planned (S10 D8, D9): its start as an instant, the IANA time zone it is local to with the start's day
/// there, and when it should be over.
/// </summary>
public sealed record ContestSchedule
{
    private ContestSchedule(DateTimeOffset startsAt, string timeZone, DateOnly localDate, DateTimeOffset plannedEndAt)
    {
        StartsAt = startsAt;
        TimeZone = timeZone;
        LocalDate = localDate;
        PlannedEndAt = plannedEndAt;
    }

    public DateTimeOffset StartsAt { get; }

    public string TimeZone { get; }

    public DateOnly LocalDate { get; }

    public DateTimeOffset PlannedEndAt { get; }

    /// <summary>A schedule <see cref="At"/> gave, as a contest keeps it.</summary>
    internal static ContestSchedule Stored(DateTimeOffset startsAt, string timeZone, DateOnly localDate, DateTimeOffset plannedEndAt) =>
        new(startsAt, timeZone, localDate, plannedEndAt);

    /// <summary>
    /// The schedule of a contest starting on <paramref name="date"/> at <paramref name="time"/> by the clocks of
    /// <paramref name="timeZone"/>, or null when they skip that time that day (or no instant can be stored for it). A time
    /// they show twice is the earlier instant.
    /// </summary>
    public static ContestSchedule? At(DateOnly date, TimeOnly time, string timeZone, TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);

        // The first and last years leave no room for an offset or a duration.
        if (date.Year == DateOnly.MinValue.Year || date.Year == DateOnly.MaxValue.Year)
        {
            return null;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var local = date.ToDateTime(time);

        // Each offset in use around that time, tried back: an instant counts when the clocks show the time then. .NET's own
        // IsInvalidTime misses a skipped time in the zones whose rule changes that year (America/Vancouver, 2026).
        DateTimeOffset[] shown =
        [
            .. new[] { local.AddDays(-1), local, local.AddDays(1) }
                .Select(zone.GetUtcOffset)
                .Distinct()
                .Select(offset => new DateTimeOffset(local, offset).ToUniversalTime())
                .Where(instant => TimeZoneInfo.ConvertTime(instant, zone).DateTime == local),
        ];
        if (shown.Length == 0)
        {
            return null;
        }

        var startsAt = shown.Min();
        return new ContestSchedule(startsAt, timeZone, date, startsAt + duration);
    }

    /// <summary>The clock time of <paramref name="instant"/> in <paramref name="timeZone"/>.</summary>
    public static TimeOnly LocalTimeOf(DateTimeOffset instant, string timeZone) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(timeZone)).DateTime);
}
