using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.TeamPolicies;

/// <summary><c>/api/admin/v1/team-policies</c> (S08 D11): the request's tenant's team rules.</summary>
internal static class TeamPoliciesEndpoints
{
    public const string Tag = "Team policies";

    /// <summary>The audit entity type of the team rules.</summary>
    public const string EntityType = "TeamPolicy";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) => admin.MapGroup("/team-policies").WithTags(Tag);
}

/// <summary>
/// The tenant's team rules (S08 D11, D18: <c>INTERNAL</c>). <c>version</c> (also the <c>ETag</c>) is 0 while the tenant
/// has the defaults and no row: send it back with the first change.
/// </summary>
public sealed record TeamPolicyResponse(
    [property: PersonalData(PersonalDataClass.Internal)] MembershipConcurrency MembershipConcurrency,
    [property: PersonalData(PersonalDataClass.Internal)] ShirtNumberClash ShirtNumberClash,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    /// <summary>The version of the defaults, before the tenant's first change.</summary>
    public const uint DefaultsVersion = 0;

    public static TeamPolicyResponse Defaults { get; } =
        new(MembershipPolicy.Default.Concurrency, MembershipPolicy.Default.ShirtNumberClash, DefaultsVersion);

    /// <summary>The tenant's row as stored (after its save when there was one: the save reads the version back), or the defaults.</summary>
    public static TeamPolicyResponse From(TeamOperationsDbContext context, TeamPolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(context);
        return policy is null
            ? Defaults
            : new(policy.MembershipConcurrency, policy.ShirtNumberClash, context.Entry(policy).Property<uint>(AuditColumns.Version).CurrentValue);
    }

    /// <summary>The <c>ETag</c>: the quoted version.</summary>
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>The audit metadata of a change of the team rules: both rules before and after.</summary>
public sealed record TeamPolicyAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] MembershipConcurrency PreviousMembershipConcurrency,
    [property: PersonalData(PersonalDataClass.Internal)] ShirtNumberClash PreviousShirtNumberClash,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipConcurrency MembershipConcurrency,
    [property: PersonalData(PersonalDataClass.Internal)] ShirtNumberClash ShirtNumberClash);

/// <summary>Reads the tenant's team rules (S08 D11).</summary>
public sealed class GetTeamPolicyHandler(TeamOperationsDbContext context)
{
    public async Task<TeamPolicyResponse> HandleAsync(CancellationToken cancellationToken) =>
        TeamPolicyResponse.From(context, await context.Set<TeamPolicy>().SingleOrDefaultAsync(cancellationToken));
}
