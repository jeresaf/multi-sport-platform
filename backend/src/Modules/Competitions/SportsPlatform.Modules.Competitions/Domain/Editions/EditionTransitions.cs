namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// The edition state machine as S09 builds it (S09 D4, docs/domain/state-machines.md "Edition"): <c>DRAFT →
/// REGISTRATION_OPEN → REGISTRATION_CLOSED</c>, <c>DRAFT | REGISTRATION_CLOSED → IN_PROGRESS</c> (start, S09-T5b), and
/// <c>DRAFT | REGISTRATION_OPEN | REGISTRATION_CLOSED | IN_PROGRESS → CANCELLED</c>. <c>COMPLETED</c>, <c>CLOSED</c>,
/// <c>ARCHIVED</c> and reopening need results (S13).
/// </summary>
public static class EditionTransitions
{
    /// <summary>Whether an edition may move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static bool IsAllowed(EditionStatus from, EditionStatus to) =>
        (from, to) switch
        {
            (EditionStatus.Draft, EditionStatus.RegistrationOpen) => true,
            (EditionStatus.RegistrationOpen, EditionStatus.RegistrationClosed) => true,
            (EditionStatus.Draft or EditionStatus.RegistrationClosed, EditionStatus.InProgress) => true,
            (EditionStatus.Draft or EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed or EditionStatus.InProgress,
                EditionStatus.Cancelled) => true,
            _ => false,
        };

    /// <summary>Whether an edition in <paramref name="status"/> takes an amendment of its frozen rules (S09 D7).</summary>
    public static bool TakesAmendments(EditionStatus status) =>
        status is EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed or EditionStatus.InProgress;
}
