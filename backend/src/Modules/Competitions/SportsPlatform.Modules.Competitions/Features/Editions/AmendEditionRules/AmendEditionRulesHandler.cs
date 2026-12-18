using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Editions.AmendEditionRules;

/// <summary>
/// Amends an edition's frozen rules (S09 D7, ADR-0006): only in <c>REGISTRATION_OPEN</c>, <c>REGISTRATION_CLOSED</c> and
/// <c>IN_PROGRESS</c> (<c>EDITION_STATUS_INVALID</c>); the overrides are resolved against the pinned template and format
/// with the frozen parameters (problems under <c>overrides.</c>), and rules with the current version's hash are
/// <c>EDITION_RULES_UNCHANGED</c>. The next version is stored with the reason, effective from now, and
/// <c>EditionRulesAmended.V1</c> is published in the same transaction; earlier versions are never touched. An archived
/// competition's edition is <c>COMPETITION_ARCHIVED</c>. The version guards the change; two amendments at once can't both
/// take the next number (a unique key), and the second is answered with the version's conflict.
/// </summary>
public sealed class AmendEditionRulesHandler(
    CompetitionsDbContext context,
    EditionRulesResolver rulesResolver,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid competitionId, Guid editionId, AmendEditionRulesBody body, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var reason = body.Reason!.Trim();
        audit.Describe(EditionsEndpoints.EntityType, editionId, reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await EditionChanges.LockCompetitionAsync(context, competitionId, cancellationToken) is not { } status)
        {
            return CompetitionsErrors.CompetitionNotFound.ToProblem();
        }

        if (status == CompetitionStatus.Archived)
        {
            return CompetitionsErrors.CompetitionArchived.ToProblem();
        }

        var (edition, notLoaded) = await EditionChanges.LoadAsync(
            context, competitionId, editionId, body.Version, ifMatch, cancellationToken);
        if (edition is null)
        {
            return notLoaded!.ToProblem();
        }

        // Before resolving: a draft or a cancelled edition is refused whatever the overrides say.
        if (!EditionTransitions.TakesAmendments(edition.Status))
        {
            return CompetitionsErrors.EditionStatusInvalid.ToProblem();
        }

        var (rules, unresolved) = await rulesResolver.ResolveAmendmentAsync(edition, body.Overrides, cancellationToken);
        if (rules is null)
        {
            return unresolved;
        }

        var amended = edition.AmendRules(rules, reason, actor, timeProvider.GetUtcNow());
        if (amended.IsFailure)
        {
            return new FieldRefusal(amended.Error, amended.Error == CompetitionsErrors.EditionRulesUnchanged ? "overrides" : null)
                .ToProblem();
        }

        // Another amendment that took the number first answers EDITION_CONCURRENCY_CONFLICT.
        var saved = await EditionChanges.SaveRulesChangeAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}
