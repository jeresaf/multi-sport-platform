using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;

/// <summary>
/// The competition's decisions on a registration (S09 D8): approve, reject (reason), waitlist, withdraw, disqualify
/// (reason). Each runs in one transaction under the registrations lock (D22) with share locks on the competition's and
/// the edition's rows: an archived competition's edition is <c>COMPETITION_ARCHIVED</c>; an edition whose status doesn't
/// take the change is <c>EDITION_STATUS_INVALID</c>; a move the registration's status doesn't allow is
/// <c>REGISTRATION_STATUS_INVALID</c>. Approving checks the team again (it may have been suspended or disbanded since it
/// applied) and the format's entrant limit. The version guards the change.
/// </summary>
public sealed class DecideRegistrationHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    IFormatDefinitions formats,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public Task<ProblemHttpResult?> ApproveAsync(
        Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request, IfMatch ifMatch,
        CancellationToken cancellationToken) =>
        ChangeAsync(competitionId, editionId, registrationId, request?.Version, ifMatch, null, async (variant, edition, registration) =>
        {
            // The edition's and the registration's status come first; a refusal is never saved, so the move made here
            // is dropped if the team or the limit refuses it.
            var approved = registration.Approve(edition, actor, timeProvider.GetUtcNow());
            if (approved.IsFailure)
            {
                return approved.Error.ToProblem();
            }

            if (await RegistrationChanges.CheckTeamAsync(teams, registration.TeamId, variant, null, cancellationToken) is { } team)
            {
                return team.ToProblem();
            }

            return await RegistrationChanges.CheckEntrantLimitAsync(context, formats, edition, cancellationToken);
        }, cancellationToken);

    public Task<ProblemHttpResult?> RejectAsync(
        Guid competitionId, Guid editionId, Guid registrationId, RegistrationReasonRequest request, IfMatch ifMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        return ChangeAsync(competitionId, editionId, registrationId, request.Version, ifMatch, reason, (_, edition, registration) =>
            Task.FromResult(ProblemOf(registration.Reject(edition, reason, actor, timeProvider.GetUtcNow()))), cancellationToken);
    }

    public Task<ProblemHttpResult?> WaitlistAsync(
        Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request, IfMatch ifMatch,
        CancellationToken cancellationToken) =>
        ChangeAsync(competitionId, editionId, registrationId, request?.Version, ifMatch, null, (_, edition, registration) =>
            Task.FromResult(ProblemOf(registration.Waitlist(edition, actor, timeProvider.GetUtcNow()))), cancellationToken);

    public Task<ProblemHttpResult?> WithdrawAsync(
        Guid competitionId, Guid editionId, Guid registrationId, RegistrationDecisionRequest? request, IfMatch ifMatch,
        CancellationToken cancellationToken) =>
        ChangeAsync(competitionId, editionId, registrationId, request?.Version, ifMatch, null, (_, edition, registration) =>
            Task.FromResult(ProblemOf(registration.Withdraw(edition, actor, timeProvider.GetUtcNow()))), cancellationToken);

    public Task<ProblemHttpResult?> DisqualifyAsync(
        Guid competitionId, Guid editionId, Guid registrationId, RegistrationReasonRequest request, IfMatch ifMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        return ChangeAsync(competitionId, editionId, registrationId, request.Version, ifMatch, reason, (_, edition, registration) =>
            Task.FromResult(ProblemOf(registration.Disqualify(edition, reason, actor, timeProvider.GetUtcNow()))), cancellationToken);
    }

    private static ProblemHttpResult? ProblemOf(Result result) => result.IsFailure ? result.Error.ToProblem() : null;

    /// <summary>
    /// Loads under the locks, applies <paramref name="change"/> (given the competition's variant, the edition and the
    /// registration) and saves. Null when saved and committed; otherwise the refusal.
    /// </summary>
    private async Task<ProblemHttpResult?> ChangeAsync(
        Guid competitionId,
        Guid editionId,
        Guid registrationId,
        uint? version,
        IfMatch ifMatch,
        string? reason,
        Func<string, Edition, Registration, Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A registration changes under the request's tenant.");
        audit.Describe(RegistrationsEndpoints.EntityType, registrationId, reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RegistrationChanges.LockRegistrationsAsync(context, tenantId, cancellationToken);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (variant is null)
        {
            return competitionRefusal;
        }

        var (edition, editionRefusal) = await RegistrationChanges.LockEditionAsync(context, competitionId, editionId, cancellationToken);
        if (edition is null)
        {
            return editionRefusal;
        }

        var (registration, notLoaded) = await RegistrationChanges.LoadAsync(
            context, editionId, registrationId, version, ifMatch, cancellationToken);
        if (registration is null)
        {
            return notLoaded;
        }

        if (await change(variant, edition, registration) is { } refusal)
        {
            return refusal;
        }

        var saved = await RegistrationChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}
