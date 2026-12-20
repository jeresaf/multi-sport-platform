using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;

/// <summary>
/// <c>roster.eligibility.recheck</c> (S09 D11): evaluates every active entry of a roster again, in any status, and records
/// the results. Under the rosters lock, with the checks entry changes take on the competition, the edition and the
/// registration; it decides nothing, so it takes no version and isn't audited.
/// </summary>
public sealed class RecheckEligibilityHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    RosterEligibility eligibility,
    TenantToday tenantToday,
    ITenantContext tenantContext)
{
    public async Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> RecheckAsync(
        RosterRoute route, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A roster changes under the request's tenant.");
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        var (location, notFound) = await RosterChanges.LocateAsync(context, teams, route, cancellationToken);
        if (location is null)
        {
            return (null, notFound);
        }

        var (edition, roster, refusal) = await RosterChanges.LoadForChangeAsync(context, location, cancellationToken);
        if (roster is null)
        {
            return (null, refusal);
        }

        await eligibility.EvaluateAsync(edition!, roster, roster.Entries, await tenantToday.GetAsync(cancellationToken), cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        return (location, null);
    }
}

/// <summary><c>POST …/rosters/{rosterId}/eligibility/recheck</c>, the same through either door.</summary>
internal static class RecheckEligibilityEndpoint
{
    public static void Map(
        IEndpointRouteBuilder group, string path, Func<HttpContext, Guid, RosterRoute> routeOf, bool competitionDoor, string doorNote)
    {
        var door = competitionDoor ? string.Empty : "Team";
        Error[] doorErrors = competitionDoor ? [] : [CompetitionsErrors.CompetitionTeamNotFound];
        group.MapPost($"{path}/eligibility/recheck", (
                    Guid rosterId, HttpContext httpContext, RecheckEligibilityHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                RostersEndpoints.AnswerAsync(reader, httpContext, () => handler.RecheckAsync(routeOf(httpContext, rosterId), cancellationToken)))
            .WithName($"Recheck{door}RosterEligibility")
            .WithSummary(competitionDoor ? "Check a roster's eligibility again" : "Check the eligibility of the team's roster again")
            .WithDescription(
                "Evaluates every active entry again on the roster's day (membership in the team, age on the edition's reference " +
                "date, minors' consent) and records the results, in any status: each entry's `eligibility` is then the new " +
                "evaluation. Registry announces no change of a date of birth or a consent, so this is how they reach a roster. " +
                "Decides nothing and isn't audited. The team must still be an entrant (else 409 ROSTER_ENTRANT_REMOVED), the " +
                "competition not archived (COMPETITION_ARCHIVED) and the edition not cancelled (EDITION_STATUS_INVALID). " + doorNote +
                " Answers the roster as GET …/rosters/{rosterId} does.")
            .Door(CompetitionsActions.RosterEligibilityRecheck, competitionDoor)
            .ReturnsETag()
            .ProducesErrors([
                CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
                CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RosterNotFound, CompetitionsErrors.RosterEntrantRemoved,
                .. doorErrors]);
    }
}
