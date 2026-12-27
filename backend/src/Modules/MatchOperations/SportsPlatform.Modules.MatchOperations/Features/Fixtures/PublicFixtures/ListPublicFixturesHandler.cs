using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Platform.Contracts.Media;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;

/// <summary>
/// The published fixtures of the request's public tenant (query filter and RLS), without those of archived competitions,
/// which the query leaves out so that pages and nearest days stay right (S10 D21). Ordered by day, start and ID. A fixture's
/// day is its current schedule version's, so a postponed one stays on the last day it had.
/// </summary>
public sealed class ListPublicFixturesHandler(
    MatchOperationsDbContext context,
    ICompetitionDirectory competitions,
    ITeamDirectory teams,
    IVenueDirectory venues,
    IMediaAssets media,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<ListPublicFixturesResponse> HandleAsync(PublicFixturesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var fixtures = await PublishedAsync(query.Variant, cancellationToken);
        return query.IsByDay
            ? await ByDayAsync(fixtures, query.Date ?? await TodayAsync(cancellationToken), cancellationToken)
            : await PageAsync(fixtures, query, cancellationToken);
    }

    private async Task<ListPublicFixturesResponse> ByDayAsync(IQueryable<PublishedFixture> fixtures, DateOnly date, CancellationToken cancellationToken)
    {
        // First in order rather than a maximum or minimum, so the index by day stops at the first match.
        var previous = await fixtures.Where(f => f.Version.LocalDate < date).OrderByDescending(f => f.Version.LocalDate)
            .Select(f => (DateOnly?)f.Version.LocalDate).FirstOrDefaultAsync(cancellationToken);
        var next = await fixtures.Where(f => f.Version.LocalDate > date).OrderBy(f => f.Version.LocalDate)
            .Select(f => (DateOnly?)f.Version.LocalDate).FirstOrDefaultAsync(cancellationToken);
        var rows = await RowsAsync(InOrder(fixtures.Where(f => f.Version.LocalDate == date)), cancellationToken);
        return new ListPublicFixturesResponse(
            new PublicFixtureDayResponse(date, previous, next), await DescribeAsync(rows, cancellationToken), new PublicPageInfo(null, HasMore: false));
    }

    private async Task<ListPublicFixturesResponse> PageAsync(
        IQueryable<PublishedFixture> fixtures, PublicFixturesQuery query, CancellationToken cancellationToken)
    {
        if (query.EditionId is { } edition)
        {
            fixtures = fixtures.Where(f => f.Contest.EditionId == edition);
        }

        if (query.TeamId is { } team)
        {
            // An archived team has no public page, so no list of its own either.
            if ((await teams.GetSummariesAsync([team], onDate: null, cancellationToken)).SingleOrDefault() is null or { Status: TeamStatus.Archived })
            {
                return new ListPublicFixturesResponse(null, [], new PublicPageInfo(null, HasMore: false));
            }

            fixtures = fixtures.Where(f => f.Contest.Participants.Any(p => p.TeamId == team));
        }

        if (query.From is { } from)
        {
            fixtures = fixtures.Where(f => f.Version.LocalDate >= from);
        }

        if (query.To is { } to)
        {
            fixtures = fixtures.Where(f => f.Version.LocalDate <= to);
        }

        if (query.After is { } after)
        {
            fixtures = fixtures.Where(f =>
                f.Version.LocalDate > after.Day
                || (f.Version.LocalDate == after.Day && (f.Version.StartsAt > after.Start
                    || (f.Version.StartsAt == after.Start && f.Contest.Id.CompareTo(after.Id) > 0))));
        }

        var rows = await RowsAsync(InOrder(fixtures).Take(query.Limit + 1), cancellationToken);
        var hasMore = rows.Count > query.Limit;
        var page = rows.Take(query.Limit).ToList();
        var next = hasMore ? new PublicFixtureCursor(page[^1].Version.LocalDate, page[^1].Version.StartsAt, page[^1].Contest.Id).Encode() : null;
        return new ListPublicFixturesResponse(null, await DescribeAsync(page, cancellationToken), new PublicPageInfo(next, hasMore));
    }

    private async Task<IQueryable<PublishedFixture>> PublishedAsync(string? variant, CancellationToken cancellationToken)
    {
        var archived = await competitions.ListArchivedIdsAsync(cancellationToken);
        var contests = context.Set<Contest>().AsNoTracking()
            .Where(c => c.Publication == FixturePublication.Published && !archived.Contains(c.CompetitionId));
        if (variant is not null)
        {
            contests = contests.Where(c => c.Variant == variant);
        }

        return
            from contest in contests
            join version in context.Set<ContestScheduleVersion>().AsNoTracking()
                on new { contest.Id, Version = contest.ScheduleVersion } equals new { Id = version.ContestId, Version = (int?)version.Version }
            select new PublishedFixture { Contest = contest, Version = version };
    }

    private static IQueryable<PublishedFixture> InOrder(IQueryable<PublishedFixture> fixtures) =>
        fixtures.OrderBy(f => f.Version.LocalDate).ThenBy(f => f.Version.StartsAt).ThenBy(f => f.Contest.Id);

    // One statement, so a move committed meanwhile can't show a fixture with another version's changes.
    private static async Task<List<Row>> RowsAsync(IQueryable<PublishedFixture> fixtures, CancellationToken cancellationToken) =>
        await fixtures.AsSingleQuery()
            .Select(f => new Row(f.Contest, f.Contest.Participants.ToList(), f.Version, f.Contest.ScheduleVersions.ToList(), f.Contest.StatusChanges.ToList()))
            .ToListAsync(cancellationToken);

    private async Task<IReadOnlyList<PublicFixtureResponse>> DescribeAsync(List<Row> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var editions = (await competitions.GetEditionsAsync([.. rows.Select(r => r.Contest.EditionId).Distinct()], cancellationToken))
            .ToDictionary(e => e.Id);
        var sides = rows.SelectMany(r => r.Participants, (r, side) => (side.TeamId, r.Version.LocalDate))
            .Where(s => s.TeamId is not null)
            .Select(s => new TeamOnDate(s.TeamId!.Value, s.LocalDate))
            .Distinct().ToList();
        var names = sides.Count == 0
            ? new Dictionary<TeamOnDate, TeamSummary>()
            : await teams.GetSummariesOnDatesAsync(sides, cancellationToken);
        var venueIds = rows.Select(r => r.Contest.VenueId).OfType<Guid>().Distinct().ToList();
        var places = venueIds.Count == 0
            ? []
            : (await venues.GetSummariesAsync(venueIds, cancellationToken)).ToDictionary(v => v.Id);
        return [.. rows.Select(ToResponse)];

        PublicFixtureResponse ToResponse(Row row)
        {
            var (contest, version) = (row.Contest, row.Version);
            var edition = editions[contest.EditionId];
            var competition = edition.Competition;
            return new PublicFixtureResponse(
                contest.Id,
                new PublicFixtureCompetitionResponse(competition.Id, competition.Name, competition.ShortName, competition.Slug, competition.Variant),
                new PublicFixtureEditionResponse(edition.Id, edition.Label, edition.Slug),
                contest.StageCode,
                contest.RoundCode,
                SideOf(row, ContestSide.Home),
                SideOf(row, ContestSide.Away),
                version.LocalDate,
                contest.StartsAt,
                version.TimeZone,
                contest.VenueId is { } id && places.TryGetValue(id, out var venue)
                    ? new PublicFixtureVenueResponse(venue.Id, venue.Name, venue.Status == VenueStatus.Archived ? null : venue.Slug, venue.City)
                    : null,
                contest.Status,
                version.Version > 1,
                PreviousStartOf(row),
                NoteOf(row));
        }

        PublicFixtureSideResponse SideOf(Row row, ContestSide side)
        {
            var participant = row.Participants.Single(p => p.Side == side);
            return new PublicFixtureSideResponse(
                participant.Kind,
                participant.TeamId is { } id && names.TryGetValue(new TeamOnDate(id, row.Version.LocalDate), out var team) ? TeamOf(team) : null,
                participant.SourcePairingCode);
        }
    }

    private PublicFixtureTeamResponse TeamOf(TeamSummary team) => new(
        team.Id,
        team.Name,
        team.ShortName,
        team.Status == TeamStatus.Archived ? null : team.Slug,
        team.BadgeAssetId is { } badge
            ? new PublicFixtureBadgeResponse(media.GetPublicPath(badge, MediaVariant.Thumbnail), media.GetPublicPath(badge, MediaVariant.Medium))
            : null);

    /// <summary>When it was to start: the last start of one that has none now, else the latest earlier one that differs.</summary>
    private static DateTimeOffset? PreviousStartOf(Row row) => row.Contest.StartsAt is not { } startsAt
        ? row.Version.StartsAt
        : row.Versions.Where(v => v.StartsAt != startsAt).MaxBy(v => v.Version)?.StartsAt;

    /// <summary>
    /// The public note of its latest change: a later change without a note clears it, since the older note no longer describes
    /// the fixture. Putting a postponed fixture back on writes a version and a status change at one instant, with the same note.
    /// </summary>
    private static string? NoteOf(Row row) => row.Versions.Select(v => (v.OccurredAt, v.Id, v.PublicNote))
        .Concat(row.StatusChanges.Select(s => (s.OccurredAt, s.Id, s.PublicNote)))
        .MaxBy(change => (change.OccurredAt, change.Id)).PublicNote;

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("The tenant's date needs a tenant.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenantAccess.GetTimeZoneAsync(tenantId, cancellationToken));
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).DateTime);
    }

    /// <summary>A published contest with its current schedule version.</summary>
    private sealed class PublishedFixture
    {
        public required Contest Contest { get; init; }

        public required ContestScheduleVersion Version { get; init; }
    }

    private sealed record Row(
        Contest Contest,
        IReadOnlyList<ContestParticipant> Participants,
        ContestScheduleVersion Version,
        IReadOnlyList<ContestScheduleVersion> Versions,
        IReadOnlyList<ContestStatusChange> StatusChanges);
}
