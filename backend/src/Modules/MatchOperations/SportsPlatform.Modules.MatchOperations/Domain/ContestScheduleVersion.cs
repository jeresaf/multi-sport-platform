using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// One version of a published contest's schedule (<c>operations.contest_schedule_versions</c>, append-only, tenant-owned,
/// S10 D13). Version 1 is written when the contest is published and has no reason; each reschedule adds the next with its
/// reason. The contest mirrors the current one.
/// </summary>
public sealed class ContestScheduleVersion : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;
    public const int PublicNoteMaxLength = 200;

    private ContestScheduleVersion()
    {
    }

    internal ContestScheduleVersion(
        Guid contestId, int version, ContestSchedule schedule, Guid? venueId, string? reason, string? publicNote, ICurrentActor actor, DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(actor);
        ContestId = contestId;
        Version = version;
        StartsAt = schedule.StartsAt;
        TimeZone = schedule.TimeZone;
        LocalDate = schedule.LocalDate;
        PlannedEndAt = schedule.PlannedEndAt;
        VenueId = venueId;
        Reason = reason;
        PublicNote = publicNote;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    /// <summary>From 1.</summary>
    public int Version { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public string TimeZone { get; private set; } = string.Empty;

    public DateOnly LocalDate { get; private set; }

    public DateTimeOffset PlannedEndAt { get; private set; }

    public Guid? VenueId { get; private set; }

    /// <summary>Why it was rescheduled, for the organisation only; null on version 1.</summary>
    public string? Reason { get; private set; }

    /// <summary>What fans may read of a reschedule.</summary>
    public string? PublicNote { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
