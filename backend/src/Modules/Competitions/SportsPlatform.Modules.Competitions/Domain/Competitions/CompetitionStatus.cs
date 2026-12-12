namespace SportsPlatform.Modules.Competitions.Domain.Competitions;

/// <summary>
/// A competition's status as built (S09 D2; docs/domain/state-machines.md, Competitions): created <c>ACTIVE</c> (the
/// canonical machine's <c>DRAFT</c> isn't built, Q76).
/// </summary>
public enum CompetitionStatus
{
    Active,
    Inactive,
    Archived,
}
