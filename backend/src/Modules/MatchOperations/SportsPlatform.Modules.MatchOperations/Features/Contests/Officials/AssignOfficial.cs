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
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>
/// Who officiates (S11 D5): the person, and an official role's code of the sport definition. <c>reviewed</c> confirms what
/// <c>OFFICIAL_REVIEW_REQUIRED</c> lists.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignOfficialRequest(Guid? PersonId = null, string? Role = null, bool? Reviewed = null);

public sealed class AssignOfficialRequestValidator : AbstractValidator<AssignOfficialRequest>
{
    public AssignOfficialRequestValidator()
    {
        RuleFor(request => request.PersonId).NotEmpty().WithMessage("'personId' is required.");
        RuleFor(request => request.Role).NotEmpty().WithMessage("'role' is required.")
            .MaximumLength(Contest.CodeMaxLength).WithMessage($"'role' must be at most {Contest.CodeMaxLength} characters.");
    }
}

/// <summary>
/// <c>contest.official.assign</c> (S11 D4, D5), under <c>operations.officials:&lt;tenantId&gt;</c>: a person in one of the
/// definition's official roles, at most its <c>max</c> of them, who isn't at another contest at that time. A contest without
/// a time overlaps none. What <see cref="OfficialChecks.ReviewsAsync"/> finds needs confirming, and is audited either way.
/// </summary>
public sealed class AssignOfficialHandler(
    MatchOperationsDbContext context,
    OfficialChanges changes,
    OfficialChecks checks,
    IPeopleDirectory people,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(Guid? AssignmentId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid contestId, AssignOfficialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("An official is assigned under the request's tenant.");
        var (personId, role) = (request.PersonId!.Value, request.Role!);

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(OfficialChanges.EntityType, metadata: new { contestId, personId, role });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var (contest, edition, refusal) = await changes.LockAsync(tenantId, contestId, cancellationToken);
        if (refusal is not null)
        {
            return (null, refusal);
        }

        if (await checks.FindRoleAsync(edition!.RulesVersions, contest!, role, cancellationToken) is not { } defined)
        {
            return Refuse(MatchOperationsErrors.OfficialRoleUnknown, "role");
        }

        if (await CapabilityAsync(personId, contest!.Variant, role, cancellationToken) is not { } capability)
        {
            return Refuse(MatchOperationsErrors.OfficialNotQualified, "personId");
        }

        var assigned = await context.Set<ContestOfficial>().AsNoTracking()
            .Where(o => o.ContestId == contestId && o.Status == OfficialAssignmentStatus.Assigned)
            .Select(o => new { o.PersonId, o.Role })
            .ToListAsync(cancellationToken);
        if (assigned.Any(o => o.PersonId == personId))
        {
            return Refuse(MatchOperationsErrors.OfficialAlreadyAssigned, "personId");
        }

        if (assigned.Count(o => o.Role == role) >= defined.Max)
        {
            return Refuse(MatchOperationsErrors.OfficialRoleFull, "role");
        }

        if ((await checks.ConflictsAsync(contest, [personId], cancellationToken)).GetValueOrDefault(personId) is { } conflict)
        {
            var problem = new FieldRefusal(MatchOperationsErrors.OfficialConflict, "personId").ToProblem();
            problem.ProblemDetails.Extensions[OfficialConflictProblem.ConflictExtension] = conflict;
            return (null, problem);
        }

        var reviews = (await checks.ReviewsAsync(
            contest, new Dictionary<Guid, DateOnly?> { [personId] = capability.LicenceValidUntil }, cancellationToken)).GetValueOrDefault(personId) ?? [];
        audit.Describe(metadata: new
        {
            contestId,
            personId,
            role,
            reviewed = request.Reviewed == true,
            reviews = reviews.Select(r => new { r.Code, teamId = r.Team?.Id }),
        });
        if (reviews.Count > 0 && request.Reviewed != true)
        {
            var problem = new FieldRefusal(MatchOperationsErrors.OfficialReviewRequired, "reviewed").ToProblem();
            problem.ProblemDetails.Extensions[OfficialReviewProblem.ReviewsExtension] = reviews;
            return (null, problem);
        }

        var assignment = ContestOfficial.Assign(
            contestId, personId, role, capability.Grade, capability.LicenceValidUntil, actor, timeProvider.GetUtcNow());
        context.Add(assignment);
        audit.Describe(entityId: assignment.Id);
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (assignment.Id, null);
    }

    private static (Guid?, ProblemHttpResult?) Refuse(Error error, string field) => (null, new FieldRefusal(error, field).ToProblem());

    /// <summary>The active capability of an active person for the role, or null.</summary>
    private async Task<OfficialCapabilitySummary?> CapabilityAsync(Guid personId, string variant, string role, CancellationToken cancellationToken)
    {
        var person = (await people.GetSummariesAsync([personId], cancellationToken)).SingleOrDefault();
        return person?.Status != PersonStatus.Active
            ? null
            : (await people.GetRoleProfilesAsync([personId], variant, cancellationToken)).SingleOrDefault()?.OfficialCapabilities
                .SingleOrDefault(c => c.Role == role && c.Status == RoleProfileStatus.Active);
    }
}

