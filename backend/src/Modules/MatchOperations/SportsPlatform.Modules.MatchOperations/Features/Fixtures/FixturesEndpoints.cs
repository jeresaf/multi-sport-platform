using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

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
        var key = $"operations.fixtures:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
