using System.Text.Json.Serialization;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;

/// <summary>
/// Why an entry's evaluation is overridden (<c>reason</c>, audit <c>REQUIRED_WITH_REASON</c>: kept permanently and not
/// redacted, so no personal data) and its optional last day (<c>expiresOn</c>, the organisation's date, today or later).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OverrideEligibilityRequest(string? Reason, DateOnly? ExpiresOn = null);

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class OverrideEligibilityRequestValidator : AbstractValidator<OverrideEligibilityRequest>
{
    public OverrideEligibilityRequestValidator() => RuleFor(request => request.Reason).ReasonText("reason");
}

/// <summary>
/// <c>roster.eligibility.override</c> (S09 D11, T4b2): a competition manager overrides an active entry's latest evaluation,
/// <c>INELIGIBLE</c> or <c>CONDITIONAL</c>, in any roster status, under the rosters lock and with the checks recheck takes.
/// An <c>ELIGIBLE</c> or never evaluated entry, and a missing consent under <c>REQUIRED</c>, are
/// <c>ELIGIBILITY_OVERRIDE_NOT_ALLOWED</c>. The roster row doesn't change, so it takes no version.
/// </summary>
public sealed class OverrideEligibilityHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> OverrideAsync(
        RosterRoute route, Guid entryId, OverrideEligibilityRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A roster changes under the request's tenant.");
        var reason = request.Reason!.Trim();

        // Described before anything can refuse, so a refused override is audited.
        audit.Describe(RostersEndpoints.EntityType, route.RosterId, reason, new { entryId, request.ExpiresOn });

        var today = await tenantToday.GetAsync(cancellationToken);
        if (request.ExpiresOn is { } last && last < today)
        {
            return (null, new ValidationResult([
                new ValidationFailure(nameof(request.ExpiresOn), "'expiresOn' must be today or later (the organisation's date)."),
            ]).ToProblem(CommonErrors.InvalidRequest));
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        var (location, notFound) = await RosterChanges.LocateAsync(context, teams, route, cancellationToken);
        if (location is null)
        {
            return (null, notFound);
        }

        var (_, roster, refusal) = await RosterChanges.LoadForChangeAsync(context, location, cancellationToken);
        if (roster is null)
        {
            return (null, refusal);
        }

        var entry = roster.Entries.FirstOrDefault(e => e.Id == entryId);
        if (entry is null)
        {
            return (null, CompetitionsErrors.RosterEntryNotFound.ToProblem());
        }

        if (!entry.IsActive)
        {
            return (null, CompetitionsErrors.RosterEntryRemoved.ToProblem());
        }

        var latest = await RosterEligibility.LatestAsync(context, [entry.Id], cancellationToken);
        if (!latest.TryGetValue(entry.Id, out var evaluation))
        {
            return (null, CompetitionsErrors.EligibilityOverrideNotAllowed.ToProblem("The entry hasn't been evaluated yet: check it again first."));
        }

        var barrier = EligibilityOverrides.BarrierOf(evaluation);
        if (barrier != OverrideBarrier.None)
        {
            return (null, CompetitionsErrors.EligibilityOverrideNotAllowed.ToProblem(barrier == OverrideBarrier.AlreadyEligible
                ? "The entry is eligible: there's nothing to override."
                : "A minor's consent is required and missing; the law requires it, so it can't be overridden."));
        }

        audit.Describe(metadata: new
        {
            entryId,
            entry.PersonId,
            overriddenResult = evaluation.Result,
            overriddenReasons = evaluation.Reasons,
            request.ExpiresOn,
        });
        context.Add(new EligibilityOverride(evaluation, reason, request.ExpiresOn, actor.ActorId, timeProvider.GetUtcNow()));
        var saved = await RosterChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (location, null);
    }
}

/// <summary><c>POST …/rosters/{rosterId}/entries/{entryId}/eligibility/override</c>: the competition's door only.</summary>
internal static class OverrideEligibilityEndpoint
{
    public static void Map(IEndpointRouteBuilder group, string path, Func<HttpContext, Guid, RosterRoute> routeOf, string doorNote)
    {
        group.MapPost($"{path}/entries/{{entryId:guid}}/eligibility/override", (
                    Guid rosterId, Guid entryId, OverrideEligibilityRequest request, HttpContext httpContext,
                    OverrideEligibilityHandler handler, RosterReader reader, CancellationToken cancellationToken) =>
                RostersEndpoints.AnswerAsync(reader, httpContext, () =>
                    handler.OverrideAsync(routeOf(httpContext, rosterId), entryId, request, cancellationToken)))
            .WithName("OverrideRosterEntryEligibility")
            .WithSummary("Override an entry's eligibility")
            .WithDescription(
                "Overrides an active entry's latest evaluation, INELIGIBLE or CONDITIONAL, in any roster status: the entry's " +
                "`eligibility.result` reads OVERRIDDEN, with the override in `eligibility.override`, and an INELIGIBLE entry no " +
                "longer stops a submit. The override holds through `expiresOn` (optional, the organisation's date, today or " +
                "later; else 400 VALIDATION_INVALID_REQUEST) while every later evaluation has the same result and reasons; the " +
                "first that differs ends it for good, and reads then show the evaluation's own result. A newer override " +
                "replaces it. An ELIGIBLE or never evaluated entry, and a minor's missing consent under REQUIRED (a legal " +
                "requirement), are 422 ELIGIBILITY_OVERRIDE_NOT_ALLOWED. The reason (body `{ \"reason\": …, \"expiresOn\": … }`) " +
                "is required, at most 500 characters, and kept permanently in the override and the audit trail: don't include " +
                "personal data. An unknown entry is ROSTER_ENTRY_NOT_FOUND, a removed one 409 ROSTER_ENTRY_REMOVED. The team " +
                "must still be an entrant (else 409 ROSTER_ENTRANT_REMOVED), the competition not archived (COMPETITION_ARCHIVED) " +
                "and the edition not cancelled (EDITION_STATUS_INVALID). " + doorNote + " The roster's version doesn't change. " +
                "Answers the roster as GET …/rosters/{rosterId} does.")
            .Door(CompetitionsActions.RosterEligibilityOverride, competitionDoor: true)
            .ReturnsETag()
            .ValidateRequest<OverrideEligibilityRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors([
                CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
                CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RosterNotFound, CompetitionsErrors.RosterEntrantRemoved,
                CompetitionsErrors.RosterEntryNotFound, CompetitionsErrors.RosterEntryRemoved,
                CompetitionsErrors.EligibilityOverrideNotAllowed, CommonErrors.InvalidRequest, CommonErrors.ReasonRequired]);
    }
}
