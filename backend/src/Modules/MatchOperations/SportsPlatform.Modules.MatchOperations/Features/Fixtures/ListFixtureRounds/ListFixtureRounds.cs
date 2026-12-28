using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtureRounds;

/// <summary>
/// An edition's rounds. <c>structurePublished</c> is false while the edition has no published structure: the rounds are then
/// only those its fixtures came from.
/// </summary>
public sealed record ListFixtureRoundsResponse(
    [property: PersonalData(PersonalDataClass.Internal)] bool StructurePublished,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureRoundSummaryResponse> Items);

/// <summary>
/// A round with its byes and its fixtures counted once each: a draft, published (neither postponed, cancelled nor
/// abandoned), postponed, cancelled or abandoned. <c>undated</c> counts the drafts without a date. <c>firstDay</c> and
/// <c>lastDay</c> are the days of the fixtures that are neither postponed nor cancelled (an abandoned one was played on its
/// day), null while none has one. <c>structureChanged</c> marks a round that isn't
/// of the published structure. <c>conflicts</c> counts the drafts that have one (D10).
/// </summary>
public sealed record FixtureRoundSummaryResponse(
    [property: PersonalData(PersonalDataClass.Internal)] FixtureStageResponse Stage,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureRoundResponse Round,
    [property: PersonalData(PersonalDataClass.Internal)] bool StructureChanged,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureByeResponse> Byes,
    [property: PersonalData(PersonalDataClass.Internal)] int Drafts,
    [property: PersonalData(PersonalDataClass.Internal)] int Published,
    [property: PersonalData(PersonalDataClass.Internal)] int Postponed,
    [property: PersonalData(PersonalDataClass.Internal)] int Cancelled,
    [property: PersonalData(PersonalDataClass.Internal)] int Abandoned,
    [property: PersonalData(PersonalDataClass.Internal)] int Undated,
    [property: PersonalData(PersonalDataClass.Internal)] int Conflicts,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? FirstDay,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? LastDay);

/// <summary>A bye: the entrant that has no opponent in the round (S10 D6). <c>removed</c> when it is no longer an entrant.</summary>
public sealed record FixtureByeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] string PairingCode,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? RegistrationId,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] bool Removed);