/// <summary><c>POST /api/admin/v1/contests/{contestId}/officials</c>.</summary>
internal static class AssignOfficialEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapPost("/officials", HandleAsync)
        .WithName("AssignContestOfficial")
        .WithSummary("Assign an official")
        .WithDescription(
            "Assigns a person to a published contest in one of the sport's official roles, and keeps the grade and the licence's last " +
            "day they have now. The person must be active and hold that role in an active official profile for the sport (422 " +
            "OFFICIAL_NOT_QUALIFIED); a role the sport doesn't have is 422 OFFICIAL_ROLE_UNKNOWN. 409: OFFICIAL_ALREADY_ASSIGNED (one " +
            "role each), OFFICIAL_ROLE_FULL (the sport's most for it), OFFICIAL_CONFLICT (another contest at that time, in `conflict`; its " +
            "`contest` is null when you may not read it). A contest that has ended, or is abandoned or cancelled, is " +
            "CONTEST_STATUS_INVALID; a postponed one takes officials without a check of its time. An archived competition " +
            "(FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. When nothing " +
            "refuses, 422 OFFICIAL_REVIEW_REQUIRED lists in `reviews` what is to be confirmed, until it is sent again with `reviewed: " +
            "true`: LICENCE_EXPIRED (before the contest's day; today without one) and TEAM_INVOLVED (a player or staff member of " +
            "`team`, one of the two, on that day).")
        .RequireAction(MatchOperationsActions.ContestOfficialAssign)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ValidateRequest<AssignOfficialRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestStatusInvalid,
            MatchOperationsErrors.OfficialRoleUnknown, MatchOperationsErrors.OfficialNotQualified,
            MatchOperationsErrors.OfficialAlreadyAssigned, MatchOperationsErrors.OfficialRoleFull, MatchOperationsErrors.OfficialConflict,
            MatchOperationsErrors.OfficialReviewRequired)
        .ProducesProblem<OfficialConflictProblem>(StatusCodes.Status409Conflict)
        .ProducesProblem<OfficialReviewProblem>(StatusCodes.Status422UnprocessableEntity);

    private static async Task<Results<Created<ContestOfficialResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, AssignOfficialRequest request, AssignOfficialHandler handler, ListOfficialsHandler read, CancellationToken cancellationToken)
    {
        var (assignmentId, refusal) = await handler.HandleAsync(contestId, request, cancellationToken);
        return refusal is not null
            ? refusal
            // Committed: a client hanging up now changes nothing.
            : TypedResults.Created($"/api/admin/v1/contests/{contestId}/officials", await read.GetAsync(assignmentId!.Value, CancellationToken.None));
    }
}
