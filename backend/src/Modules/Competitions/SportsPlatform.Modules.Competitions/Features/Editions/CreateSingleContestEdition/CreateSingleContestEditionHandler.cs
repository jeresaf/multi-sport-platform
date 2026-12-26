using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Editions.CreateSingleContestEdition;

/// <summary>
/// <c>edition.quick_create</c> (S10 D20): in one transaction, a <c>DIRECT</c> edition of one contest on its day, both teams
/// entered, the contest drawn home and away as sent and published, and the edition started, each through the domain method
/// its own use case calls, so with the same histories and events. Only <c>competition.editions:&lt;tenantId&gt;</c> is
/// held: no other command sees the new edition's rows. The edition and its draw point at each other, so there are two
/// saves: every refusal comes before the first, which writes the audit entry.
/// </summary>
public sealed class CreateSingleContestEditionHandler(
    CompetitionsDbContext context,
    EditionRulesResolver rulesResolver,
    IRulesSnapshots snapshots,
    IFormatDefinitions formats,
    IFormatGenerators generators,
    ITeamDirectory teams,
    EditionCount editions,
    IEntitlements entitlements,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>The field a template's refusals name: the only one the request sends of the rules.</summary>
    public const string TemplateField = "template.code";

    public async Task<(Guid? EditionId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid competitionId, CreateSingleContestEditionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition is created under the request's tenant.");

        // Described before anything can refuse, so a refused create is audited.
        audit.Describe(EditionsEndpoints.EntityType);

        var competition = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => new { c.Variant, c.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (competition is null)
        {
            return (null, CompetitionsErrors.CompetitionNotFound.ToProblem());
        }

        if (competition.Status != CompetitionStatus.Active)
        {
            return (null, CompetitionsErrors.CompetitionUnavailable.ToProblem());
        }

        var (rules, unresolved) = await rulesResolver.ResolveAsync(
            competition.Variant,
            new EditionRulesBody(new EditionTemplateBody(request.Template!.Code), new EditionFormatBody(FormatGeneratorKinds.SingleContest)),
            cancellationToken,
            TemplateField);
        if (rules is null)
        {
            return (null, unresolved);
        }

        // The teams' names as they were on the day, for the label; their status and sport are today's.
        var date = request.Date!.Value;
        var (homeId, awayId) = (request.HomeTeamId!.Value, request.AwayTeamId!.Value);
        var found = await teams.GetSummariesAsync([homeId, awayId], date, cancellationToken);
        var (home, away) = (found.SingleOrDefault(t => t.Id == homeId), found.SingleOrDefault(t => t.Id == awayId));
        if ((RegistrationChanges.CheckTeam(home, competition.Variant, "homeTeamId")
            ?? RegistrationChanges.CheckTeam(away, competition.Variant, "awayTeamId")) is { } team)
        {
            return (null, team.ToProblem());
        }

        var label = request.Label?.Trim() ?? SingleContestLabel.Of(home!.ShortName ?? home.Name, away!.ShortName ?? away.Name, date);
        var details = new EditionDetails(label, date, date, null, null, EditionEntryMode.Direct);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await EditionChanges.LockEditionsAsync(context, tenantId, cancellationToken);
        var lockedStatus = await EditionChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (lockedStatus != CompetitionStatus.Active)
        {
            return (null, (lockedStatus is null ? CompetitionsErrors.CompetitionNotFound : CompetitionsErrors.CompetitionUnavailable).ToProblem());
        }

        // Read after the lock: a new statement, so in READ COMMITTED it sees every edition committed before it.
        if (await EditionChanges.CheckLabelAsync(context, competitionId, label, null, cancellationToken) is { } taken)
        {
            return (null, taken);
        }

        if (await EditionChanges.CheckQuotaAsync(editions, entitlements, cancellationToken) is { } quota)
        {
            return (null, quota.ToProblem());
        }

        var now = timeProvider.GetUtcNow();
        var slug = await EditionChanges.SlugAsync(context, competitionId, label, cancellationToken);
        var edition = Edition.Create(competitionId, details, rules, slug, actor, now);
        Registration[] entrants =
        [
            Succeeded(Registration.Enter(edition, homeId, null, actor, now)),
            Succeeded(Registration.Enter(edition, awayId, null, actor, now)),
        ];
        var draw = await DrawAsync(edition, entrants, now, cancellationToken);

        context.Add(edition);
        context.AddRange(entrants);
        audit.Describe(entityId: edition.Id, metadata: new { homeTeamId = homeId, awayTeamId = awayId, drawId = draw.Id, outputHash = draw.OutputHash });
        await context.SaveChangesAsync(cancellationToken);

        // Nothing refuses from here on: the audit entry above says the edition was created.
        Succeeded(edition.UseDraw(draw, actor, now));
        Succeeded(edition.PublishStructure(draw, [], actor, now));
        Succeeded(edition.Start(entrants.Length, actor, now));
        context.Add(draw);
        await context.SaveChangesAsync(cancellationToken);

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (edition.Id, null);
    }

    /// <summary>The draw <c>stage.draw.run</c> would record for the two entrants in the order given: home, then away.</summary>
    private async Task<Draw> DrawAsync(
        Edition edition, IReadOnlyList<Registration> entrants, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rules = snapshots.Read(edition.RulesCanonicalJson);
        var format = await formats.GetAsync(rules.Format.Code, rules.Format.Version, cancellationToken)
            ?? throw new InvalidOperationException("An edition's format was resolved when its rules were, so it exists.");
        var (input, refusal) = RunDrawHandler.Plan(DrawKind.Run, rules.Format.Parameters, [.. entrants.Select(r => r.Id)], null);
        if (refusal is not null)
        {
            throw new InvalidOperationException($"A single contest takes its entrants in the order given ({refusal.Error.Code}).");
        }

        return Draw.Record(
            edition.Id,
            DrawKind.Run,
            new DrawRules(rules.Template.Code, rules.Template.Version, rules.Format.Parameters),
            Succeeded(generators.Generate(format, input!)),
            null,
            actor.ActorId,
            now);
    }

    private static T Succeeded<T>(Result<T> result)
    {
        Succeeded((Result)result);
        return result.Value;
    }

    // Two teams in a new edition: a refusal here is a bug, not an answer.
    private static void Succeeded(Result result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"A new single-contest edition can't be refused ({result.Error.Code}).");
        }
    }
}
