using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>
/// The Match Operations module's actions; exported to docs/generated/actions.md by the CLI. The fixture actions are
/// scopable by <c>COMPETITION</c> as well as the tenant (S10 D18).
/// </summary>
public static class MatchOperationsActions
{
    private static readonly AssignmentScope[] _competitionScopes = [AssignmentScope.Tenant, AssignmentScope.Competition];

    // Scopable by TEAM as well: a team manager reads their team's fixtures through the team's door (T3a).
    public static readonly ActionDefinition FixtureRead = new(
        "fixture.read",
        "View an edition's fixtures: each contest's place in the structure, sides, publication and status, and the rounds with their counts and byes.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S10",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Competition, AssignmentScope.Team],
        availableWhenReadOnly: true);

    public static readonly ActionDefinition FixtureGenerate = new(
        "fixture.generate",
        "Create a draft fixture for each pairing of an edition's published structure that has none yet; drafts of an earlier draw are deleted first.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);
}
