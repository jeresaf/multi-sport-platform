using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MemberRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Authorization;

/// <summary>
/// The authorization matrix (S03-T5): every mapped admin and platform endpoint, read from the app's own endpoints, so a
/// new one is covered without editing this test. Each answers <c>403 AUTH_FORBIDDEN</c> to a signed-in user who holds
/// every role except those granting its action, and passes authorization for a user holding one that grants it. Only
/// the authorization step is checked: with no body and unknown IDs, the handler then fails on its own rules.
/// </summary>
public sealed class AuthorizationMatrixTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _adminPrefix = "/api/admin/";
    private const string _platformPrefix = "/api/platform/";

    [Fact]
    public async Task Every_admin_and_platform_endpoint_is_authorized_by_its_action()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var users = new MatrixUsers(App, kmsa);
        var endpoints = MatrixEndpoints();
        endpoints.ShouldNotBeEmpty();
        endpoints.ShouldContain(endpoint => endpoint.Path.StartsWith(_adminPrefix, StringComparison.Ordinal));
        endpoints.ShouldContain(endpoint => endpoint.Path.StartsWith(_platformPrefix, StringComparison.Ordinal));

        var failures = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var name = $"{endpoint.Method} {endpoint.Path} ({endpoint.Action.Code.Value})";
            if (endpoint.Unfilled is { } parameter)
            {
                failures.Add($"{name}: no test value for route parameter '{parameter}' (add one to {nameof(Fill)}).");
                continue;
            }

            if (await users.GrantingAsync(endpoint.Action, Ct) is not { } granted)
            {
                failures.Add($"{name}: no role grants the action.");
                continue;
            }

            var denied = await users.LackingAsync(endpoint.Action, Ct);
            var path = Fill(endpoint, kmsa);

            var (deniedStatus, deniedCode, deniedDecision) = await SendAsync(denied, endpoint, path);
            if (deniedStatus != HttpStatusCode.Forbidden || deniedCode != "AUTH_FORBIDDEN" || deniedDecision != false)
            {
                failures.Add($"{name}: without a granting role answered {(int)deniedStatus} {deniedCode} (evaluator: {Describe(deniedDecision)}).");
            }

            var (allowedStatus, allowedCode, allowedDecision) = await SendAsync(granted, endpoint, path);
            if (allowedDecision != true || allowedStatus == HttpStatusCode.Unauthorized)
            {
                failures.Add($"{name}: with a granting role answered {(int)allowedStatus} {allowedCode} (evaluator: {Describe(allowedDecision)}).");
            }
        }

        failures.ShouldBeEmpty();
    }

    /// <summary>
    /// S08 D23: every endpoint scoped by a team passes authorization for a <c>TEAM_MANAGER</c> of the route's team and is
    /// <c>403 AUTH_FORBIDDEN</c> for one of another team; an endpoint whose action is granted to every member (the context
    /// reads, S08 D14, Q61) passes for a member whose only role is at a team, and every other admin and platform endpoint
    /// is <c>403 AUTH_FORBIDDEN</c> for them (a tenant-wide read such as <c>GET /people</c> among them).
    /// </summary>
    [Fact]
    public async Task A_team_manager_is_authorized_only_on_their_own_teams_scoped_endpoints()
    {
        var endpoints = MatrixEndpoints();
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/teams/{teamId}/player-memberships" && endpoint.Method == "POST"
            && endpoint.Scope != null && endpoint.Scope.Type == AssignmentScope.Team);
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/people" && endpoint.Method == "GET" && endpoint.Scope == null);
        endpoints.Where(endpoint => endpoint.Action.GrantedToEveryMember).Select(endpoint => endpoint.Action.Code.Value).Distinct()
            .ShouldBe(["tenant.capabilities.read", "sport.read", "format.read", "ruleset.read", "tenant.settings.read", "tenant.sport.read"], ignoreOrder: true);

        await OnlyTheirOwnScopeAsync(endpoints, AssignmentScope.Team, IdentityRoles.TeamManager, "joan.nansubuga@kmsa.example");
    }

    /// <summary>
    /// S09 D24: every endpoint scoped by a competition passes authorization for a <c>COMPETITION_MANAGER</c> of the
    /// route's competition and is <c>403 AUTH_FORBIDDEN</c> for one of another competition; the reads granted to every
    /// member (formats and ruleset templates among them, S09 D14) pass, and every other admin and platform endpoint is
    /// <c>403 AUTH_FORBIDDEN</c> (the competition directory and <c>competition.create</c> among them).
    /// </summary>
    [Fact]
    public async Task A_competition_manager_is_authorized_only_on_their_own_competitions_scoped_endpoints()
    {
        var endpoints = MatrixEndpoints();
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/competitions/{competitionId}" && endpoint.Method == "PUT"
            && endpoint.Scope != null && endpoint.Scope.Type == AssignmentScope.Competition);
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/competitions" && endpoint.Method == "GET" && endpoint.Scope == null);
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/competitions" && endpoint.Method == "POST" && endpoint.Scope == null);

        await OnlyTheirOwnScopeAsync(endpoints, AssignmentScope.Competition, IdentityRoles.CompetitionManager, "moses.okello@kmsa.example");
    }

    /// <summary>
    /// S11 D25: every endpoint scoped by a contest passes authorization for a <c>SCORER</c> of the route's contest and is
    /// <c>403 AUTH_FORBIDDEN</c> for one of another contest; every endpoint above it, its competition's among them, is refused.
    /// The changes only a manager makes (S11 D19) are refused at their own contest too.
    /// </summary>
    [Fact]
    public async Task A_scorer_of_one_contest_is_authorized_only_on_that_contests_endpoints()
    {
        var endpoints = MatrixEndpoints();
        endpoints.ShouldContain(endpoint => endpoint.Path == "/api/admin/v1/contests/{contestId}" && endpoint.Method == "GET"
            && endpoint.Scope != null && endpoint.Scope.Type == AssignmentScope.Contest);

        await OnlyTheirOwnScopeAsync(endpoints, AssignmentScope.Contest, IdentityRoles.Scorer, "patrick.opio@kmsa.example",
            "contest.abandon", "contest.official.assign", "contest.official.candidates", "contest.official.remove", "contest.readiness.override",
            "contest.reopen", "contest.suspend", "lineup.approve", "lineup.return");
    }

    /// <summary>
    /// A member holding only <paramref name="role"/> at one resource of <paramref name="scope"/>: each endpoint scoped by
    /// that type passes for their resource and is <c>403</c> for another; an action granted to every member passes; every
    /// other admin and platform endpoint is <c>403</c>. The role must grant every action of the endpoints scoped by the type,
    /// except those <paramref name="withheld"/>, which it must not and which are <c>403</c> for their own resource as well.
    /// </summary>
    private async Task OnlyTheirOwnScopeAsync(List<MatrixEndpoint> endpoints, AssignmentScope scope, string role, string mailbox, params string[] withheld)
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var theirs = Guid.CreateVersion7();
        var another = Guid.CreateVersion7();
        var member = await CreateMemberAsync(App.Services, kmsa, mailbox, Ct, (role, scope, theirs));
        var client = App.ClientFor(member.UserId, kmsa);
        endpoints.ShouldContain(endpoint => endpoint.Scope != null && endpoint.Scope.Type == scope);

        var failures = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var name = $"{endpoint.Method} {endpoint.Path} ({endpoint.Action.Code.Value})";
            if (endpoint.Unfilled is { } parameter)
            {
                failures.Add($"{name}: no test value for route parameter '{parameter}' (add one to {nameof(Fill)}).");
                continue;
            }

            if (endpoint.Action.GrantedToEveryMember)
            {
                var (readStatus, readCode, readDecision) = await SendAsync(client, endpoint, Fill(endpoint, kmsa));
                if (readDecision != true || readStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    failures.Add($"{name}: a {scope}-only member answered {(int)readStatus} {readCode} (evaluator: {Describe(readDecision)}).");
                }

                continue;
            }

            if (endpoint.Scope is not { } scoped || scoped.Type != scope)
            {
                var (status, code, decision) = await SendAsync(client, endpoint, Fill(endpoint, kmsa));
                if (status != HttpStatusCode.Forbidden || code != "AUTH_FORBIDDEN" || decision != false)
                {
                    failures.Add($"{name}: a {scope}-only member answered {(int)status} {code} (evaluator: {Describe(decision)}).");
                }

                continue;
            }

            if (withheld.Contains(endpoint.Action.Code.Value))
            {
                var (status, code, decision) = await SendAsync(client, endpoint, Fill(endpoint, kmsa, (scoped.RouteValueName, theirs)));
                if (status != HttpStatusCode.Forbidden || code != "AUTH_FORBIDDEN" || decision != false)
                {
                    failures.Add($"{name}: withheld from {role}, but answered {(int)status} {code} (evaluator: {Describe(decision)}).");
                }

                continue;
            }

            if (!IdentityRoles.All.Single(r => r.Code == role).Grants(endpoint.Action))
            {
                failures.Add($"{name}: {role} doesn't grant the action of a {scope}-scoped endpoint.");
                continue;
            }

            var (otherStatus, otherCode, otherDecision) = await SendAsync(client, endpoint, Fill(endpoint, kmsa, (scoped.RouteValueName, another)));
            if (otherStatus != HttpStatusCode.Forbidden || otherCode != "AUTH_FORBIDDEN" || otherDecision != false)
            {
                failures.Add($"{name}: another {scope}'s {role} answered {(int)otherStatus} {otherCode} (evaluator: {Describe(otherDecision)}).");
            }

            var (ownStatus, ownCode, ownDecision) = await SendAsync(client, endpoint, Fill(endpoint, kmsa, (scoped.RouteValueName, theirs)));
            if (ownDecision != true || ownStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                failures.Add($"{name}: the {scope}'s {role} answered {(int)ownStatus} {ownCode} (evaluator: {Describe(ownDecision)}).");
            }
        }

        failures.ShouldBeEmpty();
    }

    /// <summary>A role-holding client, the response's status and <c>code</c>, and what the evaluator decided for the endpoint's action.</summary>
    private async Task<(HttpStatusCode Status, string? Code, bool? Decision)> SendAsync(HttpClient client, MatrixEndpoint endpoint, string path)
    {
        App.Authorization.Decisions.Clear();
        using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), path);
        using var response = await client.SendAsync(request, Ct);
        var decision = App.Authorization.Decisions
            .Where(d => d.Request.Action.Code.Value == endpoint.Action.Code.Value)
            .Select(d => (bool?)d.Allowed)
            .LastOrDefault();
        return (response.StatusCode, await CodeOfAsync(response), decision);
    }

    private static string Describe(bool? decision) => decision switch
    {
        true => "allowed",
        false => "denied",
        null => "not asked",
    };

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        if (response.Content.Headers.ContentType?.MediaType != "application/problem+json")
        {
            return null;
        }

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>The app's admin and platform endpoints that declare an action, one per method, in a stable order.</summary>
    private List<MatrixEndpoint> MatrixEndpoints() =>
    [
        .. App.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<RequiresActionMetadata>().Count == 1)
            .Select(endpoint => (Endpoint: endpoint, Path: Render(endpoint.RoutePattern, parameter => $"{{{parameter.Name}}}")))
            .Where(e => e.Path.StartsWith(_adminPrefix, StringComparison.Ordinal) || e.Path.StartsWith(_platformPrefix, StringComparison.Ordinal))
            .SelectMany(e => (e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []).Select(method => new MatrixEndpoint(
                method,
                e.Path,
                e.Endpoint.RoutePattern,
                e.Endpoint.Metadata.GetRequiredMetadata<RequiresActionMetadata>().Action,
                e.Endpoint.Metadata.GetMetadata<RequiresScopeMetadata>())))
            .OrderBy(endpoint => endpoint.Path, StringComparer.Ordinal)
            .ThenBy(endpoint => endpoint.Method, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The path with its route parameters filled: <c>tenantId</c> is the tenant (route-tenant endpoints refuse an
    /// unknown one before authorization), <c>module</c> a module, any other GUID a new one unless
    /// <paramref name="fixedValue"/> names it (a team or competition scope's route value).
    /// </summary>
    private static string Fill(MatrixEndpoint endpoint, Guid tenantId, (string Name, Guid Value)? fixedValue = null) =>
        Render(endpoint.Pattern, parameter => fixedValue is { } value && value.Name == parameter.Name
            ? value.Value.ToString()
            : ValueFor(parameter, tenantId) ?? throw new InvalidOperationException($"No value for '{parameter.Name}'."));

    /// <summary>The pattern as a path, each route parameter written by <paramref name="parameterValue"/>.</summary>
    private static string Render(RoutePattern pattern, Func<RoutePatternParameterPart, string> parameterValue) =>
        "/" + string.Join('/', pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => parameterValue(parameter),
            _ => throw new InvalidOperationException($"Unexpected route part {part.GetType().Name}."),
        }))));

    private static string? ValueFor(RoutePatternParameterPart parameter, Guid tenantId) => parameter.Name switch
    {
        "tenantId" => tenantId.ToString(),
        "module" => "identity",
        "variant" => "FOOTBALL_ASSOCIATION",
        "code" => "ROUND_ROBIN",
        "side" => "home",
        _ when parameter.ParameterPolicies.Any(policy => policy.Content == "guid") => Guid.CreateVersion7().ToString(),
        _ => null,
    };

    /// <summary>An endpoint, its action and, when it is scoped by a resource (S08 D14, S09 D15), the scope and its route value.</summary>
    private sealed record MatrixEndpoint(string Method, string Path, RoutePattern Pattern, ActionDefinition Action, RequiresScopeMetadata? Scope)
    {
        /// <summary>The first route parameter the matrix has no value for, if any.</summary>
        public string? Unfilled => Pattern.Parameters.FirstOrDefault(parameter => ValueFor(parameter, Guid.Empty) is null)?.Name;
    }

    /// <summary>
    /// Users in the tenant (tenant actions) or on the platform (platform actions), made once per role set: one holding
    /// a role that grants the action, and one holding every other role of its scope (none when all of them grant it).
    /// </summary>
    private sealed class MatrixUsers(TestApp app, Guid tenantId)
    {
        // Fictional pilot-customer people (docs/product/pilot-customer.md style); a number is added after the last.
        private static readonly string[] _people =
        [
            "grace.nakato", "daniel.kato", "brian.ssemakula", "esther.nabirye", "ruth.akello", "isaac.mugisha",
            "sarah.namubiru", "patrick.opio", "joyce.achieng", "samuel.okello", "agnes.namutebi", "moses.wasswa",
        ];

        private readonly Dictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);

        private static string MailboxFor(int index) =>
            index < _people.Length ? $"{_people[index]}@kmsa.example" : $"{_people[index % _people.Length]}.{(index / _people.Length) + 1}@kmsa.example";

        public async Task<HttpClient?> GrantingAsync(ActionDefinition action, CancellationToken cancellationToken)
        {
            var role = Candidates(action).FirstOrDefault(candidate => candidate.Grants(action));
            return role is null ? null : await ClientAsync(action.Scope, [role.Code], cancellationToken);
        }

        /// <summary>
        /// A user holding every candidate role that doesn't grant the action; for an action granted to every member (S08 D14),
        /// a member holding no role, since any role grants it.
        /// </summary>
        public Task<HttpClient> LackingAsync(ActionDefinition action, CancellationToken cancellationToken) =>
            ClientAsync(
                action.Scope,
                action.GrantedToEveryMember ? [] : [.. Candidates(action).Where(role => !role.Grants(action)).Select(role => role.Code)],
                cancellationToken);

        /// <summary>The roles that could hold the action: tenant roles assignable tenant-wide, or the platform roles.</summary>
        private static IEnumerable<RoleDefinition> Candidates(ActionDefinition action) => action.Scope == ActionScope.Platform
            ? IdentityRoles.All.Where(role => role.Scope == RoleScope.Platform)
            : IdentityRoles.All.Where(role => role.Scope == RoleScope.Tenant && role.AssignableAt.Contains(AssignmentScope.Tenant));

        private async Task<HttpClient> ClientAsync(ActionScope scope, IReadOnlyList<string> roles, CancellationToken cancellationToken)
        {
            var key = $"{scope}:{string.Join(',', roles)}";
            if (_clients.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var mailbox = MailboxFor(_clients.Count);
            HttpClient client;
            if (scope == ActionScope.Platform)
            {
                roles.Count.ShouldBeLessThanOrEqualTo(1, "The matrix makes platform users with at most one role.");
                var userId = await AccountTestData.CreateUserAsync(
                    app.Services, mailbox, TestPasswords.New(), cancellationToken, platformRole: roles.Count > 0 ? roles[0] : null);
                client = app.CreateClient().AsUser(userId);
            }
            else
            {
                var member = await CreateMemberAsync(app.Services, tenantId, mailbox, cancellationToken, [.. roles.Select(TenantWide)]);
                client = app.ClientFor(member.UserId, tenantId);
            }

            _clients[key] = client;
            return client;
        }
    }
}
