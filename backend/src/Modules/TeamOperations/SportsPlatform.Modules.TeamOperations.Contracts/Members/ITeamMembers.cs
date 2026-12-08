namespace SportsPlatform.Modules.TeamOperations.Contracts.Members;

/// <summary>
/// A player's membership of a team (S08 D16): the dates are days in the tenant's calendar, <c>EndDate</c> the last day as
/// a member (null while open); the position is a code of the variant's definition.
/// </summary>
public sealed record TeamPlayer(
    Guid MembershipId,
    Guid TeamId,
    Guid PersonId,
    string Variant,
    MembershipStatus Status,
    DateOnly StartDate,
    DateOnly? EndDate,
    string? Position,
    string? ShirtNumber,
    bool IsLoan);

/// <summary>A person's staff assignment in a team (S08 D16): the role is a <c>staff_roles</c> code of the variant's definition.</summary>
public sealed record TeamStaffMember(
    Guid AssignmentId,
    Guid TeamId,
    Guid PersonId,
    string Variant,
    string Role,
    MembershipStatus Status,
    DateOnly StartDate,
    DateOnly? EndDate);

/// <summary>A person's player memberships and staff assignments in every team, newest first (by start date).</summary>
public sealed record PersonTeamHistory(Guid PersonId, IReadOnlyList<TeamPlayer> Players, IReadOnlyList<TeamStaffMember> Staff);

/// <summary>
/// Who plays and works for the teams of the scope's tenant (S08 D16), for modules that build on memberships (S09's
/// rosters). Call it after the scope's tenant is set. The caller checks its own action; these reads check none and are
/// not audited. Memberships ended as added in error (Q68) are left out everywhere: they made no one a member.
/// </summary>
public interface ITeamMembers
{
    /// <summary>
    /// The team's players on <paramref name="onDate"/> (a day in the tenant's calendar): start date on or before the day
    /// and no end date or one on or after it, whatever their status (a suspended member is a member). Sorted by shirt
    /// number as a number (without one last), then by start date. Empty for an unknown team or another tenant's.
    /// </summary>
    Task<IReadOnlyList<TeamPlayer>> GetPlayersAsync(Guid teamId, DateOnly onDate, CancellationToken cancellationToken);

    /// <summary>
    /// The team's staff on <paramref name="onDate"/>, as <see cref="GetPlayersAsync"/>; sorted by role code, then start
    /// date. A screen that shows roles in the definition's order (as the admin list does) sorts them itself (review #154 R7).
    /// </summary>
    Task<IReadOnlyList<TeamStaffMember>> GetStaffAsync(Guid teamId, DateOnly onDate, CancellationToken cancellationToken);

    /// <summary>
    /// The person's memberships and assignments in every team of the tenant, open and ended, newest first. Empty lists
    /// for an unknown person or another tenant's.
    /// </summary>
    Task<PersonTeamHistory> GetHistoryAsync(Guid personId, CancellationToken cancellationToken);
}
