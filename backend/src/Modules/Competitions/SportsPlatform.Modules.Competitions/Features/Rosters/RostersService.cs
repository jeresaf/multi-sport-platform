using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// <see cref="IRosters"/> (S09 D17, T4c): a team's roster in an edition with the entries active on a day, each with its
/// eligibility as on that day (an override past its last day no longer counts), and the eligibility of some of them judged
/// afresh for a day (S11 D3). Takes no lock and stores nothing.
/// </summary>
internal sealed class RostersService(CompetitionsDbContext context, RosterEligibility eligibility) : IRosters
{
    public async Task<RosterView?> GetRosterAsync(Guid editionId, Guid teamId, DateOnly onDate, CancellationToken cancellationToken)
    {
        var roster = await FindAsync(editionId, teamId, cancellationToken);
        if (roster is null)
        {
            return null;
        }

        var active = roster.Entries
            .Where(e => IsActiveOn(e, onDate))
            .OrderBy(e => e.ShirtNumber is null ? 1 : 0)
            .ThenBy(e => e.ShirtNumber is { } number && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value
                : int.MaxValue)
            .ThenBy(e => e.ShirtNumber, StringComparer.Ordinal)
            .ThenBy(e => e.AddedOn).ThenBy(e => e.Id)
            .ToList();
        var current = await RosterEligibility.CurrentAsync(context, [.. active.Select(e => e.Id)], onDate, cancellationToken);
        return new RosterView(
            roster.Id,
            roster.EditionId,
            roster.TeamId,
            roster.RegistrationId,
            StateOf(roster.Status),
            [.. active.Select(e => new RosterMemberView(
                e.Id, e.PersonId, e.ShirtNumber, e.Position,
                current.TryGetValue(e.Id, out var found) ? EligibilityOf(found) : RosterEligibilityState.NotEvaluated))]);
    }

    public async Task<IReadOnlyList<RosterEligibilityCheck>?> CheckEligibilityAsync(
        Guid editionId, Guid teamId, IReadOnlyCollection<Guid> personIds, DateOnly onDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        var roster = await FindAsync(editionId, teamId, cancellationToken);
        if (roster is null)
        {
            return null;
        }

        var asked = personIds.ToHashSet();
        var entries = roster.Entries.Where(e => asked.Contains(e.PersonId) && IsActiveOn(e, onDate)).ToList();
        if (entries.Count == 0)
        {
            return [];
        }

        var edition = await context.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == editionId, cancellationToken);
        var judged = await eligibility.JudgeAsync(edition, roster, entries, onDate, cancellationToken);
        var current = await RosterEligibility.CurrentAsync(
            context, [.. entries.Select(e => e.Id)], onDate, cancellationToken, unsaved: judged);
        return [.. entries.Select(e => new RosterEligibilityCheck(e.Id, e.PersonId, EligibilityOf(current[e.Id])))];
    }

    /// <summary>
    /// The team's roster in the edition. A team that withdrew and entered again has one per registration: the one whose
    /// registration holds the place (<see cref="RegistrationTransitions.HoldsPlace"/>, one at most), else the newest.
    /// </summary>
    private Task<Roster?> FindAsync(Guid editionId, Guid teamId, CancellationToken cancellationToken) =>
        context.Set<Roster>().AsNoTracking()
            .Include(r => r.Entries)
            .Where(r => r.EditionId == editionId && r.TeamId == teamId)
            .OrderByDescending(r => context.Set<Registration>().Any(g => g.Id == r.RegistrationId
                && g.Status != RegistrationStatus.Withdrawn && g.Status != RegistrationStatus.Rejected))
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static bool IsActiveOn(RosterEntry entry, DateOnly day) =>
        entry.AddedOn <= day && (entry.RemovedOn is not { } removed || removed > day);

    private static RosterEligibilityState EligibilityOf(EntryEligibility current) =>
        current.Override is not null ? RosterEligibilityState.Overridden : current.Evaluation.Result switch
        {
            EligibilityResult.Eligible => RosterEligibilityState.Eligible,
            EligibilityResult.Conditional => RosterEligibilityState.Conditional,
            EligibilityResult.Ineligible => RosterEligibilityState.Ineligible,
            _ => throw new ArgumentOutOfRangeException(nameof(current), current.Evaluation.Result, null),
        };

    private static RosterState StateOf(RosterStatus status) => status switch
    {
        RosterStatus.Draft => RosterState.Draft,
        RosterStatus.Submitted => RosterState.Submitted,
        RosterStatus.Approved => RosterState.Approved,
        RosterStatus.Locked => RosterState.Locked,
        RosterStatus.Reopened => RosterState.Reopened,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
