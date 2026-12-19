using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;

/// <summary>A competition as the team's reads name it: what the public pages may show (S09 D19).</summary>
public sealed record TeamDoorCompetitionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName);

/// <summary>An edition as the team's reads show it, with its competition (S09 D15).</summary>
public sealed record TeamDoorEditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationOpensOn,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationClosesOn,
    [property: PersonalData(PersonalDataClass.Public)] TeamDoorCompetitionResponse Competition);

/// <summary>An edition the team may apply to, with the team's registration that holds its place there (null when none).</summary>
public sealed record OpenEditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] TeamDoorEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationHolderResponse? Registration);

/// <summary><c>GET /teams/{teamId}/open-editions</c>.</summary>
public sealed record OpenEditionListResponse(IReadOnlyList<OpenEditionResponse> Items);

/// <summary>
/// One of the team's registrations (S09 D15's <c>competition-entries</c>) with its edition. The registration's fields are
/// <c>INTERNAL</c>, as the competition's read; <c>version</c> is what submit and withdraw take. <see cref="Roster"/> is the
/// entrant's roster (null until the registration is approved): the team manager opens it at <c>/teams/{teamId}/rosters/{rosterId}</c>.
/// </summary>
public sealed record CompetitionEntryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? SubmittedAt,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? DecidedAt,
    [property: PersonalData(PersonalDataClass.Internal)] string? DecisionReason,
    [property: PersonalData(PersonalDataClass.Internal)] string? Note,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version,
    [property: PersonalData(PersonalDataClass.Public)] TeamDoorEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Internal)] CompetitionEntryRosterResponse? Roster);

/// <summary>A registration's roster in the team's entries: its status and the number of active entries.</summary>
public sealed record CompetitionEntryRosterResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] RosterStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] int ActiveEntries);

/// <summary><c>GET /teams/{teamId}/competition-entries</c>.</summary>
public sealed record CompetitionEntryListResponse(IReadOnlyList<CompetitionEntryResponse> Items);

/// <summary>
/// The team's reads (S09 D15): the editions it may apply to and its registrations. Both check that the team is the
/// organisation's (<c>COMPETITION_TEAM_NOT_FOUND</c>) and take no lock. Not paged: a team enters a handful of editions.
/// </summary>
public sealed class TeamReadsHandler(CompetitionsDbContext context, ITeamDirectory teams)
{
    /// <summary>
    /// Editions of the team's variant whose registration is open and whose competition isn't archived, by competition
    /// name (sort key), then start date, then ID; each with the team's registration that holds its place, if any. The
    /// team's own status isn't considered: applying checks it.
    /// </summary>
    public async Task<Result<OpenEditionListResponse>> OpenEditionsAsync(Guid teamId, CancellationToken cancellationToken)
    {
        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return CompetitionsErrors.CompetitionTeamNotFound;
        }

