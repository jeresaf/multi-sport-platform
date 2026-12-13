namespace SportsPlatform.Modules.Competitions.Domain.Competitions;

/// <summary>
/// The competition state machine as built (S09 D2, Q76): <c>ACTIVE ⇄ INACTIVE</c>, <c>ACTIVE | INACTIVE → ARCHIVED</c>,
/// and <c>ARCHIVED → INACTIVE</c> (unarchive). Every change needs a reason (owner, S09-T1a plan). An unarchived
/// competition comes back <c>INACTIVE</c>, so it takes no new edition until someone makes it active.
/// </summary>
public static class CompetitionTransitions
{
    /// <summary>Whether a competition may move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static bool IsAllowed(CompetitionStatus from, CompetitionStatus to) =>
        (from, to) switch
        {
            (CompetitionStatus.Active, CompetitionStatus.Inactive or CompetitionStatus.Archived) => true,
            (CompetitionStatus.Inactive, CompetitionStatus.Active or CompetitionStatus.Archived) => true,
            (CompetitionStatus.Archived, CompetitionStatus.Inactive) => true,
            _ => false,
        };
}
