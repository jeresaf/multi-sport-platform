using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Registrations;

/// <summary>
/// One row of a registration's status history (<c>competition.registration_status_changes</c>, append-only,
/// tenant-owned, S09 D8). <see cref="FromStatus"/> is null only on the row written when the registration is created. The
/// reason is free text kept permanently: never personal data.
/// </summary>
public sealed class RegistrationStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of a registration's history; the registration writes one with every status change.</summary>
    public RegistrationStatusChange(
        Guid registrationId,
        RegistrationStatus? fromStatus,
        RegistrationStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (registrationId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to a registration.", nameof(registrationId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        RegistrationId = registrationId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private RegistrationStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid RegistrationId { get; private set; }

    public RegistrationStatus? FromStatus { get; private set; }

    public RegistrationStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
