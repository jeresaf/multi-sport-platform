using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Entitlements;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.Host.Authorization;
using SportsPlatform.Host.Catalogues;
using SportsPlatform.Host.Modules;
using SportsPlatform.Modules.Tenancy;

namespace SportsPlatform.IntegrationTests.Authorization;

/// <summary>Fail closed at startup: the rules the Host checks when it is built (S01-T4).</summary>
public sealed class EndpointActionRulesTests
{
    private static readonly IReadOnlyList<ActionCatalogueEntry> _catalogue =
    [
        new(AuthorizationTestActions.FixtureRead, "Fixtures"),
        new(AuthorizationTestActions.FixtureCreate, "Fixtures"),
        new(AuthorizationTestActions.AccountPreferencesUpdate, "Accounts"),
        new(AuthorizationTestActions.RosterRead, "Rosters"),
        new(AuthorizationTestActions.ContestRead, "Contests"),
    ];

    // S01-T4 acceptance: an endpoint without an action fails the startup check.
    [Fact]
    public async Task Endpoint_without_an_action_fails_the_startup_check()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/admin/v1/fixtures", () => Results.Ok());

        var exception = Should.Throw<InvalidOperationException>(() => app.EnsureEndpointsDeclareActions(_catalogue));

        exception.Message.ShouldContain("GET /api/admin/v1/fixtures declares neither .RequireAction(...) nor .AllowPublic().");
    }

    // S01-T4 acceptance: so does an endpoint with both markers.
    [Fact]
    public async Task Endpoint_with_both_markers_fails_the_startup_check()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/public/v1/fixtures", () => Results.Ok()).AllowPublic().RequireAction(AuthorizationTestActions.FixtureRead);

        var exception = Should.Throw<InvalidOperationException>(() => app.EnsureEndpointsDeclareActions(_catalogue));

        exception.Message.ShouldContain("GET /api/public/v1/fixtures declares both .RequireAction(...) and .AllowPublic().");
    }

    [Fact]
    public async Task Correctly_marked_endpoints_pass()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/health/live", () => Results.Ok()).AllowPublic();
        app.MapGroup("/api/admin/v1/fixtures").RequireAction(AuthorizationTestActions.FixtureRead).MapGet("/{id}", (Guid id) => Results.Ok(id));
        app.MapPost("/api/admin/v1/fixtures", () => Results.Ok()).RequireAction(AuthorizationTestActions.FixtureCreate);

        Validate(app).ShouldBeEmpty();
        Should.NotThrow(() => app.EnsureEndpointsDeclareActions(_catalogue));
    }

    [Fact]
    public async Task Endpoint_with_two_actions_is_rejected()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGroup("/api/admin/v1").RequireAction(AuthorizationTestActions.FixtureRead)
            .MapPost("/fixtures", () => Results.Ok()).RequireAction(AuthorizationTestActions.FixtureCreate);

        Validate(app).ShouldHaveSingleItem().ShouldBe("POST /api/admin/v1/fixtures declares more than one action (test_fixture.read, test_fixture.create).");
    }

    [Theory]
    [InlineData("/api/admin/v1/fixtures")]
    [InlineData("/api/platform/v1/diagnostics/outbox")]
    [InlineData("api/Admin")]
    [InlineData("~/api/admin/v1/fixtures")]
    [InlineData("/api/account/v1/login")]
    public async Task Admin_platform_and_account_endpoints_cannot_be_public(string path)
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet(path, () => Results.Ok()).AllowPublic();

        Validate(app).ShouldHaveSingleItem().ShouldContain("cannot be .AllowPublic()");
    }

    [Fact]
    public async Task Paths_that_only_start_like_a_protected_family_may_be_public()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/administrators", () => Results.Ok()).AllowPublic();

        Validate(app).ShouldBeEmpty();
    }

    [Fact]
    public async Task Action_missing_from_the_catalogue_is_rejected()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapPost("/api/admin/v1/fixtures", () => Results.Ok()).RequireAction(AuthorizationTestActions.FixtureCreate);

        EndpointActionRules.Validate(Endpoints(app), [new(AuthorizationTestActions.FixtureRead, "Fixtures")])
            .ShouldHaveSingleItem().ShouldContain("requires 'test_fixture.create', which is not declared");
    }

    // The Host marks the public group, so a module's public endpoint that also requires an action has both markers.
    [Fact]
    public async Task Module_endpoints_are_public_only_in_the_public_family()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton<IEntitlementCatalogue>(new DeclaredEntitlements(Array.Empty<EntitlementDefinition>())); // MapModules documents step 2 from it
        await using var app = builder.Build();
        app.MapModules([new ProbeModule()]);

        Validate(app).ShouldBe(
        [
            "GET /api/public/v1/fixtures/{id} declares both .RequireAction(...) and .AllowPublic().",
            "GET /api/platform/v1/probes declares neither .RequireAction(...) nor .AllowPublic().",
            "GET /api/account/v1/probes declares neither .RequireAction(...) nor .AllowPublic().",
        ], ignoreOrder: true);
    }

    // S02-T3a: the Host sets the tenant from the route, so the endpoint must be a platform one and name the parameter.
    [Fact]
    public async Task Endpoint_running_under_the_route_tenant_needs_a_platform_action_and_the_parameter()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/platform/v1/tenants/{tenantId:guid}", (Guid tenantId) => Results.Ok(tenantId))
            .RequireAction(TenancyActions.TenantRead).RunsUnderRouteTenant();
        app.MapGet("/api/platform/v1/tenants", () => Results.Ok())
            .RequireAction(TenancyActions.TenantRead).RunsUnderRouteTenant();
        app.MapGet("/api/admin/v1/fixtures/{tenantId:guid}", (Guid tenantId) => Results.Ok(tenantId))
            .RequireAction(AuthorizationTestActions.FixtureRead).RunsUnderRouteTenant();

        EndpointActionRules.Validate(Endpoints(app), [.. _catalogue, new(TenancyActions.TenantRead, "Tenancy")]).ShouldBe(
        [
            "GET /api/platform/v1/tenants runs under the route's tenant, so it needs one platform action and a '{tenantId}' route parameter.",
            "GET /api/admin/v1/fixtures/{tenantId:guid} runs under the route's tenant, so it needs one platform action and a '{tenantId}' route parameter.",
        ], ignoreOrder: true);
    }

    // Forgetting the marker would run a tenant route without its tenant (no tenant on its audit entries, D2).
    [Fact]
    public async Task Platform_route_naming_a_tenant_must_run_under_it()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/platform/v1/tenants/{tenantId:guid}/history", (Guid tenantId) => Results.Ok(tenantId))
            .RequireAction(TenancyActions.TenantRead);
        app.MapGet("/api/platform/v1/tenants/{tenantId:guid}", (Guid tenantId) => Results.Ok(tenantId))
            .RequireAction(TenancyActions.TenantRead).RunsUnderRouteTenant();

        EndpointActionRules.Validate(Endpoints(app), [new(TenancyActions.TenantRead, "Tenancy")]).ShouldBe(
        [
            "GET /api/platform/v1/tenants/{tenantId:guid}/history names a tenant in its route, so it must declare .RunsUnderRouteTenant().",
        ]);
    }

    // A public tenant comes from the host; admin and platform requests never take their tenant from it (D7).
    [Fact]
    public async Task Only_public_endpoints_under_the_public_api_require_a_public_tenant()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/public/v1/site", () => Results.Ok()).AllowPublic().RequirePublicTenant();
        app.MapGet("/api/admin/v1/fixtures", () => Results.Ok())
            .RequireAction(AuthorizationTestActions.FixtureRead).RequirePublicTenant();
        app.MapGet("/health/site", () => Results.Ok()).AllowPublic().RequirePublicTenant();

        Validate(app).ShouldBe(
        [
            "GET /api/admin/v1/fixtures requires a public tenant, so it must be .AllowPublic() under /api/public.",
            "GET /health/site requires a public tenant, so it must be .AllowPublic() under /api/public.",
        ], ignoreOrder: true);
    }

    // S03 D1: the account family holds account actions only, and account actions live only there.
    [Fact]
    public async Task Account_endpoints_require_an_account_action_and_account_actions_stay_in_the_account_family()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapPut("/api/account/v1/preferences", () => Results.Ok()).RequireAction(AuthorizationTestActions.AccountPreferencesUpdate);
        app.MapPost("/api/account/v1/fixtures", () => Results.Ok()).RequireAction(AuthorizationTestActions.FixtureCreate);
        app.MapPut("/api/admin/v1/preferences", () => Results.Ok()).RequireAction(AuthorizationTestActions.AccountPreferencesUpdate);

        Validate(app).ShouldBe(
        [
            "POST /api/account/v1/fixtures is under /api/account, so it requires an account action.",
            "PUT /api/admin/v1/preferences requires an account action, which is only allowed under /api/account.",
        ], ignoreOrder: true);
    }

    // S08 D14: a scope needs an action scopable by it and the route value it names.
    [Fact]
    public async Task Team_scoped_endpoint_needs_an_action_a_team_can_grant_and_its_route_value()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/admin/v1/teams/{teamId:guid}/rosters", (Guid teamId) => Results.Ok(teamId))
            .RequireAction(AuthorizationTestActions.RosterRead).ScopedBy(AssignmentScope.Team, "teamId");
        app.MapGet("/api/admin/v1/teams/{teamId:guid}/fixtures", (Guid teamId) => Results.Ok(teamId))
            .RequireAction(AuthorizationTestActions.FixtureRead).ScopedBy(AssignmentScope.Team, "teamId");
        app.MapGet("/api/admin/v1/rosters/{id:guid}", (Guid id) => Results.Ok(id))
            .RequireAction(AuthorizationTestActions.RosterRead).ScopedBy(AssignmentScope.Team, "teamId");

        Validate(app).ShouldBe(
        [
            "GET /api/admin/v1/teams/{teamId:guid}/fixtures is scoped by TEAM, so it needs one action scopable by it.",
            "GET /api/admin/v1/rosters/{id:guid} is scoped by TEAM from '{teamId}', which its route doesn't have.",
        ]);
    }

    // S08 D14, the reverse: an admin route naming a team, whose action a team can grant, declares the scope.
    [Fact]
    public async Task Admin_route_naming_a_team_with_an_action_a_team_can_grant_must_be_scoped_by_it()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/admin/v1/teams/{teamId:guid}/rosters", (Guid teamId) => Results.Ok(teamId))
            .RequireAction(AuthorizationTestActions.RosterRead);
        app.MapGet("/api/admin/v1/teams/{teamId:guid}/fixtures", (Guid teamId) => Results.Ok(teamId))
            .RequireAction(AuthorizationTestActions.FixtureRead);
        app.MapGet("/api/admin/v1/rosters", () => Results.Ok()).RequireAction(AuthorizationTestActions.RosterRead);

        Validate(app).ShouldHaveSingleItem().ShouldBe(
            "GET /api/admin/v1/teams/{teamId:guid}/rosters names a team in its route and its action is scopable by TEAM, so it " +
            "must declare .ScopedBy(AssignmentScope.Team, \"teamId\").");
    }

    // S11 D2: likewise a contest.
    [Fact]
    public async Task Admin_route_naming_a_contest_with_an_action_a_contest_can_grant_must_be_scoped_by_it()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.MapGet("/api/admin/v1/contests/{contestId:guid}", (Guid contestId) => Results.Ok(contestId))
            .RequireAction(AuthorizationTestActions.ContestRead);
        app.MapGet("/api/admin/v1/contests/{contestId:guid}/fixture", (Guid contestId) => Results.Ok(contestId))
            .RequireAction(AuthorizationTestActions.ContestRead).ScopedBy(AssignmentScope.Contest, "contestId");

        Validate(app).ShouldHaveSingleItem().ShouldBe(
            "GET /api/admin/v1/contests/{contestId:guid} names a contest in its route and its action is scopable by CONTEST, so it " +
            "must declare .ScopedBy(AssignmentScope.Contest, \"contestId\").");
    }

    private static IReadOnlyList<string> Validate(WebApplication app) => EndpointActionRules.Validate(Endpoints(app), _catalogue);

    private static IEnumerable<Endpoint> Endpoints(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints);

    private sealed class ProbeModule : IModule
    {
        public string Name => "Probe";

        public string Schema => "probe";

        public void AddServices(IServiceCollection services, IConfiguration configuration)
        {
        }

        public void MapEndpoints(ApiEndpointGroups groups)
        {
            groups.Public.MapGet("/reference/countries", () => Results.Ok());
            groups.Public.MapGet("/fixtures/{id}", (Guid id) => Results.Ok(id)).RequireAction(AuthorizationTestActions.FixtureRead);
            groups.Admin.MapGet("/fixtures", () => Results.Ok()).RequireAction(AuthorizationTestActions.FixtureRead);
            groups.Platform.MapGet("/probes", () => Results.Ok());
            groups.Account.MapGet("/probes", () => Results.Ok());
        }
    }
}
