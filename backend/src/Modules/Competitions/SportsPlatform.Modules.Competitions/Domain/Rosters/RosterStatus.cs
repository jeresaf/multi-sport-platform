namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>A roster's status (S09 D9, state-machines.md "Roster").</summary>
public enum RosterStatus
{
    Draft,
    Submitted,
    Approved,
    Locked,
    Reopened,
}

/// <summary>
/// A roster entry's status (S09 D9): <c>ACTIVE</c> or <c>REMOVED</c> (with the day and a reason). <c>TRANSFERRED_OUT</c>
/// comes with transfers (S24).
/// </summary>
public enum RosterEntryStatus
{
    Active,
    Removed,
}
