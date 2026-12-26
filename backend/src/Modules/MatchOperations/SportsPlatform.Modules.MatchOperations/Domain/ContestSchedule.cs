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
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        // The larger offset is the clocks' first pass.
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        var startsAt = new DateTimeOffset(local, offset).ToUniversalTime();
        return new ContestSchedule(startsAt, timeZone, date, startsAt + duration);
    }

    /// <summary>The clock time of <paramref name="instant"/> in <paramref name="timeZone"/>.</summary>
    public static TimeOnly LocalTimeOf(DateTimeOffset instant, string timeZone) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(timeZone)).DateTime);
}
