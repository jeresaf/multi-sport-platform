namespace SportsPlatform.Modules.Competitions.Domain.Registrations;

/// <summary>
/// A registration's stored states (S09 D8; docs/domain/state-machines.md, Registration). An <b>entrant</b> is an
/// <see cref="Approved"/> registration.
/// </summary>
public enum RegistrationStatus
{
    Draft,
    Submitted,
    Approved,
    Rejected,
    Waitlisted,
    Withdrawn,
    Disqualified,
}

/// <summary>How a registration began (S09 D8): entered by the competition, or applied for by the team.</summary>
public enum RegistrationSource
{
    Direct,
    Applied,
}
