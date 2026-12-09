namespace SportsPlatform.Modules.TeamOperations.Contracts.Members;

/// <summary>Which kind of team membership: a player's membership or a staff assignment (S08 D16).</summary>
public enum MembershipKind
{
    Player,
    Staff,
}

/// <summary>
/// A player membership's or staff assignment's stored states (docs/domain/state-machines.md, Team Operations; S08 D5).
/// A suspended member is still a member on the membership's days.
/// </summary>
public enum MembershipStatus
{
    Active,
    Suspended,
    Ended,
}

/// <summary>
/// What happened to a membership (S08 D16). <see cref="Voided"/>: it was ended as added in error (Q68, Q70; owner,
/// S08-T4 plan), open or already ended, and makes no one a member on any day from then on.
/// </summary>
public enum MembershipChange
{
    Created,
    Updated,
    Suspended,
    Reinstated,
    Ended,
    Voided,
}
