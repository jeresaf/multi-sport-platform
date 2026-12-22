using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Features.Rosters.Entries;
using SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// Rosters through both doors (S09 D9, D10, D15, D18): the competition's
/// <c>/competitions/{competitionId}/editions/{editionId}/rosters</c> (scoped by <c>COMPETITION</c>) and the team's
/// <c>/teams/{teamId}/rosters/{rosterId}</c> (scoped by <c>TEAM</c>). The same handlers serve both; each door checks that
/// the IDs in its route belong together. A change answers the roster as <c>GET …/rosters/{rosterId}</c> does. The
/// lifecycle's routes are in <see cref="RosterLifecycleEndpoints"/>.
/// </summary>
internal static class RostersEndpoints
{
    /// <summary>The audit entity type of a roster (entry changes are the roster's).</summary>
    public const string EntityType = "Roster";

    private const string _competition =
        "A roster of another edition is ROSTER_NOT_FOUND and an edition of another competition EDITION_NOT_FOUND.";

    private const string _team =
        "Through the team's routes a team that isn't the organisation's is COMPETITION_TEAM_NOT_FOUND and another team's " +
        "roster ROSTER_NOT_FOUND.";

    private const string _changeChecks =
        "Entries change only while the roster is DRAFT or REOPENED (else 409 ROSTER_STATUS_INVALID), the team is still an " +
        "entrant (a withdrawn or disqualified registration's roster is 409 ROSTER_ENTRANT_REMOVED), the competition isn't " +
        "archived (COMPETITION_ARCHIVED) and the edition isn't cancelled (EDITION_STATUS_INVALID). Answers the roster as " +
        "GET …/rosters/{rosterId} does.";

    private const string _numberAndPosition =
        "A `shirtNumber` (one to three digits, compared exactly: \"7\" and \"07\" differ) another active entry wears is 409 " +
        "ROSTER_SHIRT_NUMBER_TAKEN with the entry and the person's name in `heldBy`. A `position` that isn't one of the " +
        "sport's (the version the edition's rules pin) is 422 ROSTER_POSITION_UNKNOWN.";

    private static readonly Error[] _changeErrors =
    [
        CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
        CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RosterNotFound, CompetitionsErrors.RosterStatusInvalid,
        CompetitionsErrors.RosterEntrantRemoved,
    ];

    public static string PathOf(Guid competitionId, Guid editionId, Guid rosterId) =>
        $"{EditionsEndpoints.PathOf(competitionId, editionId)}/rosters/{rosterId}";

    /// <summary>The competition's door: <c>…/editions/{editionId}/rosters</c>.</summary>
    public static void MapForCompetition(IEndpointRouteBuilder editions)
    {
        var rosters = editions.MapGroup("/{editionId:guid}/rosters").WithTags(CompetitionsEndpoints.Tag);

        rosters.MapGet("", async Task<Results<Ok<RosterListResponse>, ProblemHttpResult>> (
                    Guid competitionId, Guid editionId, RosterReader reader, CancellationToken cancellationToken) =>
                await reader.ListAsync(competitionId, editionId, cancellationToken) is { } list
                    ? TypedResults.Ok(list)
                    : CompetitionsErrors.EditionNotFound.ToProblem())
            .WithName("ListRosters")
            .WithSummary("List an edition's rosters")
            .WithDescription(
                "Every roster of the edition (one per entrant, created with the approval), by team name: the team named on the " +
                "edition's start, the roster's and the registration's status, and the number of active entries. An edition of " +
                "another competition is EDITION_NOT_FOUND.")
            .Competition(CompetitionsActions.RosterRead)
            .ProducesErrors(CompetitionsErrors.EditionNotFound);

        MapRoster(rosters, "/{rosterId:guid}", Competition, competitionDoor: true);
        RosterLifecycleEndpoints.MapDecisions(rosters, "/{rosterId:guid}", Competition, _competition);
        OverrideEligibilityEndpoint.Map(rosters, "/{rosterId:guid}", Competition, _competition);
        LockAllRostersEndpoint.Map(rosters);
    }

    /// <summary>The team's door: <c>/teams/{teamId}/rosters/{rosterId}</c>.</summary>
    public static void MapForTeam(IEndpointRouteBuilder team) =>
        MapRoster(team, "/rosters/{rosterId:guid}", Team, competitionDoor: false);

    private static RosterRoute Competition(HttpContext httpContext, Guid rosterId) =>
        new RosterRoute.OfCompetition(
            RouteGuid(httpContext, CompetitionsEndpoints.CompetitionIdRouteValue), RouteGuid(httpContext, "editionId"), rosterId);

