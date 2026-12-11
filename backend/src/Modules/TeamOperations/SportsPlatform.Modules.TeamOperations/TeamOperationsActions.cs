using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>
/// The Team Operations module's actions; exported to docs/generated/actions.md by the CLI. Every membership and staff
/// action is scopable by <c>TEAM</c> as well as the tenant (S08 D13): S08-T3 carries the team's scope in requests and grants them
/// to <c>TEAM_MANAGER</c> (Q65). The team rules (D11) are the tenant's only.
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
        grantedWith: ["player_membership.candidates", "player_membership.read", "team.read"]);

    /// <summary>The create form's person search (S08 D17): granted with <c>player_membership.create</c>.</summary>
    public static readonly ActionDefinition PlayerMembershipCandidates = new(
        "player_membership.candidates",
        "Search the registry for people who could join a team as players: those with an athlete profile for the team's sport, each with their birth year and the teams they play for now.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team]);

    /// <summary>The changed membership is answered as <c>player_membership.read</c> does: the reads are granted with it.</summary>
    public static readonly ActionDefinition PlayerMembershipUpdate = new(
        "player_membership.update",
        "Correct an open membership's start date, position and shirt number; a changed value is checked as on create, and the values before the correction are kept in the audit trail.",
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

    public static readonly ActionDefinition StaffAssignmentRead = new(
        "staff_assignment.read",
        "View a team's staff, past and present: each assignment's role, dates and status, with its status history and end reason.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        availableWhenReadOnly: true);

    /// <summary>A clash answers the assignment in the way, and the created one is answered as <c>staff_assignment.read</c> does.</summary>
    public static readonly ActionDefinition StaffAssignmentCreate = new(
        "staff_assignment.create",
        "Add a person to a team's staff in a role of the sport, now or as a past assignment; the person needs a staff capability for the role.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["staff_assignment.candidates", "staff_assignment.read", "team.read"]);

    /// <summary>The create form's person search (S08 D17): granted with <c>staff_assignment.create</c>.</summary>
    public static readonly ActionDefinition StaffAssignmentCandidates = new(
        "staff_assignment.candidates",
        "Search the registry for people who could join a team's staff: those with a staff capability in the team's sport (and the role, when given), each with their birth year and the teams they work for now.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team]);

    public static readonly ActionDefinition StaffAssignmentSuspend = new(
        "staff_assignment.suspend",
        "Suspend a staff assignment, with a reason: the person keeps the role's days.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["staff_assignment.read", "team.read"]);

    public static readonly ActionDefinition StaffAssignmentReinstate = new(
        "staff_assignment.reinstate",
        "Reinstate a suspended staff assignment, with an optional reason.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["staff_assignment.read", "team.read"]);

    public static readonly ActionDefinition StaffAssignmentEnd = new(
        "staff_assignment.end",
        "End a staff assignment on a day up to today, with an end reason and an optional note; it stays in the team's and the person's history.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Team],
        grantedWith: ["staff_assignment.read", "team.read"]);

    public static readonly ActionDefinition TeamPolicyRead = new(
        "team_policy.read",
        "View the tenant's team rules: whether a person may play for more than one team in a sport at a time, and whether a shirt number another member of the team wears is refused or allowed once confirmed.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant],
        availableWhenReadOnly: true);

    public static readonly ActionDefinition TeamPolicyUpdate = new(
        "team_policy.update",
        "Change the tenant's team rules; they apply to later changes only (memberships already recorded stay).",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S08",
        scopableBy: [AssignmentScope.Tenant],
        grantedWith: ["team_policy.read"]);
}
