using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>What the fixtures' admin reads share (S10 D19): the edition, and contests answered with their teams, flags and conflicts. Takes no lock.</summary>
public sealed class FixtureReader(
    MatchOperationsDbContext context,
    FixtureConflictFinder finder,
    ICompetitionStructure structures,
    ICompetitionDirectory competitions,
    ITeamDirectory teams,
    IVenueDirectory venues)
{
    /// <summary>The edition, or null when the tenant's competition <paramref name="competitionId"/> has no such edition.</summary>
    public async Task<EditionStructureView?> FindEditionAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await structures.GetAsync(editionId, cancellationToken);
        return edition?.CompetitionId == competitionId ? edition : null;
    }

    /// <summary>The contests of <paramref name="contests"/>, in its order.</summary>
    public async Task<IReadOnlyList<FixtureResponse>> ReadAsync(
        EditionStructureView edition, IQueryable<Contest> contests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var rows = await contests.AsNoTracking()
            .Select(c => new { Contest = c, c.Participants, Version = EF.Property<uint>(c, AuditColumns.Version) })
            .ToListAsync(cancellationToken);

        var draftIds = rows.Where(row => row.Contest.Publication == FixturePublication.Draft).Select(row => row.Contest.Id).ToList();
        var conflicts = draftIds.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<FixtureConflict>>()
            : await finder.FindAsync(edition, draftIds, cancellationToken);
        var described = await DescribeAsync(conflicts, cancellationToken);

        // As on its day (D19): a side of a dated fixture is looked up by team and day, of an undated one by team.
        var sides = rows.SelectMany(row => row.Participants, (row, side) => (row.Contest.LocalDate, side.TeamId)).ToList();
        var names = await TeamsAsync(sides.Where(s => s.LocalDate is null).Select(s => s.TeamId), cancellationToken);
        var dated = sides.Where(s => s is { LocalDate: not null, TeamId: not null })
            .Select(s => new TeamOnDate(s.TeamId!.Value, s.LocalDate!.Value)).Distinct().ToList();
        var namesOnDays = dated.Count == 0
            ? new Dictionary<TeamOnDate, TeamSummary>()
            : await teams.GetSummariesOnDatesAsync(dated, cancellationToken);
        var places = await VenuesAsync(rows.Select(row => row.Contest.VenueId), cancellationToken);
        var entrants = EntrantsOf(edition);
        return
        [
            .. rows.Select(row =>
            {
                var contest = row.Contest;
                var home = SideOf(row.Participants.Single(p => p.Side == ContestSide.Home), contest.LocalDate);
                var away = SideOf(row.Participants.Single(p => p.Side == ContestSide.Away), contest.LocalDate);
                return new FixtureResponse(
                    contest.Id,
                    contest.Source,
                    new FixtureStageResponse(contest.StageId, contest.StagePosition, contest.StageCode),
                    new FixtureRoundResponse(contest.RoundId, contest.RoundNumber, contest.RoundCode),
                    contest.PairingId,
                    contest.PairingCode,
                    contest.Sequence,
                    contest.Publication,
                    contest.Status,
                    home,
                    away,
                    ScheduleOf(contest),
                    contest.VenueId is { } venue ? places.GetValueOrDefault(venue) : null,
                    contest.DrawId != edition.Structure?.DrawId,
                    home.Removed || away.Removed,
                    described.GetValueOrDefault(contest.Id, []),
                    row.Version);
            }),
        ];

        FixtureSideResponse SideOf(ContestParticipant side, DateOnly? day) => new(
            side.Kind,
            side.RegistrationId,
            side.TeamId is { } team ? TeamOf(team, day) : null,
            side.RegistrationId is { } registration && !entrants.Contains(registration),
            side.SourcePairingCode);

        FixtureTeamResponse? TeamOf(Guid team, DateOnly? day) =>
            day is null ? names.GetValueOrDefault(team)
            : namesOnDays.TryGetValue(new TeamOnDate(team, day.Value), out var summary) ? ToResponse(summary)
            : null;
    }

    /// <summary>
    /// The conflicts by contest, each with the other contest it names. The reads take no lock, so a draft can change between
    /// them: one deleted or without its date now clashes with nothing.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflictResponse>>> DescribeAsync(
        IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>> conflicts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        var others = await ReadOthersAsync(
            [.. conflicts.Values.SelectMany(found => found).Select(conflict => conflict.OtherContestId).OfType<Guid>().Distinct()], cancellationToken);
        return conflicts.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<FixtureConflictResponse>)
            [
                .. pair.Value.Where(c => c.OtherContestId is not { } id || others.ContainsKey(id))
                    .Select(c => new FixtureConflictResponse(c.Code, c.Severity, c.OtherContestId is { } id ? others[id] : null)),
            ]);
    }

    /// <summary>The contests a clash names, by ID, those that still have a date.</summary>
    public async Task<IReadOnlyDictionary<Guid, ConflictingFixtureResponse>> ReadOthersAsync(
        IReadOnlyCollection<Guid> contestIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contestIds);
        var others = contestIds.Count == 0
            ? []
            : await context.Set<Contest>().AsNoTracking().Include(c => c.Participants)
                .Where(c => contestIds.Contains(c.Id) && c.StartsAt != null)
                .ToListAsync(cancellationToken);
        if (others.Count == 0)
        {
            return new Dictionary<Guid, ConflictingFixtureResponse>();
        }

        var editions = (await competitions.GetEditionsAsync([.. others.Select(o => o.EditionId).Distinct()], cancellationToken))
            .ToDictionary(e => e.Id);
        var sides = others
            .SelectMany(o => o.Participants, (o, side) => (o.LocalDate, side.TeamId))
            .Where(s => s.TeamId is not null)
            .Select(s => new TeamOnDate(s.TeamId!.Value, s.LocalDate!.Value))
            .Distinct().ToList();
        var names = sides.Count == 0
            ? new Dictionary<TeamOnDate, TeamSummary>()
            : await teams.GetSummariesOnDatesAsync(sides, cancellationToken);
        return others.ToDictionary(o => o.Id, OtherOf);

        ConflictingFixtureResponse OtherOf(Contest other)
        {
            var edition = editions[other.EditionId];
            return new(
                other.Id,
                other.CompetitionId,
                edition.Competition.Name,
                other.EditionId,
                edition.Label,
                SideOf(other, ContestSide.Home),
                SideOf(other, ContestSide.Away),
                ScheduleOf(other) ?? throw new InvalidOperationException("Only a dated contest clashes with another."));
        }

        ConflictingSideResponse SideOf(Contest other, ContestSide side)
        {
            var participant = other.Participants.Single(p => p.Side == side);
            return new(
                participant.Kind,
                participant.TeamId is { } team && names.TryGetValue(new TeamOnDate(team, other.LocalDate!.Value), out var summary)
                    ? ToResponse(summary)
                    : null,
                participant.SourcePairingCode);
        }
    }

    /// <summary>
    /// Why the conflicts stop a publish or a reschedule (S10 D11), listing them by fixture in the order of
    /// <paramref name="contestIds"/>: one that is refused, or warnings nobody <paramref name="reviewed"/>. Null when they don't.
    /// </summary>
    public async Task<ProblemHttpResult?> RefusalOfAsync(
        IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>> conflicts,
        IEnumerable<Guid> contestIds,
        bool? reviewed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        var refused = conflicts.Values.SelectMany(c => c).Any(c => c.Severity == ConflictHandling.Refuse);
        if (!refused && (conflicts.Count == 0 || reviewed == true))
        {
            return null;
        }

        var problem = new FieldRefusal(
            refused ? MatchOperationsErrors.FixtureConflict : MatchOperationsErrors.FixtureConflictReviewRequired).ToProblem();
        var described = await DescribeAsync(conflicts, cancellationToken);
        problem.ProblemDetails.Extensions[FixtureConflictProblem.ConflictsExtension] = contestIds
            .Where(described.ContainsKey)
            .Select(id => new ConflictedFixtureResponse(id, described[id]))
            .ToList();
        return problem;
    }

    /// <summary>The fixture's schedule versions, newest first, with their venues as they are now.</summary>
    public async Task<IReadOnlyList<FixtureScheduleVersionResponse>> VersionsAsync(Guid contestId, CancellationToken cancellationToken)
    {
        var versions = await context.Set<ContestScheduleVersion>().AsNoTracking()
            .Where(v => v.ContestId == contestId)
            .OrderByDescending(v => v.Version)
            .ToListAsync(cancellationToken);
        var places = await VenuesAsync(versions.Select(v => v.VenueId), cancellationToken);
        return
        [
            .. versions.Select(v => new FixtureScheduleVersionResponse(
                v.Version,
                ScheduleOf(v.StartsAt, v.LocalDate, v.TimeZone, v.PlannedEndAt),
                v.VenueId is { } venue ? places.GetValueOrDefault(venue) : null,
                v.Reason,
                v.PublicNote,
                v.ActorKind,
                v.ActorId,
                v.OccurredAt)),
        ];
    }

    /// <summary>The fixture's status changes, newest first.</summary>
    public async Task<IReadOnlyList<FixtureStatusChangeResponse>> StatusChangesAsync(Guid contestId, CancellationToken cancellationToken) =>
        await context.Set<ContestStatusChange>().AsNoTracking()
            .Where(s => s.ContestId == contestId)
            .OrderByDescending(s => s.OccurredAt).ThenByDescending(s => s.Id)
            .Select(s => new FixtureStatusChangeResponse(s.FromStatus, s.ToStatus, s.Reason, s.PublicNote, s.ActorKind, s.ActorId, s.OccurredAt))
            .ToListAsync(cancellationToken);

    private async Task<Dictionary<Guid, FixtureVenueResponse>> VenuesAsync(IEnumerable<Guid?> venueIds, CancellationToken cancellationToken)
    {
        var ids = venueIds.OfType<Guid>().Distinct().ToList();
        return ids.Count == 0
            ? []
            : (await venues.GetSummariesAsync(ids, cancellationToken))
                .ToDictionary(v => v.Id, ToResponse);
    }

    /// <summary>The contest's schedule, or null while it has no date.</summary>
    internal static FixtureScheduleResponse? ScheduleOf(Contest contest) =>
        contest is { StartsAt: { } startsAt, LocalDate: { } localDate, TimeZone: { } timeZone, PlannedEndAt: { } plannedEndAt }
            ? ScheduleOf(startsAt, localDate, timeZone, plannedEndAt)
            : null;

    private static FixtureScheduleResponse ScheduleOf(DateTimeOffset startsAt, DateOnly localDate, string timeZone, DateTimeOffset plannedEndAt) => new(
        startsAt,
        localDate,
        ContestSchedule.LocalTimeOf(startsAt, timeZone).ToString("HH:mm", CultureInfo.InvariantCulture),
        timeZone,
        plannedEndAt);

    internal static FixtureTeamResponse ToResponse(TeamSummary team) => new(team.Id, team.Name, team.ShortName, team.Code);

    internal static FixtureVenueResponse ToResponse(VenueSummary venue) => new(venue.Id, venue.Name, venue.ShortName, venue.City, venue.Status);

    /// <summary>The teams by ID, with their current names.</summary>
    public async Task<IReadOnlyDictionary<Guid, FixtureTeamResponse>> TeamsAsync(IEnumerable<Guid?> teamIds, CancellationToken cancellationToken)
    {
        var ids = teamIds.OfType<Guid>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<Guid, FixtureTeamResponse>()
            : (await teams.GetSummariesAsync(ids, onDate: null, cancellationToken))
                .ToDictionary(team => team.Id, ToResponse);
    }

    /// <summary>The registrations that are entrants now.</summary>
    public static IReadOnlySet<Guid> EntrantsOf(EditionStructureView edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return edition.Entrants.Select(entrant => entrant.RegistrationId).ToHashSet();
    }
}
