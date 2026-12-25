using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.DiscardFixture;

/// <summary>
/// <c>fixture.discard</c> (S10 D7): deletes a draft added by hand, of an earlier draw too, under
/// <c>operations.fixtures:&lt;tenantId&gt;</c>. A generated draft stays: generating would only bring it back.
/// </summary>
public sealed class DiscardFixtureHandler(
    MatchOperationsDbContext context, FixtureEditions editions, ITenantContext tenantContext, AuditScope audit)
{
    public async Task<Result> HandleAsync(
        Guid competitionId, Guid editionId, Guid contestId, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is deleted under the request's tenant.");

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.ContestEntityType, contestId, metadata: new { editionId });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var edition = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (edition.IsFailure)
        {
            return Result.Failure(edition.Error);
        }

        var contest = await context.Set<Contest>().Include(c => c.Participants)
            .SingleOrDefaultAsync(c => c.Id == contestId && c.EditionId == editionId, cancellationToken);
        if (contest is null)
        {
            return Result.Failure(MatchOperationsErrors.ContestNotFound);
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return Result.Failure(MatchOperationsErrors.ContestConcurrencyConflict);
        }

        if (contest.Publication != FixturePublication.Draft)
        {
            return Result.Failure(MatchOperationsErrors.FixturePublicationInvalid);
        }

        if (contest.Source != ContestSource.Manual)
        {
            return Result.Failure(MatchOperationsErrors.FixtureNotManual);
        }

        // The row goes, so the audit keeps what it was.
        audit.Describe(metadata: new
        {
            editionId,
            roundId = contest.RoundId,
            homeRegistrationId = contest.Participants.Single(p => p.Side == ContestSide.Home).RegistrationId,
            awayRegistrationId = contest.Participants.Single(p => p.Side == ContestSide.Away).RegistrationId,
        });
        context.Remove(contest);
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure(saved.Error);
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return Result.Success();
    }
}

/// <summary><c>DELETE …/fixtures/{contestId}</c>.</summary>
internal static class DiscardFixtureEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapDelete("/{contestId:guid}", HandleAsync)
        .WithName("DiscardFixture")
        .WithSummary("Delete an extra fixture's draft")
        .WithDescription(
            "Deletes a draft that was added by hand (`source` MANUAL). A generated draft is 409 FIXTURE_NOT_MANUAL (generating " +
            "would bring it back), a published fixture 409 FIXTURE_PUBLICATION_INVALID. An archived competition " +
            "(FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. Send " +
            "`If-Match` from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the fixture changed since. Answers 204.")
        .RequireAction(MatchOperationsActions.FixtureDiscard)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsIfMatch()
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.ContestNotFound,
            MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
            MatchOperationsErrors.ContestConcurrencyConflict, MatchOperationsErrors.FixturePublicationInvalid,
            MatchOperationsErrors.FixtureNotManual);

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid contestId,
        DiscardFixtureHandler handler,
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var discarded = await handler.HandleAsync(competitionId, editionId, contestId, ifMatch, cancellationToken);
        return discarded.IsSuccess ? TypedResults.NoContent() : discarded.Error.ToProblem();
    }
}
