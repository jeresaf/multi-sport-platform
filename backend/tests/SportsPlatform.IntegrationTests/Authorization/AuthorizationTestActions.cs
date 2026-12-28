using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.IntegrationTests.Authorization;

/// <summary>Actions for test endpoints; never part of a module's catalogue. A code no module declares, so no real role holds it.</summary>
public static class AuthorizationTestActions
{
    public static readonly ActionDefinition FixtureRead = new(
        "test_fixture.read", "View fixtures.", ActionScope.Tenant, AuditRequirement.None, "S10", [AssignmentScope.Tenant, AssignmentScope.Competition]);

    public static readonly ActionDefinition FixtureCreate = new(
        "test_fixture.create", "Create a fixture.", ActionScope.Tenant, AuditRequirement.Required, "S10", [AssignmentScope.Tenant, AssignmentScope.Competition]);

    public static readonly ActionDefinition ContestRead = new(
        "test_contest.read", "View a contest.", ActionScope.Tenant, AuditRequirement.None, "S11", [AssignmentScope.Tenant, AssignmentScope.Contest]);

    public static readonly ActionDefinition RosterRead = new(
        "roster.read", "View a team's rosters.", ActionScope.Tenant, AuditRequirement.None, "S09", [AssignmentScope.Tenant, AssignmentScope.Team]);

    public static readonly ActionDefinition AccountPreferencesUpdate = new(
        "account.preferences.update", "Change the signed-in user's preferences.", ActionScope.Account, AuditRequirement.None, "S03");
}
