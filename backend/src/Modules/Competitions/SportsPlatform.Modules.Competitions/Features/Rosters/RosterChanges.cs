using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// The roster a route names (S09 D15): through the competition's door (<c>/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}</c>)
/// or the team's (<c>/teams/{teamId}/rosters/{rosterId}</c>). Each door checks that the IDs in its route belong together
/// and answers <c>404</c> otherwise.
/// </summary>
public abstract record RosterRoute(Guid RosterId)
{
    /// <summary>The competition's door.</summary>
    public sealed record OfCompetition(Guid CompetitionId, Guid EditionId, Guid RosterId) : RosterRoute(RosterId);

    /// <summary>The team's door.</summary>
    public sealed record OfTeam(Guid TeamId, Guid RosterId) : RosterRoute(RosterId);
}

/// <summary>Where a roster lives: what both doors resolve their route to.</summary>
public sealed record RosterLocation(Guid CompetitionId, Guid EditionId, Guid RosterId);

/// <summary>
/// What the reads and changes of rosters share (S09 D9, D10, D15, D22): resolving a route, the lock, the checks on the
/// competition, the edition and the registration, the roster's day and its rules, and saving.
/// </summary>
internal static class RosterChanges
{
    /// <summary>The holder of a refused shirt number or person, in the Problem Details.</summary>
    public const string HeldByExtension = "heldBy";

    /// <summary>
    /// The roster's location, or the refusal: through the team's door an unknown team is <c>COMPETITION_TEAM_NOT_FOUND</c>
    /// and another team's roster <c>ROSTER_NOT_FOUND</c>; through the competition's, a roster of another edition and an
    /// edition of another competition are <c>ROSTER_NOT_FOUND</c> and <c>EDITION_NOT_FOUND</c>.
    /// </summary>
    public static async Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> LocateAsync(
        CompetitionsDbContext context, ITeamDirectory teams, RosterRoute route, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(route);
        switch (route)
        {
            case RosterRoute.OfCompetition competition:
                {
                    var edition = await context.Set<Edition>().AsNoTracking()
                        .AnyAsync(e => e.Id == competition.EditionId && e.CompetitionId == competition.CompetitionId, cancellationToken);
                    if (!edition)
                    {
                        return (null, CompetitionsErrors.EditionNotFound.ToProblem());
                    }

                    var roster = await context.Set<Roster>().AsNoTracking()
                        .AnyAsync(r => r.Id == competition.RosterId && r.EditionId == competition.EditionId, cancellationToken);
                    return roster
                        ? (new RosterLocation(competition.CompetitionId, competition.EditionId, competition.RosterId), null)
                        : (null, CompetitionsErrors.RosterNotFound.ToProblem());
                }

            case RosterRoute.OfTeam team:
                {
                    if ((await teams.GetSummariesAsync([team.TeamId], onDate: null, cancellationToken)).Count == 0)
                    {
                        return (null, CompetitionsErrors.CompetitionTeamNotFound.ToProblem());
                    }

                    var location = await (
                            from roster in context.Set<Roster>().AsNoTracking()
                            join edition in context.Set<Edition>().AsNoTracking() on roster.EditionId equals edition.Id
                            where roster.Id == team.RosterId && roster.TeamId == team.TeamId
                            select new RosterLocation(edition.CompetitionId, edition.Id, roster.Id))
                        .SingleOrDefaultAsync(cancellationToken);
                    return location is null ? (null, CompetitionsErrors.RosterNotFound.ToProblem()) : (location, null);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(route), route, "A roster is reached through one of two doors.");
        }
    }

    /// <summary>
    /// Holds <c>competition.rosters:&lt;tenantId&gt;</c> until the transaction ends (D22): shirt numbers, one roster per
    /// person and edition, <c>roster.max</c>.
    /// </summary>
    public static async Task LockRostersAsync(CompetitionsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"competition.rosters:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>
    /// Under the rosters lock: the competition's and the edition's rows share-locked (the order every registration change
    /// takes), the roster loaded with its entries, and its registration's row share-locked, so a withdrawal waits for the
    /// change. An archived competition is <c>COMPETITION_ARCHIVED</c>, a cancelled edition <c>EDITION_STATUS_INVALID</c>
    /// (rosters change in every other status, S09-T4a plan), and a registration no longer approved
    /// <c>ROSTER_ENTRANT_REMOVED</c>.
    /// </summary>
    public static async Task<(Edition? Edition, Roster? Roster, ProblemHttpResult? Refusal)> LoadForChangeAsync(
        CompetitionsDbContext context, RosterLocation location, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, location.CompetitionId, cancellationToken);
        if (variant is null)
        {
            return (null, null, competitionRefusal);
        }

        var (edition, editionRefusal) = await RegistrationChanges.LockEditionAsync(
            context, location.CompetitionId, location.EditionId, cancellationToken);
        if (edition is null)
        {
            return (null, null, editionRefusal);
        }

        if (edition.Status == EditionStatus.Cancelled)
        {
            return (null, null, CompetitionsErrors.EditionStatusInvalid.ToProblem());
        }

        var roster = await context.Set<Roster>()
            .Include(r => r.Entries)
            .SingleOrDefaultAsync(r => r.Id == location.RosterId && r.EditionId == location.EditionId, cancellationToken);
        if (roster is null)
        {
            return (null, null, CompetitionsErrors.RosterNotFound.ToProblem());
        }

        var registrationStatus = await context.Set<Registration>()
            .FromSql($"SELECT *, xmin FROM competition.registrations WHERE id = {roster.RegistrationId} FOR SHARE")
            .AsNoTracking()
            .Select(r => r.Status)
            .SingleAsync(cancellationToken);
        return registrationStatus == RegistrationStatus.Approved
            ? (edition, roster, null)
            : (null, null, CompetitionsErrors.RosterEntrantRemoved.ToProblem());
    }

    /// <summary>
    /// The roster's day (D10): the later of the edition's start and the tenant's today, and not after the edition's end.
    /// Worked out again at each use, so a membership whose last day has passed stops counting.
    /// </summary>
    public static DateOnly DayOf(Edition edition, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var day = today > edition.StartDate ? today : edition.StartDate;
        return day > edition.EndDate ? edition.EndDate : day;
    }

    /// <summary>
    /// Saves a roster change. Two changes that miss each other's lock (never while every write holds it) meet the
    /// partial unique indexes: a number worn twice is <c>ROSTER_SHIRT_NUMBER_TAKEN</c>, a person added twice
    /// <c>ROSTER_PERSON_ALREADY_ADDED</c>, instead of 500.
    /// </summary>
    public static async Task<Result> SaveAsync(CompetitionsDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await context.SaveChangesResultAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RosterEntryConfiguration.ShirtNumberIndex,
        })
        {
            return Result.Failure(CompetitionsErrors.RosterShirtNumberTaken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RosterEntryConfiguration.PersonIndex,
        })
        {
            return Result.Failure(CompetitionsErrors.RosterPersonAlreadyAdded);
        }
    }
}
