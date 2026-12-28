using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleRounds;

/// <summary>
/// What the bulk plan did: the drafts it dated, the ones it left because they had a date, and, with <c>venue: HOME</c>, the
/// dated ones that got no venue (a slot at home, or a home team without an open home venue), in playing order.
/// </summary>
public sealed record ScheduleRoundsResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Scheduled,
    [property: PersonalData(PersonalDataClass.Internal)] int AlreadyDated,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<Guid> WithoutHomeVenue);

/// <summary>
/// <c>fixture.schedule</c> for the drafts of many rounds (S10 D8), all or nothing, under
/// <c>operations.fixtures:&lt;tenantId&gt;</c>: the drafts of the published draw in the rounds asked for, planned by
/// <see cref="RoundSchedulePlan"/>. Kick-offs the edition's other fixtures have at a venue that day are skipped; another
/// edition's aren't looked at (they show as conflicts).
/// </summary>
public sealed class ScheduleRoundsHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    ITeamDirectory teams,
    IVenueDirectory venues,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    AuditScope audit)
{
    public async Task<(ScheduleRoundsResponse? Response, FieldRefusal? Refusal)> HandleAsync(
        Guid competitionId, Guid editionId, ScheduleRoundsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Fixtures are scheduled under the request's tenant.");
        if (request is not
            {
                StageId: { } stageId, FromRound: { } fromRound, ToRound: { } toRound, FirstDate: { } firstDate,
                IntervalDays: { } intervalDays, Venue: { } venueRule,
            }
            || ScheduleRoundsRequest.ParseKickOffs(request.KickOffs) is not { } kickOffs)
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.EditionEntityType, editionId, metadata: request);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var found = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (found.IsFailure)
        {
            return Refuse(new(found.Error));
        }

        var edition = found.Value;
        if (edition.Structure is not { } structure)
        {
            return Refuse(new(MatchOperationsErrors.FixtureStructureNotPublished));
        }

        if (MissingRound(structure, stageId, fromRound, toRound) is { } field)
        {
            return Refuse(new(MatchOperationsErrors.FixtureRoundNotFound, field));
        }

        // ContestSchedule takes no day in the years 1 and 9999; here the refusal can name the date.
        if (firstDate.Year == 1
            || ((long)toRound - fromRound) * intervalDays >= new DateOnly(9999, 1, 1).DayNumber - firstDate.DayNumber)
        {
            return Refuse(new(MatchOperationsErrors.FixtureTimeInvalid, "firstDate"));
        }

        var contests = await context.Set<Contest>().Include(c => c.Participants)
            .Where(c => c.EditionId == editionId)
            .ToListAsync(cancellationToken);
        var drafts = contests
            .Where(c => c.DrawId == structure.DrawId && c.StageId == stageId && c.RoundNumber >= fromRound && c.RoundNumber <= toRound
                && c.Publication == FixturePublication.Draft)
            .ToList();
        var chosen = drafts.Where(c => request.Overwrite == true || c.StartsAt is null).ToList();

        var places = await PlacesAsync(chosen, venueRule, request.VenueId, cancellationToken);
        if (venueRule == VenueRule.Venue)
        {
            var refusal = FixtureChanges.CheckVenue(places.Venues.GetValueOrDefault(request.VenueId!.Value));
            if (refusal is not null)
            {
                return Refuse(refusal);
            }
        }

        var plan = RoundSchedulePlan.Of(
            chosen.Select(c => new ContestToPlan(c.Id, c.RoundNumber, c.Sequence, places.VenueOf[c.Id])),
            fromRound,
            firstDate,
            intervalDays,
            kickOffs,
            TakenKickOffs(contests.Except(chosen)));
        var tenantZone = await tenantAccess.GetTimeZoneAsync(tenantId, cancellationToken);
        var duration = FixtureEditions.DurationOf(edition);
        var schedules = new Dictionary<Guid, (ContestSchedule Schedule, Guid? VenueId)>();
        foreach (var planned in plan)
        {
            var timeZone = planned.VenueId is { } venueId ? places.Venues[venueId].TimeZone : tenantZone;
            if (ContestSchedule.At(planned.Date, planned.Time, timeZone, duration) is not { } schedule)
            {
                return Refuse(new(
                    MatchOperationsErrors.FixtureTimeInvalid,
                    "kickOffs",
                    string.Create(CultureInfo.InvariantCulture, $"{planned.Time:HH:mm} doesn't exist on {planned.Date:yyyy-MM-dd} in {timeZone}.")));
            }

            schedules[planned.ContestId] = (schedule, planned.VenueId);
        }

        // Nothing can refuse any more, so no draft changes unless all do.
        foreach (var contest in chosen)
        {
            contest.ScheduleDraft(schedules[contest.Id].Schedule, schedules[contest.Id].VenueId);
        }

        var response = new ScheduleRoundsResponse(
            plan.Count,
            drafts.Count - chosen.Count,
            venueRule == VenueRule.Home ? [.. plan.Where(p => p.VenueId is null).Select(p => p.ContestId)] : []);
        audit.Describe(metadata: new
        {
            request,
            scheduled = response.Scheduled,
            alreadyDated = response.AlreadyDated,
            withoutHomeVenue = response.WithoutHomeVenue.Count,
        });
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Refuse(new(saved.Error));
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (response, null);
    }

    private static (ScheduleRoundsResponse? Response, FieldRefusal? Refusal) Refuse(FieldRefusal refusal) => (null, refusal);

    /// <summary>The field that names a stage or round the structure doesn't have, or null.</summary>
    private static string? MissingRound(PublishedStructureView structure, Guid stageId, int fromRound, int toRound)
    {
        var rounds = structure.Stages.SingleOrDefault(stage => stage.StageId == stageId)?.Rounds;
        return rounds is null ? "stageId"
            : rounds.All(round => round.Number != fromRound) ? "fromRound"
            : rounds.All(round => round.Number != toRound) ? "toRound"
            : null;
    }

    /// <summary>The kick-offs of the edition's fixtures this plan leaves as they are; one that is off or abandoned holds none.</summary>
    private static HashSet<TakenKickOff> TakenKickOffs(IEnumerable<Contest> others)
    {
        var taken = new HashSet<TakenKickOff>();
        foreach (var contest in others)
        {
            if (contest is
                {
                    Status: not (ContestStatus.Postponed or ContestStatus.Cancelled or ContestStatus.Abandoned),
                    VenueId: { } venue, StartsAt: { } startsAt, LocalDate: { } date, TimeZone: { } timeZone,
                })
            {
                taken.Add(new(venue, date, ContestSchedule.LocalTimeOf(startsAt, timeZone)));
            }
        }

        return taken;
    }

    /// <summary>The venue of each contest by the rule, and those venues.</summary>
    private async Task<(IReadOnlyDictionary<Guid, Guid?> VenueOf, IReadOnlyDictionary<Guid, VenueSummary> Venues)> PlacesAsync(
        IReadOnlyList<Contest> contests, VenueRule rule, Guid? venueId, CancellationToken cancellationToken)
    {
        var venueOf = contests.ToDictionary(c => c.Id, c => rule == VenueRule.Venue ? venueId : c.VenueId);
        if (rule == VenueRule.Home)
        {
            var homeTeams = contests.ToDictionary(c => c.Id, c => c.Participants.Single(p => p.Side == ContestSide.Home).TeamId);
            var homeVenues = (await teams.GetSummariesAsync([.. homeTeams.Values.OfType<Guid>().Distinct()], onDate: null, cancellationToken))
                .ToDictionary(team => team.Id, team => team.HomeVenueId);
            venueOf = homeTeams.ToDictionary(
                pair => pair.Key, pair => pair.Value is { } team ? homeVenues.GetValueOrDefault(team) : null);
        }

        var ids = venueOf.Values.Append(venueId).OfType<Guid>().Distinct().ToList();
        var found = (await venues.GetSummariesAsync(ids, cancellationToken)).ToDictionary(venue => venue.Id);
        if (rule == VenueRule.Home)
        {
            // A home venue that has closed is none.
            venueOf = venueOf.ToDictionary(
                pair => pair.Key, pair => pair.Value is { } id && FixtureChanges.CheckVenue(found.GetValueOrDefault(id)) is null ? pair.Value : null);
        }

        return (venueOf, found);
    }
}
