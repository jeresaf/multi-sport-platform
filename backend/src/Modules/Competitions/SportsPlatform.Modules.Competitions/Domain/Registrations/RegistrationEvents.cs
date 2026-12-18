using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Registrations;

/// <summary>A registration became an entrant (S09 D8): approved, or entered directly. Published as <c>RegistrationApproved.V1</c>.</summary>
public sealed record RegistrationBecameEntrant(
    Guid RegistrationId, Guid EditionId, Guid CompetitionId, Guid TeamId, DateTimeOffset ApprovedAt) : IDomainEvent;

/// <summary>An entrant was withdrawn or disqualified (S09 D8). Published as <c>EntrantRemoved.V1</c>.</summary>
public sealed record RegistrationEntrantRemoved(
    Guid RegistrationId, Guid EditionId, Guid CompetitionId, Guid TeamId, RegistrationStatus Status, DateTimeOffset RemovedAt) : IDomainEvent;
