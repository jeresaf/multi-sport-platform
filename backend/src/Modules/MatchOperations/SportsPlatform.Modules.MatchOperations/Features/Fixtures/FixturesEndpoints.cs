using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary><c>/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures</c> (S10 D19): one edition's fixtures.</summary>
internal static class FixturesEndpoints
{
    /// <summary>The route value every route is scoped by.</summary>
    public const string CompetitionIdRouteValue = "competitionId";

    /// <summary>The audit entity type of an edition, as Competitions names it.</summary>
    public const string EditionEntityType = "Edition";

    /// <summary>The audit entity type of a fixture.</summary>
    public const string ContestEntityType = "Contest";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup($"/competitions/{{{CompetitionIdRouteValue}:guid}}/editions/{{editionId:guid}}/fixtures").WithTags("Fixtures");

    /// <summary>A fixture's address, for <c>Location</c>.</summary>
    public static string PathOf(Guid competitionId, Guid editionId, Guid contestId) =>
        $"/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/{contestId}";
}

/// <summary>What the changes to a tenant's fixtures share (S10 D17).</summary>
internal static class FixtureChanges
{
    /// <summary>
    /// Holds <c>operations.fixtures:&lt;tenantId&gt;</c> until the transaction ends. Taken before the structure is read:
    /// conflicts span editions, and a second command sees what the first committed.
    /// </summary>
    public static async Task LockAsync(MatchOperationsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = LockKeyOf(tenantId);
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>
    /// Holds the contest's row until the transaction ends, which every change of a published contest does before it reads it (S11
    /// D14): after <see cref="LockAsync"/> where a command takes both.
    /// </summary>
    public static Task LockContestAsync(MatchOperationsDbContext context, Guid contestId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE id = {contestId} FOR UPDATE", cancellationToken);

    /// <summary>As <see cref="LockContestAsync"/>, for every contest of an edition, always in the same order.</summary>
    public static Task LockContestsOfAsync(MatchOperationsDbContext context, Guid editionId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE edition_id = {editionId} ORDER BY id FOR UPDATE", cancellationToken);

    public static string LockKeyOf(Guid tenantId) => $"operations.fixtures:{tenantId}";

    /// <summary>Why a fixture can't be put at <paramref name="venue"/> (null when it is unknown), or null when it can (D8).</summary>
    public static FieldRefusal? CheckVenue(VenueSummary? venue) => venue?.Status switch
    {
        null => new(MatchOperationsErrors.FixtureVenueNotFound, "venueId"),
        VenueStatus.Closed or VenueStatus.Archived => new(MatchOperationsErrors.FixtureVenueUnavailable, "venueId"),
        _ => null,
    };

    /// <summary>The tenant's time zone: what a fixture without a venue is local to (D8).</summary>
    public static async Task<string> GetTimeZoneAsync(this ITenantAccess tenantAccess, Guid tenantId, CancellationToken cancellationToken) =>
        (await tenantAccess.GetAccessAsync(tenantId, cancellationToken))?.TimeZone
            ?? throw new InvalidOperationException($"Tenant {tenantId} is unknown.");

    /// <summary>The day it is at <paramref name="now"/> by the tenant's clocks (Q88).</summary>
    public static async Task<DateOnly> GetDayAsync(
        this ITenantAccess tenantAccess, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenantAccess.GetTimeZoneAsync(tenantId, cancellationToken));
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }
}
