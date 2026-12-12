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
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitionStatusChanges;

/// <summary>One row of a competition's status history (S09 D2; D19: the history and its reasons are internal).</summary>
public sealed record CompetitionStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] CompetitionStatus? FromStatus,
    [property: PersonalData(PersonalDataClass.Internal)] CompetitionStatus ToStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

public sealed record ListCompetitionStatusChangesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<CompetitionStatusChangeResponse> Items);

/// <summary>A competition's whole status history, newest first (S09 D18); a competition has few rows, so it is not paged.</summary>
public sealed class ListCompetitionStatusChangesHandler(CompetitionsDbContext context)
{
    public async Task<Result<ListCompetitionStatusChangesResponse>> HandleAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        if (!await context.Set<Competition>().AnyAsync(c => c.Id == competitionId, cancellationToken))
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        var items = await context.Set<CompetitionStatusChange>().AsNoTracking()
            .Where(c => c.CompetitionId == competitionId)
            .OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
            .Select(c => new CompetitionStatusChangeResponse(
                c.Id, c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))
            .ToListAsync(cancellationToken);
        return Result.Success(new ListCompetitionStatusChangesResponse(items));
    }
}

internal static class ListCompetitionStatusChangesEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapGet("/{competitionId:guid}/status-changes", HandleAsync)
        .WithName("ListCompetitionStatusChanges")
        .WithSummary("List a competition's status history")
        .WithDescription("Every status the competition has had, newest first, with who changed it, when and why.")
        .RequireAction(CompetitionsActions.CompetitionRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ProducesErrors(CompetitionsErrors.CompetitionNotFound);

    private static async Task<Results<Ok<ListCompetitionStatusChangesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        ListCompetitionStatusChangesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
