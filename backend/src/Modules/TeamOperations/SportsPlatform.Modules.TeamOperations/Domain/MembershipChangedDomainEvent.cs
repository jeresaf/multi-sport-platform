using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.TeamOperations.Domain;

/// <summary>
/// A player membership or staff assignment changed (S08 D16), with its state after the change: raised by the aggregate,
/// published as <c>TeamMembershipChanged.V1</c> in the same transaction.
/// </summary>
public sealed record MembershipChangedDomainEvent(
    Guid MembershipId,
    MembershipKind Kind,
    Guid TeamId,
    Guid PersonId,
    string Variant,
    MembershipStatus Status,
    DateOnly StartDate,
    DateOnly? EndDate,
    MembershipChange Change) : IDomainEvent;
