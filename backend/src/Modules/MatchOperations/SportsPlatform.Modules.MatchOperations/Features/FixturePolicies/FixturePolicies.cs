using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.FixturePolicies;

/// <summary><c>/api/admin/v1/fixture-policies</c> (S10 D11): the request's tenant's fixture rules.</summary>
internal static class FixturePoliciesEndpoints
{
    /// <summary>The audit entity type of the fixture rules.</summary>
    public const string EntityType = "FixturePolicy";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) => admin.MapGroup("/fixture-policies").WithTags("Fixture policies");
}

/// <summary>
/// The tenant's fixture rules (S10 D11). <c>version</c> (also the <c>ETag</c>) is 0 while the tenant has the defaults and no
/// row: send it back with the first change.
/// </summary>
public sealed record FixturePolicyResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling EntrantConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int EntrantGapMinutes,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling VenueConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int VenueBufferMinutes,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    /// <summary>The version of the defaults, before the tenant's first change.</summary>
    public const uint DefaultsVersion = 0;

    /// <summary>The tenant's row as stored (after its save when there was one: the save reads the version back), or the defaults.</summary>
    public static FixturePolicyResponse From(MatchOperationsDbContext context, FixturePolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(context);
        var rules = policy?.ToRules() ?? FixtureRules.Default;
        return new(
            rules.EntrantConflict,
            rules.EntrantGapMinutes,
            rules.VenueConflict,
            rules.VenueBufferMinutes,
            policy is null ? DefaultsVersion : context.Entry(policy).Property<uint>(AuditColumns.Version).CurrentValue);
    }

    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>The audit metadata of a change of the fixture rules: every rule before and after.</summary>
public sealed record FixturePolicyAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling PreviousEntrantConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int PreviousEntrantGapMinutes,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling PreviousVenueConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int PreviousVenueBufferMinutes,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling EntrantConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int EntrantGapMinutes,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling VenueConflict,
    [property: PersonalData(PersonalDataClass.Internal)] int VenueBufferMinutes);

/// <summary>Reads the tenant's fixture rules (S10 D11).</summary>
public sealed class GetFixturePolicyHandler(MatchOperationsDbContext context)
{
    public async Task<FixturePolicyResponse> HandleAsync(CancellationToken cancellationToken) =>
        FixturePolicyResponse.From(context, await context.Set<FixturePolicy>().SingleOrDefaultAsync(cancellationToken));
}
