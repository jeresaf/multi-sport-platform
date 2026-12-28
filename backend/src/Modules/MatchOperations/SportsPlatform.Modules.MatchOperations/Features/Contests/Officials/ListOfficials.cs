using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary><c>contest.read</c>: a published contest's officials, and the one a change answers. Takes no lock.</summary>
public sealed class ListOfficialsHandler(MatchOperationsDbContext context, IPeopleDirectory people, OfficialChecks checks)
{
    public async Task<Result<ContestOfficialsResponse>> HandleAsync(Guid contestId, CancellationToken cancellationToken)
    {
        var contest = await context.Set<Contest>().AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken);
        if (contest is null)
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        var officials = await context.Set<ContestOfficial>().AsNoTracking().Where(o => o.ContestId == contestId).ToListAsync(cancellationToken);
        return Result.Success(new ContestOfficialsResponse(await DescribeAsync(
            contest,
            [
                .. officials.Where(o => o.Status == OfficialAssignmentStatus.Assigned).OrderBy(o => o.AssignedAt).ThenBy(o => o.Id),
                .. officials.Where(o => o.Status == OfficialAssignmentStatus.Removed).OrderByDescending(o => o.RemovedAt).ThenBy(o => o.Id),
            ],
            cancellationToken)));
    }

    /// <summary>One assignment, which exists: rows are never deleted.</summary>
    public async Task<ContestOfficialResponse> GetAsync(Guid assignmentId, CancellationToken cancellationToken)
    {
        var official = await context.Set<ContestOfficial>().AsNoTracking().SingleAsync(o => o.Id == assignmentId, cancellationToken);
        var contest = await context.Set<Contest>().AsNoTracking().SingleAsync(c => c.Id == official.ContestId, cancellationToken);
        return (await DescribeAsync(contest, [official], cancellationToken))[0];
    }

    private async Task<IReadOnlyList<ContestOfficialResponse>> DescribeAsync(
        Contest contest, IReadOnlyList<ContestOfficial> officials, CancellationToken cancellationToken)
    {
        if (officials.Count == 0)
        {
            return [];
        }

        // People are never deleted, so each has a name.
        var names = (await people.GetSummariesAsync([.. officials.Select(o => o.PersonId).Distinct()], cancellationToken))
            .ToDictionary(p => p.Id, p => p.DisplayName);
        var flags = await checks.FlagsAsync(contest, [.. officials.Where(o => o.Status == OfficialAssignmentStatus.Assigned)], cancellationToken);
        return
        [
            .. officials.Select(o => new ContestOfficialResponse(
                o.Id,
                new OfficialPersonResponse(o.PersonId, names[o.PersonId]),
                o.Role,
                o.Status,
                o.Grade,
                o.LicenceValidUntil,
                o.AssignedByKind,
                o.AssignedById,
                o.AssignedAt,
                o.Status == OfficialAssignmentStatus.Assigned ? flags.GetValueOrDefault(o.PersonId) ?? [] : [],
                o is { RemovalReason: { } reason, RemovedByKind: { } kind, RemovedById: { } id, RemovedAt: { } at }
                    ? new OfficialRemovalResponse(reason, kind, id, at)
                    : null)),
        ];
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}/officials</c>.</summary>
internal static class ListOfficialsEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet("/officials", HandleAsync)
        .WithName("ListContestOfficials")
        .WithSummary("List a contest's officials")
        .WithDescription(
            "The officials assigned to a published contest, in the order they were assigned, then the removed ones, the latest first, " +
            "with the reason. `grade` and `licenceValidUntil` are as they were when the official was assigned. " +
            "`flags` says what stands against each one assigned now, whether or not it was confirmed: CONFLICT (another contest at that " +
            "time, in `conflict`; its `contest` is null when you may not read it), LICENCE_EXPIRED (the licence they have now, before " +
            "the contest's day; today without one) and TEAM_INVOLVED (they belong to `team`). A contest that has ended, or is " +
            "abandoned or cancelled, flags none. A draft, or an unknown " +
            "contest, is CONTEST_NOT_FOUND. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.ContestRead)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ProducesErrors(MatchOperationsErrors.ContestNotFound);

    private static async Task<Results<Ok<ContestOfficialsResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, ListOfficialsHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(contestId, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
