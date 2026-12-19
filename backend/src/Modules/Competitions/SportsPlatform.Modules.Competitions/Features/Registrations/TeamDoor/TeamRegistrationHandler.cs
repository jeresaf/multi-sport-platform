using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;

/// <summary>A team's application (S09 D8): the edition and an optional note (at most 500 characters, kept as INTERNAL).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplyForTeamRequest(Guid? EditionId, string? Note = null);

public sealed class ApplyForTeamRequestValidator : AbstractValidator<ApplyForTeamRequest>
{
    public ApplyForTeamRequestValidator()
    {
        RuleFor(request => request.EditionId)
            .Must(editionId => editionId is { } id && id != Guid.Empty)
            .WithMessage("'editionId' is required.");
        RuleFor(request => request.Note)
            .Must(note => note is null || (!string.IsNullOrWhiteSpace(note) && note.Trim().Length <= Registration.NoteMaxLength))
            .WithMessage($"'note', when sent, is 1–{Registration.NoteMaxLength} characters.");
    }
}

/// <summary>Where a team's registration lives, to answer it as the competition's read does.</summary>
public sealed record TeamRegistrationLocation(Guid CompetitionId, Guid EditionId, Guid RegistrationId);

/// <summary>
/// The team's changes to its registrations (S09 D8, D15): apply (<c>registration.create</c>, a <c>DRAFT</c>), submit
/// (<c>registration.submit</c>) and withdraw (<c>registration.withdraw</c>). Each runs in one transaction under the
/// registrations lock (D22) with share locks on the competition's and the edition's rows, as the competition's
/// changes do. Applying and submitting need the edition <c>REGISTRATION_OPEN</c> (<c>EDITION_REGISTRATION_CLOSED</c>: a
/// draft not submitted in time stays a draft) and the team of the competition's variant, active or inactive; applying
/// needs the team's place free (<c>REGISTRATION_EXISTS</c>). The entrant limit is the competition's to check, on approval.
/// </summary>
public sealed class TeamRegistrationHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(TeamRegistrationLocation? Location, ProblemHttpResult? Refusal)> ApplyAsync(
        Guid teamId, ApplyForTeamRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = TenantId();

        // Described before anything can refuse, so a refused application is audited.
        audit.Describe(RegistrationsEndpoints.EntityType);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RegistrationChanges.LockRegistrationsAsync(context, tenantId, cancellationToken);
        var team = await FindTeamAsync(teamId, cancellationToken);
        if (team is null)
        {
            return (null, CompetitionsErrors.CompetitionTeamNotFound.ToProblem());
        }

        var editionId = request.EditionId!.Value;
        var (variant, edition, refusal) = await LockAsync(editionId, cancellationToken);
        if (edition is null)
        {
            return (null, refusal);
        }

        if (edition.Status != EditionStatus.RegistrationOpen)
        {
            return (null, CompetitionsErrors.EditionRegistrationClosed.ToProblem());
        }

        if (RegistrationChanges.CheckTeam(team, variant!, null) is { } unfit)
        {
            return (null, unfit.ToProblem());
        }

        if (await RegistrationChanges.CheckPlaceAsync(context, editionId, teamId, null, cancellationToken) is { } taken)
        {
            return (null, taken);
        }

        var registration = Registration.Apply(editionId, teamId, request.Note?.Trim(), actor, timeProvider.GetUtcNow());
        audit.Describe(RegistrationsEndpoints.EntityType, registration.Id);
        context.Add(registration);
        var saved = await RegistrationChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the application back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (new TeamRegistrationLocation(edition.CompetitionId, editionId, registration.Id), null);
    }

    public Task<(TeamRegistrationLocation? Location, ProblemHttpResult? Refusal)> SubmitAsync(
        Guid teamId, Guid registrationId, uint? version, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(teamId, registrationId, version, ifMatch, (team, variant, edition, registration) =>
        {
            // The registration's own status first: only a draft is submitted (REGISTRATION_STATUS_INVALID otherwise,
            // whatever the edition's status). A refusal is never saved, so the move made here is dropped.
            var submitted = registration.Submit(actor, timeProvider.GetUtcNow());
            if (submitted.IsFailure)
            {
                return submitted.Error.ToProblem();
            }

            // A draft not submitted while registration was open stays a draft (D8): a late entry is the competition's.
            if (edition.Status != EditionStatus.RegistrationOpen)
            {
                return CompetitionsErrors.EditionRegistrationClosed.ToProblem();
            }

            // The team may have been suspended or disbanded since it applied.
            return RegistrationChanges.CheckTeam(team, variant, null)?.ToProblem();
        }, cancellationToken);

    public Task<(TeamRegistrationLocation? Location, ProblemHttpResult? Refusal)> WithdrawAsync(
        Guid teamId, Guid registrationId, uint? version, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(teamId, registrationId, version, ifMatch, (_, _, edition, registration) =>
        {
            var withdrawn = registration.Withdraw(edition, actor, timeProvider.GetUtcNow());
            return withdrawn.IsFailure ? withdrawn.Error.ToProblem() : null;
        }, cancellationToken);

    /// <summary>
    /// Loads the team's registration under the locks, applies <paramref name="change"/> (given the team, the competition's
    /// variant, the edition and the registration) and saves.
    /// </summary>
    private async Task<(TeamRegistrationLocation? Location, ProblemHttpResult? Refusal)> ChangeAsync(
        Guid teamId,
        Guid registrationId,
        uint? version,
        IfMatch ifMatch,
        Func<TeamSummary, string, Edition, Registration, ProblemHttpResult?> change,
        CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        audit.Describe(RegistrationsEndpoints.EntityType, registrationId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RegistrationChanges.LockRegistrationsAsync(context, tenantId, cancellationToken);
        var team = await FindTeamAsync(teamId, cancellationToken);
        if (team is null)
        {
            return (null, CompetitionsErrors.CompetitionTeamNotFound.ToProblem());
        }

        // Another team's registration is not found through this team's door (D15). A registration's edition never changes.
        var editionId = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.Id == registrationId && r.TeamId == teamId)
            .Select(r => (Guid?)r.EditionId)
            .SingleOrDefaultAsync(cancellationToken);
        if (editionId is null)
        {
            return (null, CompetitionsErrors.RegistrationNotFound.ToProblem());
        }

        var (variant, edition, refusal) = await LockAsync(editionId.Value, cancellationToken);
        if (edition is null)
        {
            return (null, refusal);
        }

        var (registration, notLoaded) = await RegistrationChanges.LoadAsync(
            context, edition.Id, registrationId, version, ifMatch, cancellationToken);
        if (registration is null)
        {
            return (null, notLoaded);
        }

        if (change(team, variant!, edition, registration) is { } refused)
        {
            return (null, refused);
        }

        var saved = await RegistrationChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (new TeamRegistrationLocation(edition.CompetitionId, edition.Id, registration.Id), null);
    }

    private Guid TenantId() => tenantContext.TenantId
        ?? throw new InvalidOperationException("A team's registration changes under the request's tenant.");

    private async Task<TeamSummary?> FindTeamAsync(Guid teamId, CancellationToken cancellationToken) =>
        (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();

    /// <summary>
    /// The edition with its competition's variant, the competition's row share-locked before the edition's (the order
    /// every registration change takes): <c>EDITION_NOT_FOUND</c>, <c>COMPETITION_ARCHIVED</c>. An edition's competition
    /// never changes, so it is read first without a lock.
    /// </summary>
    private async Task<(string? Variant, Edition? Edition, ProblemHttpResult? Refusal)> LockAsync(
        Guid editionId, CancellationToken cancellationToken)
    {
        var competitionId = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.Id == editionId)
            .Select(e => (Guid?)e.CompetitionId)
            .SingleOrDefaultAsync(cancellationToken);
        if (competitionId is null)
        {
            return (null, null, CompetitionsErrors.EditionNotFound.ToProblem());
        }

        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId.Value, cancellationToken);
        if (variant is null)
        {
            return (null, null, competitionRefusal);
        }

        var (edition, editionRefusal) = await RegistrationChanges.LockEditionAsync(context, competitionId.Value, editionId, cancellationToken);
        return edition is null ? (null, null, editionRefusal) : (variant, edition, null);
    }
}