        var editions = await (
                from edition in context.Set<Edition>().AsNoTracking()
                join competition in context.Set<Competition>().AsNoTracking() on edition.CompetitionId equals competition.Id
                where edition.Status == EditionStatus.RegistrationOpen
                    && competition.Variant == team.Variant
                    && competition.Status != CompetitionStatus.Archived
                orderby competition.SortKey, edition.StartDate, edition.Id
                select new EditionRow(edition, competition.Id, competition.Name, competition.ShortName))
            .ToListAsync(cancellationToken);
        var editionIds = editions.Select(e => e.Edition.Id).ToArray();
        var holders = editionIds.Length == 0
            ? []
            : await context.Set<Registration>().AsNoTracking()
                .Where(r => r.TeamId == teamId && editionIds.Contains(r.EditionId)
                    && r.Status != RegistrationStatus.Withdrawn && r.Status != RegistrationStatus.Rejected)
                .ToDictionaryAsync(r => r.EditionId, r => new RegistrationHolderResponse(r.Id, r.Status), cancellationToken);
        return Result.Success(new OpenEditionListResponse(
            [.. editions.Select(e => new OpenEditionResponse(ToResponse(e), holders.GetValueOrDefault(e.Edition.Id)))]));
    }

    /// <summary>The team's registrations, whatever their status, newest first, each with its edition.</summary>
    public async Task<Result<CompetitionEntryListResponse>> CompetitionEntriesAsync(Guid teamId, CancellationToken cancellationToken)
    {
        if ((await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).Count == 0)
        {
            return CompetitionsErrors.CompetitionTeamNotFound;
        }

        var rows = await (
                from registration in context.Set<Registration>().AsNoTracking()
                join edition in context.Set<Edition>().AsNoTracking() on registration.EditionId equals edition.Id
                join competition in context.Set<Competition>().AsNoTracking() on edition.CompetitionId equals competition.Id
                where registration.TeamId == teamId
                orderby EF.Property<DateTimeOffset>(registration, AuditColumns.CreatedAt) descending, registration.Id descending
                select new
                {
                    Registration = registration,
                    Version = EF.Property<uint>(registration, AuditColumns.Version),
                    Edition = new EditionRow(edition, competition.Id, competition.Name, competition.ShortName),
                })
            .ToListAsync(cancellationToken);
        var rosters = await context.Set<Roster>().AsNoTracking()
            .Where(r => r.TeamId == teamId)
            .Select(r => new
            {
                r.RegistrationId,
                Roster = new CompetitionEntryRosterResponse(r.Id, r.Status, r.Entries.Count(e => e.Status == RosterEntryStatus.Active)),
            })
            .ToDictionaryAsync(r => r.RegistrationId, r => r.Roster, cancellationToken);
        return Result.Success(new CompetitionEntryListResponse([.. rows.Select(row => new CompetitionEntryResponse(
            row.Registration.Id,
            row.Registration.Status,
            row.Registration.Source,
            row.Registration.SubmittedAt,
            row.Registration.DecidedAt,
            row.Registration.DecisionReason,
            row.Registration.Note,
            row.Version,
            ToResponse(row.Edition),
            rosters.GetValueOrDefault(row.Registration.Id)))]));
    }

    private static TeamDoorEditionResponse ToResponse(EditionRow row) => new(
        row.Edition.Id,
        row.Edition.Label,
        row.Edition.Status,
        row.Edition.StartDate,
        row.Edition.EndDate,
        row.Edition.RegistrationOpensOn,
        row.Edition.RegistrationClosesOn,
        new TeamDoorCompetitionResponse(row.CompetitionId, row.CompetitionName, row.CompetitionShortName));

    private sealed record EditionRow(Edition Edition, Guid CompetitionId, string CompetitionName, string? CompetitionShortName);
}

internal static class TeamReadsEndpoints
{
    public static void Map(IEndpointRouteBuilder team)
    {
        team.MapGet("/open-editions", async Task<Results<Ok<OpenEditionListResponse>, ProblemHttpResult>> (
                    Guid teamId, TeamReadsHandler handler, CancellationToken cancellationToken) =>
                Answer(await handler.OpenEditionsAsync(teamId, cancellationToken)))
            .WithName("ListTeamOpenEditions")
            .WithSummary("List the editions the team may apply to")
            .WithDescription(
                "Editions of the team's sport whose registration is open, in competitions that aren't archived, by competition " +
                "name, then start date: each with its dates, registration days and competition, and the team's registration " +
                "there that isn't withdrawn or rejected (`registration`, null when none). The team's own status isn't " +
                "considered: a team that isn't active or inactive gets the same list, and applying refuses it (409 " +
                "REGISTRATION_TEAM_UNAVAILABLE); read the team's status from the team. Not paged. A team that isn't the " +
                "organisation's is COMPETITION_TEAM_NOT_FOUND.")
            .TeamRead();

        team.MapGet("/competition-entries", async Task<Results<Ok<CompetitionEntryListResponse>, ProblemHttpResult>> (
                    Guid teamId, TeamReadsHandler handler, CancellationToken cancellationToken) =>
                Answer(await handler.CompetitionEntriesAsync(teamId, cancellationToken)))
            .WithName("ListTeamCompetitionEntries")
            .WithSummary("List the team's competition entries")
            .WithDescription(
                "The team's registrations, whatever their status, newest first: status, `source`, when it was submitted and " +
                "last decided, the decision's reason, the note, `version` (for submit and withdraw) and the edition with its " +
                "competition, and `roster` (an entrant's: its ID, status and number of active entries; null before approval). An " +
                "APPROVED registration is an entrant. Not paged. A team that isn't the organisation's is " +
                "COMPETITION_TEAM_NOT_FOUND.")
            .TeamRead();
    }

    private static RouteHandlerBuilder TeamRead(this RouteHandlerBuilder builder) => builder
        .RequireAction(CompetitionsActions.RegistrationRead)
        .ScopedBy(AssignmentScope.Team, TeamRegistrationsEndpoints.TeamIdRouteValue)
        .ProducesErrors(CompetitionsErrors.CompetitionTeamNotFound);

    private static Results<Ok<T>, ProblemHttpResult> Answer<T>(Result<T> result) =>
        result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
}
