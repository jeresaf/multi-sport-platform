using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>What is looked at before a contest starts (S11 D10): the first two always, the others when the rules name them.</summary>
public enum ContestCheck
{
    ParticipantsConfirmed,
    EditionInProgress,
    LineupsApproved,
    OfficialsMinimum,
    VenueSet,
}

/// <summary>
/// One check a manager let a contest start without (<c>operations.contest_readiness_overrides</c>, append-only, tenant-owned,
/// S11 D11). It covers the check whatever fails it, for one schedule version: a reschedule ends it, and nothing withdraws it.
/// </summary>
public sealed class ContestReadinessOverride : Entity, ITenantOwned
{
    private ContestReadinessOverride()
    {
    }

    private ContestReadinessOverride(Guid contestId, int scheduleVersion, ContestCheck check, string reason, ICurrentActor actor, DateTimeOffset now)
        : base(NewId())
    {
        ContestId = contestId;
        ScheduleVersion = scheduleVersion;
        Check = check;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = now;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    public int ScheduleVersion { get; private set; }

    public ContestCheck Check { get; private set; }

    /// <summary>For the organisation only; kept permanently: never personal data.</summary>
    public string Reason { get; private set; } = string.Empty;

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>For the contest's current schedule. The use case refuses a check that doesn't fail or can't be overridden first.</summary>
    public static ContestReadinessOverride Create(Contest contest, ContestCheck check, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!contest.CanStart || contest.ScheduleVersion is not { } version || !CanOverride(check))
        {
            throw new InvalidOperationException($"{check} isn't overridden for a contest that is {contest.Status}.");
        }

        return new ContestReadinessOverride(contest.Id, version, check, reason.Trim(), actor, now);
    }

    /// <summary>Without two teams or a running edition there is nothing to start (Q93).</summary>
    public static bool CanOverride(ContestCheck check) => check is not (ContestCheck.ParticipantsConfirmed or ContestCheck.EditionInProgress);
}
