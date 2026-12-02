using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>
/// The Team Operations module's actions; exported to docs/generated/actions.md by the CLI. Every one is scopable by
/// <c>TEAM</c> as well as the tenant (S08 D13): S08-T3 carries the team's scope in requests and grants them to
/// <c>TEAM_MANAGER</c> (Q65).
/// </summary>
public static class TeamOperationsActions
{
    public static readonly ActionDefinition PlayerMembershipRead = new(
        "player_membership.read",
        "View a team's players, past and present: each one's dates, position, shirt number, loan flag and status, with its status history and end reason.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        availableWhenReadOnly: true);

    /// <summary>
    /// A conflict answers the person's membership in another team (S08 D6), and the created membership is answered as
    /// <c>player_membership.read</c> does: both reads are granted with it.
    /// </summary>
    public static readonly ActionDefinition PlayerMembershipCreate = new(
        "player_membership.create",
        "Add a player to a team, now or as a past membership; when the person already plays for another team in the sport, end that membership in the same step (a move).",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["player_membership.read", "team.read"]);

    /// <summary>The changed membership is answered as <c>player_membership.read</c> does: the reads are granted with it.</summary>
    public static readonly ActionDefinition PlayerMembershipSuspend = new(
        "player_membership.suspend",
        "Suspend a player's membership, with a reason: the player stays a member, keeps the shirt number and still counts in the membership rules.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["player_membership.read", "team.read"]);

    public static readonly ActionDefinition PlayerMembershipReinstate = new(
        "player_membership.reinstate",
        "Reinstate a suspended player's membership, with an optional reason.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["player_membership.read", "team.read"]);

    public static readonly ActionDefinition PlayerMembershipEnd = new(
        "player_membership.end",
        "End a player's membership on a day up to today, with an end reason and an optional note; it stays in the team's and the person's history.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["player_membership.read", "team.read"]);
}
