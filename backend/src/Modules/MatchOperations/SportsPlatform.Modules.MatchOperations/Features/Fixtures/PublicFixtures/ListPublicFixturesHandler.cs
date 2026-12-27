using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Platform.Contracts.Media;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;

/// <summary>
/// The published fixtures of the request's public tenant (query filter and RLS), without those of archived competitions,
/// which the query leaves out so that pages and nearest days stay right (S10 D21).
/// </summary>
public sealed class ListPublicFixturesHandler(
    PublishedFixtureReader reader,
    ICompetitionDirectory competitions,
    ITeamDirectory teams,
    IMediaAssets media,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<ListPublicFixturesResponse> HandleAsync(PublicFixturesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var archived = await competitions.ListArchivedIdsAsync(cancellationToken);
        var fixtures = reader.Published().Where(f => !archived.Contains(f.Contest.CompetitionId));
        if (query.Variant is { } variant)
        {
            fixtures = fixtures.Where(f => f.Contest.Variant == variant);
        }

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
        var items = await reader.ReadAllAsync(fixtures.Where(f => f.Version.LocalDate == date), cancellationToken);
        return new ListPublicFixturesResponse(
            new PublicFixtureDayResponse(date, previous, next), [.. items.Select(ToResponse)], new PublicPageInfo(null, HasMore: false));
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

            fixtures = fixtures.OfTeam(team);
        }

        var (items, next) = await reader.ReadPageAsync(fixtures.Between(query.From, query.To), query.Limit, query.After, cancellationToken);
        return new ListPublicFixturesResponse(null, [.. items.Select(ToResponse)], new PublicPageInfo(next, next is not null));
    }

    private PublicFixtureResponse ToResponse(PublishedFixtureView fixture)
    {
        var (contest, edition, competition) = (fixture.Contest, fixture.Edition, fixture.Edition.Competition);
        return new PublicFixtureResponse(
            contest.Id,
            new PublicFixtureCompetitionResponse(competition.Id, competition.Name, competition.ShortName, competition.Slug, competition.Variant),
            new PublicFixtureEditionResponse(edition.Id, edition.Label, edition.Slug),
            contest.StageCode,
            contest.RoundCode,
            SideOf(fixture.Home),
            SideOf(fixture.Away),
            fixture.Version.LocalDate,
            contest.StartsAt,
            fixture.Version.TimeZone,
            fixture.Venue is { } venue
                ? new PublicFixtureVenueResponse(venue.Id, venue.Name, venue.Status == VenueStatus.Archived ? null : venue.Slug, venue.City)
                : null,
            contest.Status,
            fixture.Rescheduled,
            fixture.PreviousStartsAt,
            fixture.PublicNote);
    }

    private PublicFixtureSideResponse SideOf(PublishedSide side) =>
        new(side.Kind, side.Team is { } team ? TeamOf(team) : null, side.SourcePairingCode);

    private PublicFixtureTeamResponse TeamOf(TeamSummary team) => new(
        team.Id,
        team.Name,
        team.ShortName,
        team.Status == TeamStatus.Archived ? null : team.Slug,
        team.BadgeAssetId is { } badge
            ? new PublicFixtureBadgeResponse(media.GetPublicPath(badge, MediaVariant.Thumbnail), media.GetPublicPath(badge, MediaVariant.Medium))
            : null);

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("The tenant's date needs a tenant.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenantAccess.GetTimeZoneAsync(tenantId, cancellationToken));
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).DateTime);
    }
}
