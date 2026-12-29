using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>A side's lineup over time (S11 D6), newest first; both lists are empty until the first submission.</summary>
public sealed record LineupHistoryResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupRevisionResponse> Revisions,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupStatusChangeResponse> StatusChanges);

/// <summary>A selection as submitted or changed late; <c>reason</c> is a late change's.</summary>
public sealed record LineupRevisionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Revision,
    [property: PersonalData(PersonalDataClass.Internal)] LineupRevisionKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] int RulesVersion,
    [property: PersonalData(PersonalDataClass.Internal)] bool ShortConfirmed,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupPlayerResponse> Starters,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupPlayerResponse> Bench,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupStaffResponse> Staff,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>A move of the lineup at <c>revision</c>; <c>reason</c> is a return's.</summary>
public sealed record LineupStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Revision,
    [property: PersonalData(PersonalDataClass.Internal)] LineupStatus From,
    [property: PersonalData(PersonalDataClass.Internal)] LineupStatus To,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary><c>lineup.read</c>: one side's revisions and moves, for a published contest. People are named as Registry names them now.</summary>
public sealed class ListLineupHistoryHandler(MatchOperationsDbContext context, IPeopleDirectory people)
{
    public async Task<Result<LineupHistoryResponse>> HandleAsync(Guid contestId, ContestSide side, CancellationToken cancellationToken)
    {
        if (!await context.Set<Contest>().AnyAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken))
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        var lineup = context.Set<ContestLineup>().Where(l => l.ContestId == contestId && l.Side == side).Select(l => l.Id);
        var revisions = (await context.Set<ContestLineupRevision>().AsNoTracking()
                .Where(r => lineup.Contains(r.LineupId))
                .OrderByDescending(r => r.Revision)
                .ToListAsync(cancellationToken))
            .Select(r => (Row: r, Selection: r.ToSelection())).ToList();
        var changes = await context.Set<ContestLineupStatusChange>().AsNoTracking()
            .Where(c => lineup.Contains(c.LineupId))
            .OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
            .Select(c => new LineupStatusChangeResponse(c.Revision, c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))
            .ToListAsync(cancellationToken);

        // People are never deleted, so each has a name.
        Guid[] ids =
        [
            .. revisions.SelectMany(r => r.Selection.Starters.Concat(r.Selection.Bench).Select(p => p.PersonId)
                .Concat(r.Selection.Staff.Select(s => s.PersonId))).Distinct(),
        ];
        var named = ids.Length == 0 ? [] : (await people.GetSummariesAsync(ids, cancellationToken)).ToDictionary(p => p.Id);
        return Result.Success(new LineupHistoryResponse(
            [
                .. revisions.Select(r => new LineupRevisionResponse(
                    r.Row.Revision,
                    r.Row.Kind,
                    r.Row.RulesVersion,
                    r.Row.ShortConfirmed,
                    [.. r.Selection.Starters.Select(p => LineupPlayerResponse.Of(p, named))],
                    [.. r.Selection.Bench.Select(p => LineupPlayerResponse.Of(p, named))],
                    [.. r.Selection.Staff.Select(s => new LineupStaffResponse(LineupPersonResponse.Of(named[s.PersonId]), s.Role))],
                    r.Row.Reason,
                    r.Row.ActorKind,
                    r.Row.ActorId,
                    r.Row.OccurredAt)),
            ],
            changes));
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}/lineups/{home|away}/history</c>.</summary>
internal static class ListLineupHistoryEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet(LineupRoutes.OfSide + "/history", HandleAsync)
        .WithName("ListContestLineupHistory")
        .WithSummary("Get a side's lineup history")
        .WithDescription(
            "The `home` or `away` side's lineup over time, newest first: `revisions`, each a whole selection as it was submitted " +
            "(SUBMIT) or changed late (LATE_CHANGE), with the rules version it was checked under, and `statusChanges`, every move with " +
            "a return's reason. Who did it is `actorKind` and `actorId`. Names, and whether someone is a minor, are as they are now. " +
            "Both lists are empty until the first submission; a draft's saves aren't kept. A contest that isn't published, or an " +
            "unknown one, is CONTEST_NOT_FOUND. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.LineupRead)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ProducesErrors(MatchOperationsErrors.ContestNotFound);

    private static async Task<Results<Ok<LineupHistoryResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, string side, ListLineupHistoryHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(contestId, LineupRoutes.SideOf(side), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
