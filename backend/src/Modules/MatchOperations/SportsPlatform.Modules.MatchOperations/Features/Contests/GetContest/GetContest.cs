using System.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Settings;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.GetContest;

/// <summary><c>contest.read</c> (S11 D2): a published contest of the tenant, whatever its status or its competition's. Takes no lock.</summary>
public sealed class GetContestHandler(
    MatchOperationsDbContext context,
    FixtureReader reader,
    ContestReadiness readiness,
    ICompetitionStructure structures,
    ICompetitionDirectory competitions,
    ITenantSettings settings,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<Result<ContestResponse>> HandleAsync(Guid contestId, CancellationToken cancellationToken)
    {
        // One snapshot of the contest, so that its status, schedule and readiness agree while someone moves it.
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var contests = context.Set<Contest>().AsNoTracking().Where(c => c.Id == contestId && c.Publication == FixturePublication.Published);
        if (await contests.SingleOrDefaultAsync(cancellationToken) is not { } contest)
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A contest is read under a tenant.");
        var structure = await structures.GetAsync(contest.EditionId, cancellationToken)
            ?? throw new InvalidOperationException($"Contest {contestId} is of an unknown edition.");
        var edition = (await competitions.GetEditionsAsync([contest.EditionId], cancellationToken)).Single();
        var window = TimeSpan.FromMinutes(await settings.GetStartingSoonMinutesAsync(tenantId, cancellationToken));

        var fixture = (await reader.ReadAsync(structure, contests, cancellationToken)).Single();
        var now = timeProvider.GetUtcNow();
        return Result.Success(new ContestResponse(
            fixture.Id,
            new ContestCompetitionResponse(
                edition.Competition.Id, edition.Competition.Name, edition.Competition.ShortName, edition.Competition.Variant),
            new ContestEditionResponse(edition.Id, edition.Label),
            fixture.Stage,
            fixture.Round,
            fixture.Home,
            fixture.Away,
            fixture.Schedule,
            fixture.Venue,
            fixture.Status,
            ContestTiming.IsStartingSoon(fixture.Status, fixture.Schedule?.StartsAt, now, window),
            ContestTiming.IsLate(fixture.Status, fixture.Schedule?.StartsAt, now),
            contest.StartedAt,
            contest.EndedAt,
            ContestRulesVersion.For(structure.RulesVersions, contest, now).Version,
            contest.Coverage,
            await readiness.OfAsync(contest, cancellationToken),
            await reader.VersionsAsync(contestId, cancellationToken),
            await reader.StatusChangesAsync(contestId, cancellationToken),
            fixture.Version));
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}</c>.</summary>
internal static class GetContestEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet("", HandleAsync)
        .WithName("GetContest")
        .WithSummary("Get a contest")
        .WithDescription(
            "One published contest with its competition, edition, place in the structure, sides, schedule, venue and status, and its " +
            "`version` (also the `ETag`). One postponed, or cancelled while postponed, has no `schedule`. `startingSoon`: it hasn't started and does so within the " +
            "organisation's setting; `late`: it hasn't started more than 15 minutes after its planned start. `rulesVersion` is the " +
            "version of the edition's rules in force at its planned start, or the current one without a `schedule`; once that has passed and " +
            "it is still to start, the one in force now. The start fixes it, with `startedAt` and `coverage`. `readiness`, null unless it is still to start, has each check with whether it " +
            "PASSED, FAILED or is OVERRIDDEN and what is missing in `problems`: its sides and the edition always, and what the rules ask " +
            "for (approved lineups that are still valid, officials without another contest at that time, a venue that is open). " +
            "`scheduleVersions` and `statusChanges` are its history, newest first. A draft, or an unknown one, is CONTEST_NOT_FOUND, " +
            "or AUTH_FORBIDDEN to someone whose role isn't tenant-wide: neither is under a competition. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.ContestRead)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(MatchOperationsErrors.ContestNotFound);

    private static async Task<Results<Ok<ContestResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, GetContestHandler handler, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(contestId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
