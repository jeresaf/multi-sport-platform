using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Competitions;

/// <summary>
/// One row of a competition's status history (<c>competition.competition_status_changes</c>, append-only, tenant-owned, S09 D2).
/// <see cref="FromStatus"/> is null only on the row written when the competition is created. The reason is free text kept
/// permanently: never personal data.
/// </summary>
public sealed class CompetitionStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of a competition's history; the competition writes one with every status change.</summary>
    public CompetitionStatusChange(
        Guid competitionId,
        CompetitionStatus? fromStatus,
        CompetitionStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (competitionId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to a competition.", nameof(competitionId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        CompetitionId = competitionId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private CompetitionStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid CompetitionId { get; private set; }

    public CompetitionStatus? FromStatus { get; private set; }

    public CompetitionStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
