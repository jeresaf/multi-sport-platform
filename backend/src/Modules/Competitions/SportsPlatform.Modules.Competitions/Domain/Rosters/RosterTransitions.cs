namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>
/// The roster state machine as S09 builds it (D9, state-machines.md): <c>DRAFT → SUBMITTED → APPROVED → LOCKED</c>,
/// <c>SUBMITTED → DRAFT</c> (return), <c>LOCKED → REOPENED</c> (reason) <c>→ SUBMITTED</c>. Submitting goes on to
/// <c>APPROVED</c> when the rules don't require approval. Entries change only in <c>DRAFT</c> and <c>REOPENED</c>.
/// </summary>
public static class RosterTransitions
{
    /// <summary>Whether a roster may move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static bool IsAllowed(RosterStatus from, RosterStatus to) =>
        (from, to) switch
        {
            (RosterStatus.Draft or RosterStatus.Reopened, RosterStatus.Submitted) => true,
            (RosterStatus.Submitted, RosterStatus.Approved or RosterStatus.Draft) => true,
            (RosterStatus.Approved, RosterStatus.Locked) => true,
            (RosterStatus.Locked, RosterStatus.Reopened) => true,
            _ => false,
        };

    /// <summary>Whether a roster in <paramref name="status"/> takes entry changes (add, update, remove).</summary>
    public static bool TakesEntryChanges(RosterStatus status) => status is RosterStatus.Draft or RosterStatus.Reopened;
}
