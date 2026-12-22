using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;

/// <summary>
/// One edition of a competition of the request's tenant, whatever its status; another competition's edition, like
/// another tenant's (RLS), is not found (S09 D15).
/// </summary>
public sealed class GetEditionHandler(CompetitionsDbContext context, StructureReader structure)
{
    public async Task<Result<EditionResponse>> HandleAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var found = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.Id == editionId && e.CompetitionId == competitionId)
            .Select(e => new { Edition = e, Version = EF.Property<uint>(e, AuditColumns.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return CompetitionsErrors.EditionNotFound;
        }

        var e = found.Edition;
        var rules = new EditionRulesResponse(
            new EditionTemplateResponse(e.RulesTemplateCode, e.RulesTemplateVersion),
            new EditionFormatResponse(e.RulesFormatCode, e.RulesFormatVersion, ValuesOf(e.RulesParametersJson)),
            ValuesOf(e.RulesOverridesJson),
            e.RulesHash,
            e.CurrentRulesVersion);
        var counts = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.EditionId == editionId
                && (r.Status == RegistrationStatus.Approved || r.Status == RegistrationStatus.Submitted || r.Status == RegistrationStatus.Waitlisted))
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        var registrations = new EditionRegistrationCountsResponse(
            counts.GetValueOrDefault(RegistrationStatus.Approved),
            counts.GetValueOrDefault(RegistrationStatus.Submitted),
            counts.GetValueOrDefault(RegistrationStatus.Waitlisted));
        var rosterCounts = await (
                from roster in context.Set<Roster>().AsNoTracking()
                join registration in context.Set<Registration>().AsNoTracking() on roster.RegistrationId equals registration.Id
                where roster.EditionId == editionId && registration.Status == RegistrationStatus.Approved
                group roster by roster.Status into g
                select new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        var rosters = new EditionRosterCountsResponse(
            rosterCounts.GetValueOrDefault(RosterStatus.Draft),
            rosterCounts.GetValueOrDefault(RosterStatus.Submitted),
            rosterCounts.GetValueOrDefault(RosterStatus.Approved),
            rosterCounts.GetValueOrDefault(RosterStatus.Locked),
            rosterCounts.GetValueOrDefault(RosterStatus.Reopened));
        var (structureStatus, stale) = await structure.SummaryAsync(e, cancellationToken);
        return Result.Success(new EditionResponse(
            e.Id, e.CompetitionId, e.Label, e.Slug, e.StartDate, e.EndDate, e.RegistrationOpensOn, e.RegistrationClosesOn,
            e.EntryMode, e.Status, rules, registrations, rosters, new EditionStructureResponse(structureStatus, stale), found.Version));
    }

    /// <summary>A stored JSON object of rules values (parameters or overrides) by code or path.</summary>
    // Stored only after the resolver read every value, so each one reads again.
    internal static Dictionary<string, ParameterValue> ValuesOf(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, ParameterValue>>(json)
            ?? throw new InvalidOperationException("An edition's stored rules values are a JSON object.");
}

internal static class GetEditionEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapGet("/{editionId:guid}", HandleAsync)
        .WithName("GetEdition")
        .WithSummary("Get an edition")
        .WithDescription(
            "An edition of the competition, whatever its status: label, slug, dates, registration days, entry mode, status, " +
            "the rules it asked for (`rules`: the template and format at the versions used, the format's parameters and " +
            "the overrides as sent, the snapshot's `hash`, and `currentVersion`: the frozen version they are, null while the " +
            "edition is a draft), `registrations` (the checklist's counts: `approved` entrants, `submitted` and " +
            "`waitlisted` registrations waiting for a decision), `rosters` (the entrants' rosters by status), `structure` (its `status` and, while DRAFT, whether the draw is `stale`) and `version` (also the `ETag`). An edition of another " +
            "competition is EDITION_NOT_FOUND.")
        .RequireAction(CompetitionsActions.EditionRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(CompetitionsErrors.EditionNotFound);

    private static async Task<Results<Ok<EditionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        GetEditionHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
