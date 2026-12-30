using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Rosters;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.Competitions.Features.Editions.UpdateEdition;

/// <summary>
/// Replaces an edition's details and, while it is a draft, its rules (S09 D3, D5, D6): the rules are resolved again for the
/// competition's variant, so a request without versions pins the latest ones. Once the rules are frozen they must resolve
/// to the current version's hash (<c>EDITION_RULES_FROZEN</c> on <c>rules</c> otherwise; amending changes them), and the
/// entry mode can't change (<c>EDITION_STATUS_INVALID</c> on <c>entryMode</c>); a cancelled edition takes no change. An archived competition's editions take no change
/// (<c>COMPETITION_ARCHIVED</c>); an inactive one's may still be prepared. In a transaction holding
/// <c>competition.editions:&lt;tenantId&gt;</c>, a new label is checked against the competition's other editions that
/// aren't cancelled (<c>EDITION_LABEL_TAKEN</c>). A draft may already have entrants (direct entry, S09-T3a): a new format
/// that takes fewer participants than it has is <c>EDITION_ENTRANTS_FULL</c> on <c>rules</c>. The edition row is locked
/// for update, so an entry (which holds it for share while it counts) is either counted here or sees the new format. The
/// slug never changes. Changed dates evaluate the eligibility of everyone on the edition's rosters again (S09 D11), under
/// the rosters lock. The version guards the change.
/// </summary>
public sealed class UpdateEditionHandler(
    CompetitionsDbContext context,
    EditionRulesResolver rulesResolver,
    IFormatDefinitions formats,
    RosterEligibility eligibility,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    AuditScope audit)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid competitionId, Guid editionId, UpdateEditionBody body, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition is changed under the request's tenant.");
        audit.Describe(EditionsEndpoints.EntityType, editionId);

        var competition = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => new { c.Variant, c.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (competition is null)
        {
            return CompetitionsErrors.CompetitionNotFound.ToProblem();
        }

        if (competition.Status == CompetitionStatus.Archived)
        {
            return CompetitionsErrors.CompetitionArchived.ToProblem();
        }

        var (details, invalid) = EditionChanges.DetailsOf(body);
        if (details is null)
        {
            return invalid;
        }

        // A cancelled edition takes no change: refused before the rules and the label are checked, so its answer is
        // always EDITION_STATUS_INVALID. Checked again after the lock, where a concurrent cancel is seen.
        var currentStatus = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.CompetitionId == competitionId && e.Id == editionId)
            .Select(e => (EditionStatus?)e.Status)
            .SingleOrDefaultAsync(cancellationToken);
        if (currentStatus == EditionStatus.Cancelled)
        {
            return new FieldRefusal(CompetitionsErrors.EditionStatusInvalid, null).ToProblem();
        }

        // Resolved before the lock: the resolver reads no edition, so the tenant's lock isn't held while it works.
        var (rules, unresolved) = await rulesResolver.ResolveAsync(competition.Variant, body.Rules!, cancellationToken);
        if (rules is null)
        {
            return unresolved;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await EditionChanges.LockEditionsAsync(context, tenantId, cancellationToken);

        // Before the competition's and the edition's rows, as every roster change takes them.
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        if (await EditionChanges.LockCompetitionAsync(context, competitionId, cancellationToken) is not { } lockedStatus)
        {
            return CompetitionsErrors.CompetitionNotFound.ToProblem();
        }

        if (lockedStatus == CompetitionStatus.Archived)
        {
            return CompetitionsErrors.CompetitionArchived.ToProblem();
        }

        // Locked for update before it is read: registrations hold the edition for share while they count its entrants, so
        // none is made between the count below and the commit, and one waiting on this lock sees the new format.
        await context.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM competition.editions WHERE id = {editionId} FOR UPDATE", cancellationToken);

        // Read after the lock: a new statement, so in READ COMMITTED it sees every change committed before it.
        var (edition, notLoaded) = await EditionChanges.LoadAsync(
            context, competitionId, editionId, body.Version, ifMatch, cancellationToken);
        if (edition is null)
        {
            return notLoaded!.ToProblem();
        }

        if (edition.Status == EditionStatus.Cancelled)
        {
            return new FieldRefusal(CompetitionsErrors.EditionStatusInvalid, null).ToProblem();
        }

        if (Edition.LabelKeyOf(details.Label) != edition.LabelKey
            && await EditionChanges.CheckLabelAsync(context, competitionId, details.Label, edition.Id, cancellationToken) is { } taken)
        {
            return taken;
        }

        var format = (edition.RulesFormatCode, edition.RulesFormatVersion);
        var dates = (edition.StartDate, edition.EndDate);
        var updated = edition.Update(details, rules);
        if (updated.IsFailure)
        {
            // A cancelled edition takes nothing; otherwise the refusal is the entry mode's or the frozen rules'.
            var field = updated.Error == CompetitionsErrors.EditionRulesFrozen ? "rules"
                : edition.Status == EditionStatus.Cancelled ? null
                : "entryMode";
            return new FieldRefusal(updated.Error, field).ToProblem();
        }

        if ((edition.RulesFormatCode, edition.RulesFormatVersion) != format
            && await CheckEntrantsAsync(edition, cancellationToken) is { } full)
        {
            return full;
        }

        if ((edition.StartDate, edition.EndDate) != dates)
        {
            await eligibility.EvaluateEditionAsync(edition, await tenantToday.GetAsync(cancellationToken), cancellationToken);
        }

        Result saved;
        try
        {
            saved = await context.SaveChangesResultAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: EditionConfiguration.LabelKeyIndex,
        })
        {
            // Not reachable while every write of a label holds the lock; kept so a missed lock can't answer 500.
            return new FieldRefusal(CompetitionsErrors.EditionLabelTaken, "label").ToProblem();
        }

        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    /// <summary><c>EDITION_ENTRANTS_FULL</c> on <c>rules</c> when the edition has more entrants than its new format takes.</summary>
    private async Task<ProblemHttpResult?> CheckEntrantsAsync(Edition edition, CancellationToken cancellationToken)
    {
        var takes = (await formats.GetAsync(edition.RulesFormatCode, edition.RulesFormatVersion, cancellationToken)
            ?? throw new InvalidOperationException("The rules were just resolved with this format, so it exists.")).Participants.Max;
        var entrants = await context.Set<Registration>()
            .CountAsync(r => r.EditionId == edition.Id && r.Status == RegistrationStatus.Approved, cancellationToken);
        return entrants <= takes
            ? null
            : new FieldRefusal(
                CompetitionsErrors.EditionEntrantsFull, "rules",
                $"The edition has {entrants} entrants and the format takes {takes}.").ToProblem();
    }
}
