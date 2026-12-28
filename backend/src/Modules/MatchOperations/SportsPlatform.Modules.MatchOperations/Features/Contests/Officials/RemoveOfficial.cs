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
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>Why an official is removed (S11 D5): kept permanently, so it must not contain personal data.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RemoveOfficialRequest(string? Reason = null);

public sealed class RemoveOfficialRequestValidator : AbstractValidator<RemoveOfficialRequest>
{
    public RemoveOfficialRequestValidator() => RuleFor(request => request.Reason).ChangeReason();
}

/// <summary><c>contest.official.remove</c> (S11 D5), under <c>operations.officials:&lt;tenantId&gt;</c>: the assignment stays, closed.</summary>
public sealed class RemoveOfficialHandler(
    MatchOperationsDbContext context,
    OfficialChanges changes,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid contestId, Guid assignmentId, RemoveOfficialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("An official is removed under the request's tenant.");
        var reason = request.Reason!;

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(OfficialChanges.EntityType, assignmentId, reason, new { contestId });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var (_, _, refusal) = await changes.LockAsync(tenantId, contestId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var assignment = await context.Set<ContestOfficial>()
            .SingleOrDefaultAsync(o => o.Id == assignmentId && o.ContestId == contestId, cancellationToken);
        if (assignment is null)
        {
            return MatchOperationsErrors.OfficialAssignmentNotFound.ToProblem();
        }

        audit.Describe(metadata: new { contestId, personId = assignment.PersonId, role = assignment.Role });
        if (assignment.Status != OfficialAssignmentStatus.Assigned)
        {
            return MatchOperationsErrors.OfficialAssignmentRemoved.ToProblem();
        }

        assignment.Remove(reason, actor, timeProvider.GetUtcNow());
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}

/// <summary><c>POST /api/admin/v1/contests/{contestId}/officials/{assignmentId}/remove</c>.</summary>
internal static class RemoveOfficialEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapPost("/officials/{assignmentId:guid}/remove", HandleAsync)
        .WithName("RemoveContestOfficial")
        .WithSummary("Remove an official")
        .WithDescription(
            "Ends an official's assignment, with its `reason` (1–500 characters, kept permanently, no personal data). It stays in the " +
            "contest's officials as REMOVED, and the person can be assigned again, in another role too. Already removed is 409 " +
            "OFFICIAL_ASSIGNMENT_REMOVED. A contest that has ended, or is abandoned or cancelled (CONTEST_STATUS_INVALID), an archived " +
            "competition (FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change.")
        .RequireAction(MatchOperationsActions.ContestOfficialRemove)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ValidateRequest<RemoveOfficialRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, CommonErrors.ReasonRequired, MatchOperationsErrors.ContestNotFound,
            MatchOperationsErrors.OfficialAssignmentNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestStatusInvalid,
            MatchOperationsErrors.OfficialAssignmentRemoved, MatchOperationsErrors.ContestConcurrencyConflict);

    private static async Task<Results<Ok<ContestOfficialResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, Guid assignmentId, RemoveOfficialRequest request, RemoveOfficialHandler handler, ListOfficialsHandler read,
        CancellationToken cancellationToken) =>
        await handler.HandleAsync(contestId, assignmentId, request, cancellationToken) is { } refusal
            ? refusal
            // Committed: a client hanging up now changes nothing.
            : TypedResults.Ok(await read.GetAsync(assignmentId, CancellationToken.None));
}
