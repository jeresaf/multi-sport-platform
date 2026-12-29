using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;

/// <summary>Which failing checks a contest may start without, and why (S11 D11): kept permanently, so the reason must not contain personal data.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OverrideReadinessRequest(IReadOnlyList<ContestCheck>? Checks = null, string? Reason = null);

public sealed class OverrideReadinessRequestValidator : AbstractValidator<OverrideReadinessRequest>
{
    public OverrideReadinessRequestValidator()
    {
        RuleFor(request => request.Checks).NotEmpty().WithMessage("'checks' is required.")
            .Must(checks => checks is null || checks.Distinct().Count() == checks.Count).WithMessage("'checks' must name each check once.");
        RuleFor(request => request.Reason).ChangeReason();
    }
}

/// <summary><c>contest.readiness.override</c> (S11 D11), with the contest's row locked, so it is given for the schedule it names.</summary>
public sealed class OverrideReadinessHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    ContestReadiness readiness,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(ContestReadinessResponse? Readiness, ProblemHttpResult? Refusal)> HandleAsync(
        Guid contestId, OverrideReadinessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (checks, reason) = (request.Checks!, request.Reason!);

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.ContestEntityType, contestId, reason, new { checks });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var contest = await context.Set<Contest>()
            .FromSql($"SELECT *, xmin FROM operations.contests WHERE id = {contestId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return (null, MatchOperationsErrors.ContestNotFound.ToProblem());
        }

        var edition = await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return (null, edition.Error.ToProblem());
        }

        if (await readiness.OfAsync(contest, cancellationToken) is not { } current)
        {
            return (null, MatchOperationsErrors.ContestStatusInvalid.ToProblem());
        }

        audit.Describe(metadata: new { checks, scheduleVersion = contest.ScheduleVersion });
        var open = current.Checks.Where(c => c is { Overridable: true, Status: ContestCheckStatus.Failed }).Select(c => c.Check).ToHashSet();
        var refused = checks.Index().Where(c => !open.Contains(c.Item))
            .Select(c => new FieldError($"checks[{c.Index}]", MatchOperationsErrors.ContestCheckNotOverridable.Code)).ToList();
        if (refused.Count > 0)
        {
            var problem = MatchOperationsErrors.ContestCheckNotOverridable.ToProblem();
            problem.ProblemDetails.Extensions[ProblemFields.Errors] = refused;
            return (null, problem);
        }

        var now = timeProvider.GetUtcNow();
        context.AddRange(checks.Select(check => ContestReadinessOverride.Create(contest, check, reason, actor, now)));
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (await readiness.OfAsync(contest, CancellationToken.None), null);
    }
}

/// <summary><c>POST /api/admin/v1/contests/{contestId}/readiness/overrides</c>.</summary>
internal static class OverrideReadinessEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapPost("/readiness/overrides", HandleAsync)
        .WithName("OverrideContestReadiness")
        .WithSummary("Override readiness checks")
        .WithDescription(
            "Lets a contest that is still to start do so without the `checks` named, each FAILED now, with a `reason` (1–500 " +
            "characters, kept permanently, no personal data). An override covers the check whatever fails it, can't be withdrawn, and " +
            "ends when the contest is rescheduled. 422 CONTEST_CHECK_NOT_OVERRIDABLE lists in `errors` those that don't fail, are " +
            "overridden already, aren't asked for by the rules, or never can be: PARTICIPANTS_CONFIRMED and EDITION_IN_PROGRESS; " +
            "nothing is overridden then. A contest that has started, is over, postponed or cancelled is CONTEST_STATUS_INVALID. An " +
            "archived competition (FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no " +
            "change. Answers the contest's `readiness`.")
        .RequireAction(MatchOperationsActions.ContestReadinessOverride)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ValidateRequest<OverrideReadinessRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestStatusInvalid,
            MatchOperationsErrors.ContestCheckNotOverridable);

    private static async Task<Results<Ok<ContestReadinessResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, OverrideReadinessRequest request, OverrideReadinessHandler handler, CancellationToken cancellationToken)
    {
        var (readiness, refusal) = await handler.HandleAsync(contestId, request, cancellationToken);
        return refusal is not null ? refusal : TypedResults.Ok(readiness);
    }
}
