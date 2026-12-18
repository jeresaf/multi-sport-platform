using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;

/// <summary>
/// <c>POST …/registrations/{registrationId}/{approve|reject|waitlist|withdraw|disqualify}</c> (S09 D8): one action each.
/// </summary>
internal static class DecideRegistrationEndpoints
{
    private const string _decisions =
        "The edition is REGISTRATION_OPEN or REGISTRATION_CLOSED (else EDITION_STATUS_INVALID).";

    private const string _removals = "The edition isn't CANCELLED (else EDITION_STATUS_INVALID).";

    private const string _reason =
        "The reason (body `{ \"reason\": … }`, required, at most 500 characters) is kept permanently in the registration, its " +
        "history and the audit trail: don't include personal data.";

    private const string _common =
        "Any other move is REGISTRATION_STATUS_INVALID. An archived competition's edition is COMPETITION_ARCHIVED; an edition " +
        "of another competition is EDITION_NOT_FOUND and a registration of another edition REGISTRATION_NOT_FOUND. Send " +
        "`version` or `If-Match` from the last read to get 409 REGISTRATION_CONCURRENCY_CONFLICT if the registration changed " +
        "since. Answers the registration as GET …/registrations/{registrationId} does.";

    private static readonly Error[] _errors =
    [
        CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
        CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RegistrationNotFound, CompetitionsErrors.RegistrationStatusInvalid,
        CompetitionsErrors.RegistrationConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder registrations)
    {
        registrations
            .MapPost("/{registrationId:guid}/approve", (
                    Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request,
                    DecideRegistrationHandler handler, GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                RegistrationChanges.AnswerAsync(competitionId, editionId, registrationId, read, httpContext,
                    ifMatch => handler.ApproveAsync(competitionId, editionId, registrationId, request, ifMatch, cancellationToken)))
            .WithName("ApproveRegistration")
            .WithSummary("Approve a registration")
            .WithDescription(
                "SUBMITTED or WAITLISTED → APPROVED: the team becomes an entrant. The body is optional. " + _decisions + " The " +
                "team must still be active or inactive (else 409 REGISTRATION_TEAM_UNAVAILABLE), and an edition with as many " +
                "entrants as its format takes is 409 EDITION_ENTRANTS_FULL. " + _common)
            .Decision(CompetitionsActions.RegistrationApprove, CommonErrors.InvalidRequest, [
                .. _errors, CompetitionsErrors.RegistrationTeamNotFound, CompetitionsErrors.RegistrationTeamVariantMismatch,
                CompetitionsErrors.RegistrationTeamUnavailable, CompetitionsErrors.EditionEntrantsFull])
            .ValidateRequest<RegistrationDecisionRequest>(CommonErrors.InvalidRequest);

        registrations
            .MapPost("/{registrationId:guid}/reject", (
                    Guid competitionId, Guid editionId, Guid registrationId, RegistrationReasonRequest request,
                    DecideRegistrationHandler handler, GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                RegistrationChanges.AnswerAsync(competitionId, editionId, registrationId, read, httpContext,
                    ifMatch => handler.RejectAsync(competitionId, editionId, registrationId, request, ifMatch, cancellationToken)))
            .WithName("RejectRegistration")
            .WithSummary("Reject a registration")
            .WithDescription("SUBMITTED → REJECTED, with a reason. " + _decisions + " " + _reason + " " + _common)
            .Decision(CompetitionsActions.RegistrationReject, CommonErrors.ReasonRequired, _errors)
            .ValidateRequest<RegistrationReasonRequest>(CommonErrors.ReasonRequired);

        registrations
            .MapPost("/{registrationId:guid}/waitlist", (
                    Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request,
                    DecideRegistrationHandler handler, GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                RegistrationChanges.AnswerAsync(competitionId, editionId, registrationId, read, httpContext,
                    ifMatch => handler.WaitlistAsync(competitionId, editionId, registrationId, request, ifMatch, cancellationToken)))
            .WithName("WaitlistRegistration")
            .WithSummary("Put a registration on the waiting list")
            .WithDescription(
                "SUBMITTED → WAITLISTED; a waitlisted registration may be approved or withdrawn later. The body is optional. " +
                _decisions + " " + _common)
            .Decision(CompetitionsActions.RegistrationWaitlist, CommonErrors.InvalidRequest, _errors)
            .ValidateRequest<RegistrationDecisionRequest>(CommonErrors.InvalidRequest);

        registrations
            .MapPost("/{registrationId:guid}/withdraw", (
                    Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request,
                    DecideRegistrationHandler handler, GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                RegistrationChanges.AnswerAsync(competitionId, editionId, registrationId, read, httpContext,
                    ifMatch => handler.WithdrawAsync(competitionId, editionId, registrationId, request, ifMatch, cancellationToken)))
            .WithName("WithdrawRegistration")
            .WithSummary("Withdraw a registration")
            .WithDescription(
                "DRAFT, SUBMITTED, WAITLISTED or APPROVED → WITHDRAWN, for a team that pulls out (an entrant leaves the " +
                "edition). The team may register again. The body is optional. " + _removals + " " + _common)
            .Decision(CompetitionsActions.RegistrationWithdraw, CommonErrors.InvalidRequest, _errors)
            .ValidateRequest<RegistrationDecisionRequest>(CommonErrors.InvalidRequest);

        registrations
            .MapPost("/{registrationId:guid}/disqualify", (
                    Guid competitionId, Guid editionId, Guid registrationId, RegistrationReasonRequest request,
                    DecideRegistrationHandler handler, GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                RegistrationChanges.AnswerAsync(competitionId, editionId, registrationId, read, httpContext,
                    ifMatch => handler.DisqualifyAsync(competitionId, editionId, registrationId, request, ifMatch, cancellationToken)))
            .WithName("DisqualifyRegistration")
            .WithSummary("Disqualify an entrant")
            .WithDescription(
                "APPROVED → DISQUALIFIED, with a reason: the entrant leaves the edition and its place stays taken. " + _removals +
                " " + _reason + " " + _common)
            .Decision(CompetitionsActions.RegistrationDisqualify, CommonErrors.ReasonRequired, _errors)
            .ValidateRequest<RegistrationReasonRequest>(CommonErrors.ReasonRequired);
    }

    /// <summary>What every decision endpoint declares: its action, the competition scope, <c>If-Match</c>, the <c>ETag</c> and its errors.</summary>
    private static RouteHandlerBuilder Decision(this RouteHandlerBuilder builder, ActionDefinition action, Error bodyError, Error[] errors) =>
        builder
            .RequireAction(action)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors([.. errors, bodyError]);
}
