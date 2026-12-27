using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// What the public site and the team's door share (S10 D19, D21): the scope's tenant's published fixtures by day, start and
/// ID, with their teams as on that day, their venue and what their changes show. A fixture's day is its current schedule
/// version's, so a postponed one stays on the last day it had. Takes no lock.
/// </summary>
public sealed class PublishedFixtureReader(
    MatchOperationsDbContext context, ICompetitionDirectory competitions, ITeamDirectory teams, IVenueDirectory venues)
{
    /// <summary>Every published contest with its current schedule version.</summary>
    public IQueryable<PublishedFixture> Published() =>
        from contest in context.Set<Contest>().AsNoTracking().Where(c => c.Publication == FixturePublication.Published)
        join version in context.Set<ContestScheduleVersion>().AsNoTracking()
            on new { contest.Id, Version = contest.ScheduleVersion } equals new { Id = version.ContestId, Version = (int?)version.Version }
        select new PublishedFixture { Contest = contest, Version = version };

    /// <summary>A page of <paramref name="fixtures"/>, and the cursor of the next one (null on the last).</summary>
    public async Task<(IReadOnlyList<PublishedFixtureView> Items, string? NextCursor)> ReadPageAsync(
        IQueryable<PublishedFixture> fixtures, int limit, PublishedFixtureCursor? after, CancellationToken cancellationToken)
    {
        if (after is not null)
        {
            fixtures = fixtures.Where(f =>
                f.Version.LocalDate > after.Day
                || (f.Version.LocalDate == after.Day && (f.Version.StartsAt > after.Start
                    || (f.Version.StartsAt == after.Start && f.Contest.Id.CompareTo(after.Id) > 0))));
        }

        var rows = await RowsAsync(InOrder(fixtures).Take(limit + 1), cancellationToken);
        var page = rows.Take(limit).ToList();
        var next = rows.Count > limit
            ? new PublishedFixtureCursor(page[^1].Version.LocalDate, page[^1].Version.StartsAt, page[^1].Contest.Id).Encode()
            : null;
        return (await DescribeAsync(page, cancellationToken), next);
    }

    /// <summary>All of <paramref name="fixtures"/>, in order.</summary>
    public async Task<IReadOnlyList<PublishedFixtureView>> ReadAllAsync(IQueryable<PublishedFixture> fixtures, CancellationToken cancellationToken) =>
        await DescribeAsync(await RowsAsync(InOrder(fixtures), cancellationToken), cancellationToken);

    private static IQueryable<PublishedFixture> InOrder(IQueryable<PublishedFixture> fixtures) =>
        fixtures.OrderBy(f => f.Version.LocalDate).ThenBy(f => f.Version.StartsAt).ThenBy(f => f.Contest.Id);

    // One statement, so a move committed meanwhile can't show a fixture with another version's changes.
    private static async Task<List<Row>> RowsAsync(IQueryable<PublishedFixture> fixtures, CancellationToken cancellationToken) =>
        await fixtures.AsSingleQuery()
            .Select(f => new Row(f.Contest, f.Contest.Participants.ToList(), f.Version, f.Contest.ScheduleVersions.ToList(), f.Contest.StatusChanges.ToList()))
            .ToListAsync(cancellationToken);

    private async Task<IReadOnlyList<PublishedFixtureView>> DescribeAsync(List<Row> rows, CancellationToken cancellationToken)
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
        return
        [
            .. rows.Select(row => new PublishedFixtureView(
                row.Contest,
                row.Version,
                editions[row.Contest.EditionId],
                SideOf(row, ContestSide.Home),
                SideOf(row, ContestSide.Away),
                row.Contest.VenueId is { } venue ? places.GetValueOrDefault(venue) : null,
                PreviousStartOf(row),
                NoteOf(row))),
        ];

        PublishedSide SideOf(Row row, ContestSide side)
        {
            var participant = row.Participants.Single(p => p.Side == side);
            return new PublishedSide(
                participant.Kind,
                participant.TeamId is { } team ? names.GetValueOrDefault(new TeamOnDate(team, row.Version.LocalDate)) : null,
                participant.SourcePairingCode);
        }
    }

    private static DateTimeOffset? PreviousStartOf(Row row) => row.Contest.StartsAt is not { } startsAt
        ? row.Version.StartsAt
        : row.Versions.Where(v => v.StartsAt != startsAt).MaxBy(v => v.Version)?.StartsAt;

    // Putting a postponed fixture back on writes a version and a status change at one instant, with the same note.
    private static string? NoteOf(Row row) => row.Versions.Select(v => (v.OccurredAt, v.Id, v.PublicNote))
        .Concat(row.StatusChanges.Select(s => (s.OccurredAt, s.Id, s.PublicNote)))
        .MaxBy(change => (change.OccurredAt, change.Id)).PublicNote;

    private sealed record Row(
        Contest Contest,
        IReadOnlyList<ContestParticipant> Participants,
        ContestScheduleVersion Version,
        IReadOnlyList<ContestScheduleVersion> Versions,
        IReadOnlyList<ContestStatusChange> StatusChanges);
}

