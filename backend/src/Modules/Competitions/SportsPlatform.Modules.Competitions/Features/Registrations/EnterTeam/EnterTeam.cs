using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.EnterTeam;

/// <summary>A direct entry (S09 D8): the team and an optional note (at most 500 characters, kept as INTERNAL).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EnterTeamRequest(Guid? TeamId, string? Note = null);

public sealed class EnterTeamRequestValidator : AbstractValidator<EnterTeamRequest>
{
    public EnterTeamRequestValidator()
    {
        RuleFor(request => request.TeamId)
            .Must(teamId => teamId is { } id && id != Guid.Empty)
            .WithMessage("'teamId' is required.");
        RuleFor(request => request.Note)
            .Must(note => note is null || (!string.IsNullOrWhiteSpace(note) && note.Trim().Length <= Registration.NoteMaxLength))
            .WithMessage($"'note', when sent, is 1–{Registration.NoteMaxLength} characters.");
    }
}

/// <summary>
/// Enters a team directly (S09 D8, <c>registration.enter</c>): an <c>APPROVED</c> registration, an entrant at once, in an
/// edition that is <c>DRAFT</c>, <c>REGISTRATION_OPEN</c> or <c>REGISTRATION_CLOSED</c>. Checked in this order, under
/// the registrations lock (D22): the competition (not archived), the edition (of the competition, its status), the team
/// (in the tenant, of the competition's variant, active or inactive), its place (one registration per team and edition
/// that isn't withdrawn or rejected) and the format's entrant limit. Publishes <c>RegistrationApproved.V1</c>.
/// </summary>
public sealed class EnterTeamHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    IFormatDefinitions formats,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(Guid? RegistrationId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid competitionId, Guid editionId, EnterTeamRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A team is entered under the request's tenant.");

        // Described before anything can refuse, so a refused entry is audited.
        audit.Describe(RegistrationsEndpoints.EntityType);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RegistrationChanges.LockRegistrationsAsync(context, tenantId, cancellationToken);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (variant is null)
        {
            return (null, competitionRefusal);
        }

        var (edition, editionRefusal) = await RegistrationChanges.LockEditionAsync(context, competitionId, editionId, cancellationToken);
        if (edition is null)
        {
            return (null, editionRefusal);
        }

        if (!RegistrationTransitions.TakesDirectEntry(edition.Status))
        {
            return (null, CompetitionsErrors.EditionStatusInvalid.ToProblem());
        }

        var teamId = request.TeamId!.Value;
        if (await RegistrationChanges.CheckTeamAsync(teams, teamId, variant, RegistrationChanges.TeamField, cancellationToken) is { } team)
        {
            return (null, team.ToProblem());
        }

        if (await RegistrationChanges.CheckPlaceAsync(context, editionId, teamId, RegistrationChanges.TeamField, cancellationToken) is { } taken)
        {
            return (null, taken);
        }

        if (await RegistrationChanges.CheckEntrantLimitAsync(context, formats, edition, cancellationToken) is { } full)
        {
            return (null, full);
        }

        var entered = Registration.Enter(edition, teamId, request.Note?.Trim(), actor, timeProvider.GetUtcNow());
        if (entered.IsFailure)
        {
            return (null, entered.Error.ToProblem());
        }

        var registration = entered.Value;
        audit.Describe(RegistrationsEndpoints.EntityType, registration.Id);
        context.Add(registration);
        var saved = await RegistrationChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the entry back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (registration.Id, null);
    }
}

internal static class EnterTeamEndpoint
{
    public static void Map(IEndpointRouteBuilder registrations) => registrations
        .MapPost("", HandleAsync)
        .WithName("EnterTeam")
        .WithSummary("Enter a team directly")
        .WithDescription(
            "Enters `teamId` in the edition as an entrant: the registration is created APPROVED with `source` DIRECT (a late " +
            "entry after registration closed is made this way too). The edition is DRAFT, REGISTRATION_OPEN or " +
            "REGISTRATION_CLOSED (else EDITION_STATUS_INVALID). The team is one of the organisation's (else 422 " +
            "REGISTRATION_TEAM_NOT_FOUND), of the competition's sport (422 REGISTRATION_TEAM_VARIANT_MISMATCH), active or " +
            "inactive (409 REGISTRATION_TEAM_UNAVAILABLE), each on `teamId`. A team with a registration for the edition that " +
            "isn't withdrawn or rejected is 409 REGISTRATION_EXISTS with it in `current`. An edition with as many entrants as " +
            "its format takes is 409 EDITION_ENTRANTS_FULL. `note` (optional, at most 500 characters) is internal. An archived " +
            "competition's edition is COMPETITION_ARCHIVED. Answers the registration as GET …/registrations/{registrationId} " +
            "does.")
        .RequireAction(CompetitionsActions.RegistrationEnter)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ValidateRequest<EnterTeamRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived,
            CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RegistrationTeamNotFound,
            CompetitionsErrors.RegistrationTeamVariantMismatch, CompetitionsErrors.RegistrationTeamUnavailable,
            CompetitionsErrors.RegistrationExists, CompetitionsErrors.EditionEntrantsFull)
        .ProducesProblem<RegistrationConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<RegistrationResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        EnterTeamRequest request,
        EnterTeamHandler handler,
        GetRegistrationHandler read,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var (registrationId, refusal) = await handler.HandleAsync(competitionId, editionId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var registration = await RegistrationChanges.ReadAsync(read, competitionId, editionId, registrationId!.Value, httpContext.Response);
        return TypedResults.Created(RegistrationsEndpoints.PathOf(competitionId, editionId, registration.Id), registration);
    }
}