    private static RosterRoute Team(HttpContext httpContext, Guid rosterId) =>
        new RosterRoute.OfTeam(RouteGuid(httpContext, TeamRegistrationsEndpoints.TeamIdRouteValue), rosterId);

    private static Guid RouteGuid(HttpContext httpContext, string name) =>
        Guid.Parse((string)httpContext.GetRouteValue(name)!, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The routes of one roster, the same through either door.</summary>
    private static void MapRoster(
        IEndpointRouteBuilder group, string path, Func<HttpContext, Guid, RosterRoute> routeOf, bool competitionDoor)
    {
        var door = competitionDoor ? string.Empty : "Team";
        var doorNote = competitionDoor ? _competition : _team;
        var lookupErrors = competitionDoor
            ? new[] { CompetitionsErrors.EditionNotFound, CompetitionsErrors.RosterNotFound }
            : [CompetitionsErrors.CompetitionTeamNotFound, CompetitionsErrors.RosterNotFound];
        var changeErrors = competitionDoor ? _changeErrors : [.. _changeErrors, CompetitionsErrors.CompetitionTeamNotFound];

        group.MapGet(path, async Task<Results<Ok<RosterResponse>, ProblemHttpResult>> (
                    Guid rosterId, HttpContext httpContext, CompetitionsDbContext context, ITeamDirectory teams, RosterReader reader,
                    CancellationToken cancellationToken) =>
                {
                    var (location, refusal) = await RosterChanges.LocateAsync(context, teams, routeOf(httpContext, rosterId), cancellationToken);
                    if (location is null)
                    {
                        return refusal!;
                    }

                    var roster = await reader.ReadAsync(location, cancellationToken);
                    roster.SetETag(httpContext.Response);
                    return TypedResults.Ok(roster);
                })
            .WithName($"Get{door}Roster")
            .WithSummary(competitionDoor ? "Get a roster" : "Get the team's roster")
            .WithDescription(
                "The roster with its team, status and history, the roster limits of the edition's current rules, the active " +
                "entries (person, number, position, the membership they came from; by number, those without one last) and the " +
                "removed ones apart with their day and reason. " + doorNote)
            .Door(CompetitionsActions.RosterRead, competitionDoor)
            .ReturnsETag()
            .ProducesErrors(lookupErrors);

        group.MapGet($"{path}/candidates", async Task<Results<Ok<RosterCandidateListResponse>, ProblemHttpResult>> (
                    Guid rosterId, HttpContext httpContext, CompetitionsDbContext context, ITeamDirectory teams, RosterReader reader,
                    CancellationToken cancellationToken) =>
                {
                    var (location, refusal) = await RosterChanges.LocateAsync(context, teams, routeOf(httpContext, rosterId), cancellationToken);
                    return location is null
                        ? refusal!
                        : TypedResults.Ok(await reader.CandidatesAsync(location, cancellationToken));
                })
            .WithName($"List{door}RosterCandidates")
            .WithSummary(competitionDoor ? "List a roster's candidates" : "List the team's roster candidates")
            .WithDescription(
                "The team's players on the roster's day (`onDate`: the later of the edition's start and today, and not after " +
                "its end), suspended members and loans included, by shirt number: each with the membership's number and " +
                "position (the entry's defaults) and `entryId` when already on this roster. " + doorNote)
            .Door(CompetitionsActions.RosterCandidates, competitionDoor)
            .ProducesErrors(lookupErrors);

        group.MapPost($"{path}/entries", (
                    Guid rosterId, AddRosterEntryRequest request, HttpContext httpContext, RosterEntriesHandler handler,
                    RosterReader reader, CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, () => handler.AddAsync(routeOf(httpContext, rosterId), request, cancellationToken)))
            .WithName($"Add{door}RosterEntry")
            .WithSummary(competitionDoor ? "Add a player to a roster" : "Add a player to the team's roster")
            .WithDescription(
                "Adds `personId`, who must be one of the team's players on the roster's day (else 422 ROSTER_PERSON_NOT_A_MEMBER; " +
                "see …/candidates). `shirtNumber` and `position` left out or null take the membership's. A person already on " +
                "this roster is 409 ROSTER_PERSON_ALREADY_ADDED; one active on another roster of the edition is 409 " +
                "ROSTER_PERSON_ON_ANOTHER_ROSTER with that roster and its team in `heldBy`. A roster with as many active " +
                "entries as the rules' `roster.max` is 409 ROSTER_FULL. " + _numberAndPosition + " " + doorNote + " " +
                _changeChecks)
            .Door(CompetitionsActions.RosterEntryAdd, competitionDoor)
            .ReturnsETag()
            .ValidateRequest<AddRosterEntryRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors([
                .. changeErrors, CommonErrors.InvalidRequest, CompetitionsErrors.RosterPersonNotAMember,
                CompetitionsErrors.RosterPersonAlreadyAdded, CompetitionsErrors.RosterPersonOnAnotherRoster, CompetitionsErrors.RosterFull,
                CompetitionsErrors.RosterShirtNumberTaken, CompetitionsErrors.RosterPositionUnknown])
            .ProducesProblem<RosterConflictProblem>(StatusCodes.Status409Conflict);

        group.MapPut($"{path}/entries/{{entryId:guid}}", (
                    Guid rosterId, Guid entryId, UpdateRosterEntryRequest request, HttpContext httpContext, RosterEntriesHandler handler,
                    RosterReader reader, CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, () => handler.UpdateAsync(routeOf(httpContext, rosterId), entryId, request, cancellationToken)))
            .WithName($"Update{door}RosterEntry")
            .WithSummary(competitionDoor ? "Change a roster entry" : "Change an entry of the team's roster")
            .WithDescription(
                "Replaces an active entry's `shirtNumber` and `position` (a field left out or null clears it). An unknown entry " +
                "is ROSTER_ENTRY_NOT_FOUND, a removed one 409 ROSTER_ENTRY_REMOVED. " + _numberAndPosition + " " + doorNote + " " +
                _changeChecks)
            .Door(CompetitionsActions.RosterEntryUpdate, competitionDoor)
            .ReturnsETag()
            .ValidateRequest<UpdateRosterEntryRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors([
                .. changeErrors, CommonErrors.InvalidRequest, CompetitionsErrors.RosterEntryNotFound, CompetitionsErrors.RosterEntryRemoved,
                CompetitionsErrors.RosterShirtNumberTaken, CompetitionsErrors.RosterPositionUnknown])
            .ProducesProblem<RosterConflictProblem>(StatusCodes.Status409Conflict);

        group.MapPost($"{path}/entries/{{entryId:guid}}/remove", (
                    Guid rosterId, Guid entryId, RemoveRosterEntryRequest request, HttpContext httpContext, RosterEntriesHandler handler,
                    RosterReader reader, CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, () => handler.RemoveAsync(routeOf(httpContext, rosterId), entryId, request, cancellationToken)))
            .WithName($"Remove{door}RosterEntry")
            .WithSummary(competitionDoor ? "Remove a player from a roster" : "Remove a player from the team's roster")
            .WithDescription(
                "Removes an active entry, with a reason (body `{ \"reason\": … }`, required, at most 500 characters, kept " +
                "permanently in the entry and the audit trail: don't include personal data). The entry stays, listed with the " +
                "removed ones; adding the person again makes a new entry. An unknown entry is ROSTER_ENTRY_NOT_FOUND, a removed " +
                "one 409 ROSTER_ENTRY_REMOVED. " + doorNote + " " + _changeChecks)
            .Door(CompetitionsActions.RosterEntryRemove, competitionDoor)
            .ReturnsETag()
            .ValidateRequest<RemoveRosterEntryRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors([
                .. changeErrors, CommonErrors.ReasonRequired, CompetitionsErrors.RosterEntryNotFound, CompetitionsErrors.RosterEntryRemoved]);

        RosterLifecycleEndpoints.MapSubmit(group, path, routeOf, competitionDoor, doorNote);
        RecheckEligibilityEndpoint.Map(group, path, routeOf, competitionDoor, doorNote);
    }

    /// <summary>The action and the scope of the door: <c>COMPETITION</c> on the competition's routes, <c>TEAM</c> on the team's.</summary>
    internal static RouteHandlerBuilder Door(this RouteHandlerBuilder builder, ActionDefinition action, bool competitionDoor) =>
        competitionDoor
            ? builder.Competition(action)
            : builder.RequireAction(action).ScopedBy(AssignmentScope.Team, TeamRegistrationsEndpoints.TeamIdRouteValue);

    private static RouteHandlerBuilder Competition(this RouteHandlerBuilder builder, ActionDefinition action) =>
        builder.RequireAction(action).ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue);

    /// <summary>Runs <paramref name="change"/> and answers the saved roster as <c>GET …/rosters/{rosterId}</c> does, or the refusal.</summary>
    internal static async Task<Results<Ok<RosterResponse>, ProblemHttpResult>> AnswerAsync(
        RosterReader reader, HttpContext httpContext, Func<Task<(RosterLocation? Location, ProblemHttpResult? Refusal)>> change)
    {
        var (location, refusal) = await change();
        if (location is null)
        {
            return refusal!;
        }

        // Saved and committed: the read is not cancelled with the request.
        var roster = await reader.ReadAsync(location, CancellationToken.None);
        roster.SetETag(httpContext.Response);
        return TypedResults.Ok(roster);
    }
}
