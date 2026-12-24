using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>
/// The Match Operations module's actions; exported to docs/generated/actions.md by the CLI. The fixture actions are
/// scopable by <c>COMPETITION</c> as well as the tenant (S10 D18).
/// </summary>
public static class MatchOperationsActions
{
    private static readonly AssignmentScope[] _competitionScopes = [AssignmentScope.Tenant, AssignmentScope.Competition];

    public static readonly ActionDefinition FixtureGenerate = new(
        "fixture.generate",
        "Create a draft fixture for each pairing of an edition's published structure that has none yet; drafts of an earlier draw are deleted first.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes);
}
