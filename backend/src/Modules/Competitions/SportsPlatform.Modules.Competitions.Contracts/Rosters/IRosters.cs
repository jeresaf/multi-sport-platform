namespace SportsPlatform.Modules.Competitions.Contracts.Rosters;

/// <summary>
/// An entrant's roster as other modules read it (S09 D17, T4c), for S11's lineups. Under the scope's tenant; checks no
/// action (the caller checks its own).
/// </summary>
public interface IRosters
{
    /// <summary>
    /// <paramref name="teamId"/>'s roster in <paramref name="editionId"/>, with the entries active on
    /// <paramref name="onDate"/> (added on or before it and not removed on or before it), each with its latest stored
    /// eligibility (evaluations are judged on the roster's day) and any override judged on that day; null when the team
    /// has no roster in the edition.
    /// </summary>
    Task<RosterView?> GetRosterAsync(Guid editionId, Guid teamId, DateOnly onDate, CancellationToken cancellationToken);
}

/// <summary>A roster: its ID, registration, status and the entries active on the day asked for, by shirt number.</summary>
public sealed record RosterView(
    Guid RosterId,
    Guid EditionId,
    Guid TeamId,
    Guid RegistrationId,
    RosterState Status,
    IReadOnlyList<RosterMemberView> Entries);

/// <summary>An active entry: the person, the roster's shirt number and position, and the entry's eligibility.</summary>
public sealed record RosterMemberView(
    Guid EntryId,
    Guid PersonId,
    string? ShirtNumber,
    string? Position,
    RosterEligibilityState Eligibility);

/// <summary>A roster's status (docs/domain/state-machines.md, Roster).</summary>
public enum RosterState
{
    Draft,
    Submitted,
    Approved,
    Locked,
    Reopened,
}

/// <summary>
/// An entry's eligibility (S09 D11): its latest evaluation's result, <see cref="Overridden"/> while an override holds on the
/// day asked for, or <see cref="NotEvaluated"/>. Lineups refuse <see cref="Ineligible"/>.
/// </summary>
public enum RosterEligibilityState
{
    Eligible,
    Conditional,
    Ineligible,
    Overridden,
    NotEvaluated,
}
