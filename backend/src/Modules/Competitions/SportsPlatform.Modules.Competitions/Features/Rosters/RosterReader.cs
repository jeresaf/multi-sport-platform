using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// Reads rosters as the admin sees them (S09 D10, D18), through either door: the edition's list, one roster with its
/// entries, and its candidates. Teams are named on the edition's start, people as Registry names them now. Takes no lock.
/// </summary>
public sealed class RosterReader(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    IPeopleDirectory people,
    ITeamMembers members,
    IRulesSnapshots snapshots,
    TenantToday tenantToday)
{
    /// <summary>The roster at <paramref name="location"/>, with its entries and history.</summary>
    public async Task<RosterResponse> ReadAsync(RosterLocation location, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        var edition = await context.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == location.EditionId, cancellationToken);
        var found = await context.Set<Roster>().AsNoTracking()
            .Include(r => r.Entries)
            .Include(r => r.StatusHistory)
            .Where(r => r.Id == location.RosterId && r.EditionId == location.EditionId)
            .Select(r => new { Roster = r, Version = EF.Property<uint>(r, AuditColumns.Version) })
            .SingleAsync(cancellationToken);
        var roster = found.Roster;
        var registrationStatus = await RegistrationStatusesAsync([roster.RegistrationId], cancellationToken);
        var team = (await NameTeamsAsync([roster.TeamId], edition, cancellationToken))[roster.TeamId];
        var named = (await people.GetSummariesAsync([.. roster.Entries.Select(e => e.PersonId).Distinct()], cancellationToken))
            .ToDictionary(person => person.Id);
        var evaluations = await RosterEligibility.CurrentAsync(
            context, [.. roster.Entries.Select(e => e.Id)], await tenantToday.GetAsync(cancellationToken), cancellationToken);

        var entries = roster.Entries.Where(e => e.IsActive)
            .OrderBy(e => e.ShirtNumber is null ? 1 : 0)
            .ThenBy(e => e.ShirtNumber is null ? 0 : ShirtNumberValue(e.ShirtNumber))
            .ThenBy(e => e.ShirtNumber, StringComparer.Ordinal)
            .ThenBy(e => e.AddedOn).ThenBy(e => e.Id);
        var removed = roster.Entries.Where(e => !e.IsActive).OrderBy(e => e.RemovedOn).ThenBy(e => e.Id);
        return new RosterResponse(
            roster.Id,
            roster.EditionId,
            roster.RegistrationId,
            team,
            roster.Status,
            registrationStatus[roster.RegistrationId],
            roster.CheckedRulesVersion,
            RosterLimitsResponse.From(snapshots.Read(edition.RulesCanonicalJson).Values.Roster),
            [.. entries.Select(e => ToResponse(e, named, evaluations))],
            [.. removed.Select(e => ToResponse(e, named, evaluations))],
            [.. RosterStatusChange.InOrder(roster.StatusHistory)
                .Select(c => new RosterStatusChangeResponse(c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))],
            found.Version);
    }

    /// <summary>The rosters of <paramref name="competitionId"/>'s edition, by team name; null when the edition isn't found.</summary>
    public async Task<RosterListResponse?> ListAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await context.Set<Edition>().AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == editionId && e.CompetitionId == competitionId, cancellationToken);
        if (edition is null)
        {
            return null;
        }

        var found = await context.Set<Roster>().AsNoTracking()
            .Where(r => r.EditionId == editionId)
            .Select(r => new
            {
                r.Id,
                r.RegistrationId,
                r.TeamId,
                r.Status,
                ActiveEntries = r.Entries.Count(e => e.Status == RosterEntryStatus.Active),
                Version = EF.Property<uint>(r, AuditColumns.Version),
            })
            .ToListAsync(cancellationToken);
        if (found.Count == 0)
        {
            return new RosterListResponse([]);
        }

        var registrationStatuses = await RegistrationStatusesAsync([.. found.Select(r => r.RegistrationId)], cancellationToken);
        var named = await NameTeamsAsync([.. found.Select(r => r.TeamId).Distinct()], edition, cancellationToken);
        var counts = await EligibilityCountsAsync(editionId, cancellationToken);
        return new RosterListResponse([
            .. found
                .Select(r => new RosterSummaryResponse(
                    r.Id, r.RegistrationId, named[r.TeamId], r.Status, registrationStatuses[r.RegistrationId], r.ActiveEntries,
                    counts.TryGetValue(r.Id, out var count) ? count : new RosterEligibilityCountsResponse(0, 0, 0, 0, 0), r.Version))
                .OrderBy(r => r.Team.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Id),
        ]);
    }

    /// <summary>
    /// The roster's candidates (D10): the team's players on the roster's day, in Team Operations' order (by shirt number),
    /// each with their active entry on this roster, if any.
    /// </summary>
    public async Task<RosterCandidateListResponse> CandidatesAsync(RosterLocation location, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        var edition = await context.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == location.EditionId, cancellationToken);
        var roster = await context.Set<Roster>().AsNoTracking()
            .Where(r => r.Id == location.RosterId)
            .Select(r => new { r.TeamId, Entries = r.Entries.Where(e => e.Status == RosterEntryStatus.Active).Select(e => new { e.Id, e.PersonId }).ToList() })
            .SingleAsync(cancellationToken);
        var day = RosterChanges.DayOf(edition, await tenantToday.GetAsync(cancellationToken));
        var players = await members.GetPlayersAsync(roster.TeamId, day, cancellationToken);
        var named = (await people.GetSummariesAsync([.. players.Select(p => p.PersonId).Distinct()], cancellationToken))
            .ToDictionary(person => person.Id);
        var entries = roster.Entries.ToDictionary(e => e.PersonId, e => e.Id);
        return new RosterCandidateListResponse(day, [
            .. players.Select(p => new RosterCandidateResponse(
                PersonOf(p.PersonId, named), p.MembershipId, p.ShirtNumber, p.Position, p.IsLoan,
                entries.TryGetValue(p.PersonId, out var entryId) ? entryId : null)),
        ]);
    }

    /// <summary>The teams named on the edition's start, as the registrations' reads name them.</summary>
    public async Task<Dictionary<Guid, RegistrationTeamResponse>> NameTeamsAsync(
        IReadOnlyCollection<Guid> teamIds, Edition edition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return (await teams.GetSummariesAsync(teamIds, edition.StartDate, cancellationToken))
            .ToDictionary(team => team.Id, team => new RegistrationTeamResponse(team.Id, team.Name, team.ShortName, team.Code, team.Status));
    }

    /// <summary>Each roster of the edition with active entries: those entries counted by their current eligibility.</summary>
    private async Task<Dictionary<Guid, RosterEligibilityCountsResponse>> EligibilityCountsAsync(
        Guid editionId, CancellationToken cancellationToken)
    {
        var entries = await context.Set<Roster>().AsNoTracking()
            .Where(r => r.EditionId == editionId)
            .SelectMany(r => r.Entries.Where(e => e.Status == RosterEntryStatus.Active).Select(e => new { e.Id, e.RosterId }))
            .ToListAsync(cancellationToken);
        var current = await RosterEligibility.CurrentAsync(
            context, [.. entries.Select(e => e.Id)], await tenantToday.GetAsync(cancellationToken), cancellationToken);
        return entries
            .GroupBy(e => e.RosterId)
            .ToDictionary(g => g.Key, g =>
            {
                var shown = g.Select(e => current.TryGetValue(e.Id, out var found) ? RosterEntryEligibilityResponse.From(found).Result : (EntryEligibilityStatus?)null)
                    .ToList();
                return new RosterEligibilityCountsResponse(
                    shown.Count(r => r == EntryEligibilityStatus.Eligible),
                    shown.Count(r => r == EntryEligibilityStatus.Conditional),
                    shown.Count(r => r == EntryEligibilityStatus.Ineligible),
                    shown.Count(r => r == EntryEligibilityStatus.Overridden),
                    shown.Count(r => r is null));
            });
    }

    private async Task<Dictionary<Guid, RegistrationStatus>> RegistrationStatusesAsync(
        IReadOnlyCollection<Guid> registrationIds, CancellationToken cancellationToken) =>
        await context.Set<Registration>().AsNoTracking()
            .Where(r => registrationIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Status, cancellationToken);

    private static RosterEntryResponse ToResponse(
        RosterEntry entry, Dictionary<Guid, PersonSummary> named, Dictionary<Guid, EntryEligibility> evaluations) =>
        new(entry.Id, PersonOf(entry.PersonId, named), entry.MembershipId, entry.ShirtNumber, entry.Position, entry.Status, entry.AddedOn,
            entry.RemovedOn, entry.RemovalReason,
            evaluations.TryGetValue(entry.Id, out var evaluation) ? RosterEntryEligibilityResponse.From(evaluation) : null);

    // A person is never deleted (AR-18), so one on a roster or among a team's players is always named.
    private static RosterPersonResponse PersonOf(Guid personId, Dictionary<Guid, PersonSummary> named) =>
        named.TryGetValue(personId, out var person)
            ? new RosterPersonResponse(person.Id, person.DisplayName)
            : throw new InvalidOperationException("A person on a roster exists in its tenant.");

    private static int ShirtNumberValue(string number) =>
        int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : int.MaxValue;
}
