namespace SportsPlatform.Modules.Competitions.Contracts.Rosters;

/// <summary>
/// An entrant's roster as other modules read it (S09 D17, T4c), for S11's lineups. Under the scope's tenant; checks no
/// action (the caller checks its own). A team that withdrew and entered again has a roster per registration: each method
/// reads the one whose registration holds the place, or the newest when none does.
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

    /// <summary>
    /// Judges, on <paramref name="onDate"/> itself (a contest's local day), those of <paramref name="personIds"/> with an
    /// entry active on it in <paramref name="teamId"/>'s roster in <paramref name="editionId"/> (S11 D3): the same checks
    /// as the eligibility recheck, under the edition's current rules, on the memberships and consents as they are now, so a
    /// change since the last stored evaluation shows. An override that lasts to that day counts while the fresh result is
    /// the one it overrode. Stores nothing, so an override stops counting for good only at a stored evaluation. People
    /// without an active entry are left out; in no particular order; null when the team has no roster in the edition.
    /// </summary>
    Task<IReadOnlyList<RosterEligibilityCheck>?> CheckEligibilityAsync(
        Guid editionId, Guid teamId, IReadOnlyCollection<Guid> personIds, DateOnly onDate, CancellationToken cancellationToken);
}

/// <summary>
/// An entry's eligibility judged for a day, never <see cref="RosterEligibilityState.NotEvaluated"/>. Without the reasons,
/// which may be private (a minor's consent): the roster shows them to those who may read it.
/// </summary>
public sealed record RosterEligibilityCheck(Guid EntryId, Guid PersonId, RosterEligibilityState Eligibility);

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
