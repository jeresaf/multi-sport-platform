using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;
using SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;

/// <summary>
/// <c>POST /teams/{teamId}/registrations</c> (apply) and <c>…/registrations/{registrationId}/{submit|withdraw}</c> (S09
/// D8, D15): one action each, scoped by the team. Each answers the registration as the competition's <c>GET
/// …/registrations/{registrationId}</c> does.
/// </summary>
internal static class TeamRegistrationEndpoints
{
    private const string _team =
        "A team that isn't the organisation's is COMPETITION_TEAM_NOT_FOUND.";

    private const string _common =
        "A registration of another team is REGISTRATION_NOT_FOUND. An archived competition's edition is " +
        "COMPETITION_ARCHIVED. Send `version` or `If-Match` from the last read to get 409 REGISTRATION_CONCURRENCY_CONFLICT " +
        "if the registration changed since. Answers the registration as GET …/registrations/{registrationId} does.";

    private const string _teamChecks =
        "The team must be of the competition's sport (422 REGISTRATION_TEAM_VARIANT_MISMATCH) and active or inactive (409 " +
        "REGISTRATION_TEAM_UNAVAILABLE).";

    private static readonly Error[] _changeErrors =
    [
        CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionTeamNotFound, CompetitionsErrors.CompetitionArchived,
        CompetitionsErrors.EditionNotFound, CompetitionsErrors.RegistrationNotFound, CompetitionsErrors.RegistrationStatusInvalid,
        CompetitionsErrors.RegistrationConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder team)
    {
        team.MapPost("/registrations", ApplyAsync)
            .WithName("ApplyForTeam")
            .WithSummary("Apply for the team to an edition")
            .WithDescription(
                "Creates the team's registration for `editionId` as a DRAFT (`source` APPLIED), to submit later. The edition's " +
                "registration must be open (else 409 EDITION_REGISTRATION_CLOSED; an unknown edition is EDITION_NOT_FOUND). " +
                _teamChecks + " A team with a registration for the edition that isn't withdrawn or rejected is 409 " +
                "REGISTRATION_EXISTS with it in `current`. `note` (optional, at most 500 characters) is internal. " + _team +
                " An archived competition's edition is COMPETITION_ARCHIVED. Answers the registration as GET " +
                "…/registrations/{registrationId} does.")
            .RequireAction(CompetitionsActions.RegistrationCreate)
            .ScopedBy(AssignmentScope.Team, TeamRegistrationsEndpoints.TeamIdRouteValue)
            .ReturnsETag()
            .ValidateRequest<ApplyForTeamRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(
                CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionTeamNotFound, CompetitionsErrors.CompetitionArchived,
                CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionRegistrationClosed,
                CompetitionsErrors.RegistrationTeamVariantMismatch, CompetitionsErrors.RegistrationTeamUnavailable,
                CompetitionsErrors.RegistrationExists)
            .ProducesProblem<RegistrationConflictProblem>(StatusCodes.Status409Conflict);

        team.MapPost("/registrations/{registrationId:guid}/submit", (
                    Guid teamId, Guid registrationId, RegistrationDecisionRequest? request, TeamRegistrationHandler handler,
                    GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(read, httpContext,
                    ifMatch => handler.SubmitAsync(teamId, registrationId, request?.Version, ifMatch, cancellationToken)))
            .WithName("SubmitTeamRegistration")
            .WithSummary("Submit the team's registration")
            .WithDescription(
                "DRAFT → SUBMITTED, for the competition's decision. The body is optional. The edition's registration must be " +
                "open (else 409 EDITION_REGISTRATION_CLOSED: a draft not submitted in time stays a draft). Any other move is " +
                "REGISTRATION_STATUS_INVALID. " + _teamChecks + " " + _team + " " + _common)
            .Change(CompetitionsActions.RegistrationSubmit, [
                .. _changeErrors, CompetitionsErrors.EditionRegistrationClosed, CompetitionsErrors.RegistrationTeamVariantMismatch,
                CompetitionsErrors.RegistrationTeamUnavailable])
            .ValidateRequest<RegistrationDecisionRequest>(CommonErrors.InvalidRequest);

        team.MapPost("/registrations/{registrationId:guid}/withdraw", (
                    Guid teamId, Guid registrationId, RegistrationDecisionRequest? request, TeamRegistrationHandler handler,
                    GetRegistrationHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(read, httpContext,
                    ifMatch => handler.WithdrawAsync(teamId, registrationId, request?.Version, ifMatch, cancellationToken)))
            .WithName("WithdrawTeamRegistration")
            .WithSummary("Withdraw the team's registration")
            .WithDescription(
                "DRAFT, SUBMITTED, WAITLISTED or APPROVED → WITHDRAWN: the team pulls out (an entrant leaves the edition) and may " +
                "apply again. The body is optional. The edition isn't CANCELLED (else EDITION_STATUS_INVALID). Any other move " +
                "is REGISTRATION_STATUS_INVALID. " + _team + " " + _common)
            .Change(CompetitionsActions.RegistrationWithdraw, [.. _changeErrors, CompetitionsErrors.EditionStatusInvalid])
            .ValidateRequest<RegistrationDecisionRequest>(CommonErrors.InvalidRequest);
    }

    /// <summary>What submit and withdraw declare: the action, the team scope, <c>If-Match</c>, the <c>ETag</c> and the errors.</summary>
    private static RouteHandlerBuilder Change(this RouteHandlerBuilder builder, ActionDefinition action, Error[] errors) =>
        builder
            .RequireAction(action)
            .ScopedBy(AssignmentScope.Team, TeamRegistrationsEndpoints.TeamIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors(errors);

    private static async Task<Results<Created<RegistrationResponse>, ProblemHttpResult>> ApplyAsync(
        Guid teamId,
        ApplyForTeamRequest request,
        TeamRegistrationHandler handler,
        GetRegistrationHandler read,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var (location, refusal) = await handler.ApplyAsync(teamId, request, cancellationToken);
        if (location is null)
        {
            return refusal!;
        }

        var registration = await RegistrationChanges.ReadAsync(
            read, location.CompetitionId, location.EditionId, location.RegistrationId, httpContext.Response);
        return TypedResults.Created(
            RegistrationsEndpoints.PathOf(location.CompetitionId, location.EditionId, location.RegistrationId), registration);
    }

    private static async Task<Results<Ok<RegistrationResponse>, ProblemHttpResult>> AnswerAsync(
        GetRegistrationHandler read,
        HttpContext httpContext,
        Func<IfMatch, Task<(TeamRegistrationLocation? Location, ProblemHttpResult? Refusal)>> change)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var (location, refusal) = await change(ifMatch);
        if (location is null)
        {
            return refusal!;
        }

        return TypedResults.Ok(await RegistrationChanges.ReadAsync(
            read, location.CompetitionId, location.EditionId, location.RegistrationId, httpContext.Response));
    }
}