/// <summary>A published contest with its current schedule version.</summary>
public sealed class PublishedFixture
{
    public required Contest Contest { get; init; }

    public required ContestScheduleVersion Version { get; init; }
}

/// <summary>The filters both lists take.</summary>
internal static class PublishedFixtureFilters
{
    /// <summary>Those <paramref name="teamId"/> plays, on either side.</summary>
    public static IQueryable<PublishedFixture> OfTeam(this IQueryable<PublishedFixture> fixtures, Guid teamId) =>
        fixtures.Where(f => f.Contest.Participants.Any(p => p.TeamId == teamId));

    /// <summary>Those between two days, both included; null leaves that end open.</summary>
    public static IQueryable<PublishedFixture> Between(this IQueryable<PublishedFixture> fixtures, DateOnly? from, DateOnly? to)
    {
        if (from is { } first)
        {
            fixtures = fixtures.Where(f => f.Version.LocalDate >= first);
        }

        return to is { } last ? fixtures.Where(f => f.Version.LocalDate <= last) : fixtures;
    }
}

/// <summary>
/// A published fixture with what it names. <paramref name="PreviousStartsAt"/>: when it was to start, for one that has no
/// start now, else the latest earlier start that differs. <paramref name="PublicNote"/>: its latest change's, so a later
/// change without a note clears it, since the older note no longer describes the fixture.
/// </summary>
public sealed record PublishedFixtureView(
    Contest Contest,
    ContestScheduleVersion Version,
    EditionSummary Edition,
    PublishedSide Home,
    PublishedSide Away,
    VenueSummary? Venue,
    DateTimeOffset? PreviousStartsAt,
    string? PublicNote)
{
    /// <summary>Whether it was moved since it was published.</summary>
    public bool Rescheduled => Version.Version > 1;
}

/// <summary>A side: its team, named as on the fixture's day, or the pairing whose winner or loser takes the place.</summary>
public sealed record PublishedSide(ParticipantKind Kind, TeamSummary? Team, string? SourcePairingCode);

/// <summary>The opaque cursor of the published order: day, last start and ID of a page's last fixture, all public, base64url-encoded.</summary>
public sealed record PublishedFixtureCursor(DateOnly Day, DateTimeOffset Start, Guid Id)
{
    // A day number, the start's ticks, a UUID and two separators, base64url-encoded.
    private const int _maxLength = 88;

    public string Encode() => Base64Url.EncodeToString(Encoding.ASCII.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"{Day.DayNumber}.{Start.UtcTicks}.{Id:N}")));

    /// <summary>Decodes a cursor this list gave, encoded exactly as <see cref="Encode"/> does.</summary>
    public static bool TryDecode(string? text, out PublishedFixtureCursor cursor)
    {
        cursor = new PublishedFixtureCursor(DateOnly.MinValue, DateTimeOffset.MinValue, Guid.Empty);
        if (string.IsNullOrEmpty(text) || text.Length > _maxLength || !Base64Url.IsValid(text))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(text)).Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day > DateOnly.MaxValue.DayNumber
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(parts[2], "N", out var id))
        {
            return false;
        }

        cursor = new PublishedFixtureCursor(DateOnly.FromDayNumber(day), new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return cursor.Encode() == text;
    }
}
