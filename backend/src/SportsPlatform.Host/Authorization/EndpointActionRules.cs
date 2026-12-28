using Microsoft.AspNetCore.Routing.Patterns;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Host.Catalogues;

namespace SportsPlatform.Host.Authorization;

/// <summary>
/// Fail closed: every endpoint declares exactly one of <c>.RequireAction(...)</c> or <c>.AllowPublic()</c>; admin and
/// platform endpoints are never public; a required action is in the catalogue; an endpoint that runs under the route's
/// tenant has a platform action and that route parameter, and a platform route with <c>{tenantId}</c> runs under it; an
/// endpoint that requires a public tenant is public and under <c>/api/public</c>; account endpoints (<c>/api/account</c>)
/// require an account action, and account actions are used there only (S03 D1); a scoped endpoint's action is scopable by
/// its scope and its route has the value, and an admin route with <c>{teamId}</c> whose action a team can grant is scoped
/// by it (S08 D14). The Host checks this when it is built.
/// </summary>
public static class EndpointActionRules
{
    private const string _tenantRouteValue = "tenantId";

    private const string _accountFamily = "account";

    private static readonly string[] _protectedFamilies = ["admin", "platform", _accountFamily];

    // The route value that names each scope's resource in admin routes (S08 D14; the competition's, S09 D15; the contest's, S11 D2).
    private static readonly (AssignmentScope Type, string RouteValue)[] _scopeRouteValues =
        [(AssignmentScope.Team, "teamId"), (AssignmentScope.Competition, "competitionId"), (AssignmentScope.Contest, "contestId")];

    public static IReadOnlyList<string> Validate(IEnumerable<Endpoint> endpoints, IReadOnlyList<ActionCatalogueEntry> catalogue)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(catalogue);

        var catalogued = catalogue.Select(entry => entry.Action).ToHashSet(ReferenceEqualityComparer.Instance);
        var violations = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var name = Describe(endpoint);
            var required = endpoint.Metadata.GetOrderedMetadata<RequiresActionMetadata>();
            var isPublic = endpoint.Metadata.GetMetadata<AllowPublicMetadata>() is not null;

            if (required.Count == 0 && !isPublic)
            {
                violations.Add($"{name} declares neither .RequireAction(...) nor .AllowPublic().");
            }
            else if (required.Count > 0 && isPublic)
            {
                violations.Add($"{name} declares both .RequireAction(...) and .AllowPublic().");
            }
            else if (required.Count > 1)
            {
                violations.Add($"{name} declares more than one action ({string.Join(", ", required.Select(r => r.Action.Code))}).");
            }

            if (isPublic && IsProtectedFamily(endpoint))
            {
                violations.Add($"{name} is under /api/admin, /api/platform or /api/account and cannot be .AllowPublic().");
            }

            var isAccountFamily = Family(endpoint) is _accountFamily;
            if (isAccountFamily && required.Any(r => r.Action.Scope != ActionScope.Account))
            {
                violations.Add($"{name} is under /api/account, so it requires an account action.");
            }
            else if (!isAccountFamily && required.Any(r => r.Action.Scope == ActionScope.Account))
            {
                violations.Add($"{name} requires an account action, which is only allowed under /api/account.");
            }

            if (endpoint.Metadata.GetMetadata<RunsUnderRouteTenantMetadata>() is { } routeTenant
                && (required.Count != 1 || required[0].Action.Scope != ActionScope.Platform
                    || (endpoint as RouteEndpoint)?.RoutePattern.GetParameter(routeTenant.RouteValueName) is null))
            {
                violations.Add($"{name} runs under the route's tenant, so it needs one platform action and a " +
                    $"'{{{routeTenant.RouteValueName}}}' route parameter.");
            }

            if (endpoint.Metadata.GetMetadata<RequiresPublicTenantMetadata>() is not null
                && (!isPublic || Family(endpoint) is not "public"))
            {
                violations.Add($"{name} requires a public tenant, so it must be .AllowPublic() under /api/public.");
            }

