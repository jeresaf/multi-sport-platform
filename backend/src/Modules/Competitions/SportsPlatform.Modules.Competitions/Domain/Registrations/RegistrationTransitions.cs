using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Domain.Registrations;

/// <summary>
/// The registration state machine as S09 builds it (S09 D8, Q76): <c>DRAFT → SUBMITTED → APPROVED | REJECTED |
/// WAITLISTED</c>, <c>WAITLISTED → APPROVED</c>, <c>DRAFT | SUBMITTED | APPROVED | WAITLISTED → WITHDRAWN</c> and
/// <c>APPROVED → DISQUALIFIED</c>; a direct entry is created <c>APPROVED</c>. What the edition's status allows (S09-T3a
/// plan): a direct entry in <c>DRAFT</c>, <c>REGISTRATION_OPEN</c> and <c>REGISTRATION_CLOSED</c>; approving, rejecting
/// and waitlisting in <c>REGISTRATION_OPEN</c> and <c>REGISTRATION_CLOSED</c>; withdrawing and disqualifying in any
/// status but <c>CANCELLED</c>.
/// </summary>
public static class RegistrationTransitions
{
    /// <summary>Whether a registration may move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static bool IsAllowed(RegistrationStatus from, RegistrationStatus to) =>
        (from, to) switch
        {
            (RegistrationStatus.Draft, RegistrationStatus.Submitted) => true,
            (RegistrationStatus.Submitted, RegistrationStatus.Approved or RegistrationStatus.Rejected or RegistrationStatus.Waitlisted) => true,
            (RegistrationStatus.Waitlisted, RegistrationStatus.Approved) => true,
            (RegistrationStatus.Draft or RegistrationStatus.Submitted or RegistrationStatus.Approved or RegistrationStatus.Waitlisted,
                RegistrationStatus.Withdrawn) => true,
            (RegistrationStatus.Approved, RegistrationStatus.Disqualified) => true,
            _ => false,
        };

    /// <summary>Whether a registration in <paramref name="status"/> holds its team's place in the edition (one per team).</summary>
    public static bool HoldsPlace(RegistrationStatus status) =>
        status is not (RegistrationStatus.Withdrawn or RegistrationStatus.Rejected);

    /// <summary>Whether an edition in <paramref name="status"/> takes a direct entry.</summary>
    public static bool TakesDirectEntry(EditionStatus status) =>
        status is EditionStatus.Draft or EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed;

    /// <summary>Whether an edition in <paramref name="status"/> takes a decision: approve, reject, waitlist.</summary>
    public static bool TakesDecisions(EditionStatus status) =>
        status is EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed;

    /// <summary>Whether an edition in <paramref name="status"/> lets a registration be withdrawn or disqualified.</summary>
    public static bool TakesRemovals(EditionStatus status) => status != EditionStatus.Cancelled;
}
