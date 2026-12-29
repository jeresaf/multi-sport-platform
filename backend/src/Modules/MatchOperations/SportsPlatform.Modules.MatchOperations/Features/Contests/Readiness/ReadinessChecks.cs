using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;

/// <summary>
/// A side before the start: whether its team is known and still an entrant, its lineup's status (null without one), and what is
/// wrong with an approved one.
/// </summary>
public sealed record ReadinessSide(
    ContestSide Side, bool Decided, bool Entrant, LineupStatus? Lineup, IReadOnlyList<LineupProblem> LineupProblems);

/// <summary>
/// What a contest's checks look at: the rules it would start under, its officials in each role, its venue's status (null without
/// one) and the overrides of its current schedule.
/// </summary>
public sealed record ReadinessFacts(
    EditionState Edition,
    RulesetOperations Rules,
    IReadOnlyList<ReadinessSide> Sides,
    IReadOnlyDictionary<string, int> Officials,
    VenueStatus? Venue,
    IReadOnlyDictionary<ContestCheck, ContestReadinessOverride> Overrides);

/// <summary>Whether a contest is ready to start (S11 D10): every check with everything it misses. Reads nothing itself.</summary>
public static class ReadinessChecks
{
    public static IReadOnlyList<ContestCheckResponse> Judge(ReadinessFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return
        [
            Of(ContestCheck.ParticipantsConfirmed, facts.Sides.Where(s => !s.Decided || !s.Entrant).Select(s => new ReadinessProblem(
                s.Decided ? ReadinessProblemCode.EntrantRemoved : ReadinessProblemCode.SideUndecided, s.Side))),
            Of(ContestCheck.EditionInProgress, facts.Edition == EditionState.InProgress
                ? []
                : [new ReadinessProblem(ReadinessProblemCode.EditionNotInProgress)]),
            .. Enum.GetValues<ReadinessCheck>().Where(facts.Rules.Readiness.Contains).Select(check => check switch
            {
                ReadinessCheck.LineupsApproved => Of(ContestCheck.LineupsApproved, facts.Sides.Select(LineupProblem).OfType<ReadinessProblem>()),
                ReadinessCheck.OfficialsMinimum => Of(ContestCheck.OfficialsMinimum, facts.Rules.OfficialsMinimum
                    .Select(m => (Role: m.Key, Count: facts.Officials.GetValueOrDefault(m.Key), Min: m.Value))
                    .Where(m => m.Count < m.Min)
                    .OrderBy(m => m.Role, StringComparer.Ordinal)
                    .Select(m => new ReadinessProblem(ReadinessProblemCode.OfficialsTooFew, Role: m.Role, Count: m.Count, Min: m.Min))),
                ReadinessCheck.VenueSet => Of(ContestCheck.VenueSet, facts.Venue switch
                {
                    null => [new ReadinessProblem(ReadinessProblemCode.VenueMissing)],
                    VenueStatus.Closed or VenueStatus.Archived => [new ReadinessProblem(ReadinessProblemCode.VenueClosed)],
                    _ => [],
                }),
                _ => throw new InvalidOperationException($"No check is built for {check}."),
            }),
        ];

        ContestCheckResponse Of(ContestCheck check, IEnumerable<ReadinessProblem> found)
        {
            var problems = found.ToList();
            var given = facts.Overrides.GetValueOrDefault(check);
            return new ContestCheckResponse(
                check,
                problems.Count == 0 ? ContestCheckStatus.Passed : given is null ? ContestCheckStatus.Failed : ContestCheckStatus.Overridden,
                ContestReadinessOverride.CanOverride(check),
                problems,
                given is null ? null : new ReadinessOverrideResponse(given.Reason, given.ActorKind, given.ActorId, given.OccurredAt));
        }
    }

    private static ReadinessProblem? LineupProblem(ReadinessSide side) => side switch
    {
        { Lineup: null } => new(ReadinessProblemCode.LineupMissing, side.Side),
        { Lineup: not LineupStatus.Approved } => new(ReadinessProblemCode.LineupNotApproved, side.Side),
        { LineupProblems.Count: > 0 } => new(ReadinessProblemCode.LineupInvalid, side.Side, LineupProblems: side.LineupProblems),
        _ => null,
    };
}