            // The reverse: a platform route naming a tenant runs under it, or its entries and writes would have none (D2).
            if (endpoint.Metadata.GetMetadata<RunsUnderRouteTenantMetadata>() is null
                && Family(endpoint) is "platform"
                && (endpoint as RouteEndpoint)?.RoutePattern.GetParameter(_tenantRouteValue) is not null)
            {
                violations.Add($"{name} names a tenant in its route, so it must declare .RunsUnderRouteTenant().");
            }

            violations.AddRange(ScopeViolations(endpoint, name, required));

            violations.AddRange(required
                .Where(r => !catalogued.Contains(r.Action))
                .Select(r => $"{name} requires '{r.Action.Code}', which is not declared in a module's *Actions class."));
        }

        return violations;
    }

    /// <summary>
    /// S08 D14: a scope (<c>.ScopedBy</c>) needs one action that is scopable by it and the route value it names; and the
    /// reverse, an admin route naming a scope's resource (<c>{teamId}</c>) whose action is scopable by that scope declares
    /// it, so a team-scoped assignment is never left out by mistake.
    /// </summary>
    private static IEnumerable<string> ScopeViolations(Endpoint endpoint, string name, IReadOnlyList<RequiresActionMetadata> required)
    {
        var pattern = (endpoint as RouteEndpoint)?.RoutePattern;
        if (endpoint.Metadata.GetMetadata<RequiresScopeMetadata>() is { } scoped)
        {
            if (required.Count != 1 || !required[0].Action.ScopableBy.Contains(scoped.Type))
            {
                yield return $"{name} is scoped by {ToConstant(scoped.Type)}, so it needs one action scopable by it.";
            }

            if (pattern?.GetParameter(scoped.RouteValueName) is null)
            {
                yield return $"{name} is scoped by {ToConstant(scoped.Type)} from '{{{scoped.RouteValueName}}}', which its route doesn't have.";
            }

            yield break;
        }

        if (Family(endpoint) is not "admin" || required.Count != 1)
        {
            yield break;
        }

        foreach (var (type, routeValue) in _scopeRouteValues)
        {
            if (required[0].Action.ScopableBy.Contains(type) && pattern?.GetParameter(routeValue) is not null)
            {
                yield return $"{name} names a {ToConstant(type).ToLowerInvariant()} in its route and its action is scopable by " +
                    $"{ToConstant(type)}, so it must declare .ScopedBy(AssignmentScope.{type}, \"{routeValue}\").";
            }
        }
    }

    private static string ToConstant(AssignmentScope type) => type.ToString().ToUpperInvariant();

    /// <summary>Throws when any endpoint breaks the rules, listing every violation.</summary>
    public static void EnsureEndpointsDeclareActions(this IEndpointRouteBuilder endpoints, IReadOnlyList<ActionCatalogueEntry> catalogue)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var violations = Validate(endpoints.DataSources.SelectMany(source => source.Endpoints), catalogue);
        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                "Every endpoint must declare exactly one of .RequireAction(...) or .AllowPublic():\n" + string.Join("\n", violations));
        }
    }

    // From the parsed segments, not the raw text, so "~/api/admin/..." and patterns built without raw text count too.
    private static bool IsProtectedFamily(Endpoint endpoint) =>
        Family(endpoint) is { } family && _protectedFamilies.Contains(family);

    /// <summary>"admin", "platform", "public", … for <c>/api/{family}/…</c> (lower case); otherwise null.</summary>
    internal static string? Family(Endpoint endpoint)
    {
        if (endpoint is not RouteEndpoint route)
        {
            return null;
        }

        var literals = route.RoutePattern.PathSegments
            .Take(2)
            .Select(segment => segment.IsSimple && segment.Parts[0] is RoutePatternLiteralPart literal ? literal.Content : null)
            .ToList();
        return literals.Count == 2 && string.Equals(literals[0], "api", StringComparison.OrdinalIgnoreCase)
            ? literals[1]?.ToLowerInvariant()
            : null;
    }

    private static string Describe(Endpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        var verb = methods is { Count: > 0 } ? string.Join("|", methods) + " " : string.Empty;
        return endpoint is RouteEndpoint { RoutePattern: RoutePattern pattern }
            ? $"{verb}{pattern.RawText}"
            : endpoint.DisplayName ?? "An endpoint";
    }
}
