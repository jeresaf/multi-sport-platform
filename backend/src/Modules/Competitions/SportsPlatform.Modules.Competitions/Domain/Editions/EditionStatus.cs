namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// An edition's status as S09 builds it (S09 D4, docs/domain/state-machines.md "Edition"). <c>COMPLETED</c>,
/// <c>CLOSED</c> and <c>ARCHIVED</c> need results and come with S13. Every status but <see cref="Cancelled"/> takes a
/// place of <c>MAX_ACTIVE_EDITIONS</c>.
/// </summary>
public enum EditionStatus
{
    Draft,
    RegistrationOpen,
    RegistrationClosed,
    InProgress,
    Cancelled,
}

/// <summary>How teams enter an edition (S09 D3): they apply while registration is open, or the competition enters them.</summary>
public enum EditionEntryMode
{
    Registration,
    Direct,
}
