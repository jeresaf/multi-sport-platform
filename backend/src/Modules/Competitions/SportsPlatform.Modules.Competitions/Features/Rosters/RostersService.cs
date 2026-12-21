using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// <see cref="IRosters"/> (S09 D17, T4c): a team's roster in an edition with the entries active on a day, each with its
/// eligibility as on that day (an override past its last day no longer counts). Takes no lock.
/// </summary>
internal sealed class RostersService(CompetitionsDbContext context) : IRosters
{
    public async Task<RosterView?> GetRosterAsync(Guid editionId, Guid teamId, DateOnly onDate, CancellationToken cancellationToken)
    {
        var roster = await context.Set<Roster>().AsNoTracking()
            .Include(r => r.Entries)
            .SingleOrDefaultAsync(r => r.EditionId == editionId && r.TeamId == teamId, cancellationToken);
        if (roster is null)
        {
            return null;
        }

        var active = roster.Entries
            .Where(e => e.AddedOn <= onDate && (e.RemovedOn is not { } removed || removed > onDate))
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