/// <summary>
/// An edition's rounds with their counts (<c>fixture.read</c>, S10 D19): every round of the published structure, with its
/// byes, and any other round that still has fixtures.
/// </summary>
public sealed class ListFixtureRoundsHandler(MatchOperationsDbContext context, FixtureReader reader, FixtureConflictFinder finder)
{
    public async Task<Result<ListFixtureRoundsResponse>> HandleAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        if (await reader.FindEditionAsync(competitionId, editionId, cancellationToken) is not { } edition)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        var counts = await context.Set<Contest>().AsNoTracking()
            .Where(c => c.EditionId == editionId)
            .GroupBy(c => new { c.StageId, c.StagePosition, c.StageCode, c.RoundId, c.RoundNumber, c.RoundCode })
            .Select(g => new RoundCounts(
                new FixtureStageResponse(g.Key.StageId, g.Key.StagePosition, g.Key.StageCode),
                new FixtureRoundResponse(g.Key.RoundId, g.Key.RoundNumber, g.Key.RoundCode),
                g.Count(c => c.Publication == FixturePublication.Draft),
                g.Count(c => c.Publication == FixturePublication.Published && c.Status != ContestStatus.Postponed
                    && c.Status != ContestStatus.Cancelled && c.Status != ContestStatus.Abandoned),
                g.Count(c => c.Status == ContestStatus.Postponed),
                g.Count(c => c.Status == ContestStatus.Cancelled),
                g.Count(c => c.Status == ContestStatus.Abandoned),
                g.Count(c => c.Publication == FixturePublication.Draft && c.StartsAt == null),
                g.Min(c => c.Status != ContestStatus.Postponed && c.Status != ContestStatus.Cancelled ? c.LocalDate : null),
                g.Max(c => c.Status != ContestStatus.Postponed && c.Status != ContestStatus.Cancelled ? c.LocalDate : null)))
            .ToDictionaryAsync(row => row.Round.Id, cancellationToken);
        var conflicting = (await finder.FindAsync(edition, contestIds: null, cancellationToken)).Keys.ToList();
        var conflicts = conflicting.Count == 0
            ? []
            : await context.Set<Contest>().Where(c => conflicting.Contains(c.Id))
                .GroupBy(c => c.RoundId)
                .Select(g => new { RoundId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.RoundId, g => g.Count, cancellationToken);
        var published = (edition.Structure?.Stages ?? [])
            .SelectMany((stage, index) => stage.Rounds.Select(round => (
                Stage: new FixtureStageResponse(stage.StageId, index + 1, stage.Code),
                Round: round,
                Byes: round.Pairings.Where(pairing => pairing.IsBye).ToList())))
            .ToList();
        var teams = await reader.TeamsAsync(published.SelectMany(p => p.Byes).Select(bye => EntrantOf(bye)?.TeamId), cancellationToken);
        var entrants = FixtureReader.EntrantsOf(edition);

        var current = published.Select(p => ToResponse(
            counts.GetValueOrDefault(p.Round.RoundId)
                ?? new RoundCounts(p.Stage, new FixtureRoundResponse(p.Round.RoundId, p.Round.Number, p.Round.Code), 0, 0, 0, 0, 0, 0, null, null),
            structureChanged: false,
            [.. p.Byes.Select(ByeOf)]));
        var currentIds = published.Select(p => p.Round.RoundId).ToHashSet();
        var others = counts.Values.Where(row => !currentIds.Contains(row.Round.Id)).Select(row => ToResponse(row, structureChanged: true, []));
        return Result.Success(new ListFixtureRoundsResponse(
            edition.Structure is not null,
            [.. current.Concat(others).OrderBy(r => r.Stage.Position).ThenBy(r => r.Round.Number).ThenBy(r => r.StructureChanged).ThenBy(r => r.Round.Id)]));

        FixtureRoundSummaryResponse ToResponse(RoundCounts row, bool structureChanged, IReadOnlyList<FixtureByeResponse> byes) => new(
            row.Stage, row.Round, structureChanged, byes, row.Drafts, row.Published, row.Postponed, row.Cancelled,
            row.Abandoned, row.Undated, conflicts.GetValueOrDefault(row.Round.Id), row.FirstDay, row.LastDay);

        FixtureByeResponse ByeOf(PairingView bye)
        {
            var side = EntrantOf(bye);
            return new FixtureByeResponse(
                bye.Code,
                side?.RegistrationId,
                side?.TeamId is { } team ? teams.GetValueOrDefault(team) : null,
                side?.RegistrationId is { } registration && !entrants.Contains(registration));
        }
    }

    private static PairingSideView? EntrantOf(PairingView bye) =>
        bye.Home.Kind == PairingSideKind.Entrant ? bye.Home : bye.Away.Kind == PairingSideKind.Entrant ? bye.Away : null;

    private sealed record RoundCounts(
        FixtureStageResponse Stage, FixtureRoundResponse Round, int Drafts, int Published, int Postponed, int Cancelled,
        int Abandoned, int Undated, DateOnly? FirstDay, DateOnly? LastDay);
}

/// <summary><c>GET …/fixtures/rounds</c>.</summary>
internal static class ListFixtureRoundsEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapGet("/rounds", HandleAsync)
        .WithName("ListFixtureRounds")
        .WithSummary("List an edition's rounds with their fixtures counted")
        .WithDescription(
            "Every round of the edition's published structure in playing order, with its `byes` and its fixtures counted once " +
            "each: `drafts`, `published` (neither postponed, cancelled nor abandoned), `postponed`, `cancelled` and `abandoned`. `undated` counts the drafts without a date and `conflicts` the drafts with a conflict; `firstDay` and `lastDay` are the " +
            "days of those neither postponed nor cancelled. A round of an earlier " +
            "draw that still has fixtures is listed too, with `structureChanged`. While no structure is published " +
            "(`structurePublished` false) only those are listed. An edition of another competition is " +
            "FIXTURE_EDITION_NOT_FOUND. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.FixtureRead)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .ProducesErrors(MatchOperationsErrors.FixtureEditionNotFound);

    private static async Task<Results<Ok<ListFixtureRoundsResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId, Guid editionId, ListFixtureRoundsHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
