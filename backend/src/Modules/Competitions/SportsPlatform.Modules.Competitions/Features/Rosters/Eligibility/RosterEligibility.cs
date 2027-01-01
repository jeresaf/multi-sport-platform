using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.Tenancy.Contracts.Settings;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;

/// <summary>
/// Evaluates roster entries (S09 D11) on the roster's day, worked out again each time (D10): the team's memberships from
/// Team Operations, the people's facts from Registry, the tenant's consent setting from Tenancy and the limits of the
/// edition's current rules. <see cref="EvaluateAsync"/> adds each evaluation to the context, for the caller's save;
/// <see cref="JudgeAsync"/> only answers them (S11 D3).
/// </summary>
public sealed class RosterEligibility(
    CompetitionsDbContext context,
    ITeamMembers members,
    IPeopleDirectory people,
    ITenantSettings settings,
    IRulesSnapshots snapshots,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Evaluates <paramref name="entries"/> (the active ones among them) of <paramref name="roster"/> and adds an
    /// evaluation for each; answers them by entry.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, EligibilityEvaluation>> EvaluateAsync(
        Edition edition, Roster roster, IEnumerable<RosterEntry> entries, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(entries);
        var evaluations = await JudgeAsync(
            edition, roster, [.. entries.Where(e => e.IsActive)], RosterChanges.DayOf(edition, today), cancellationToken);
        context.AddRange(evaluations.Values);
        return evaluations;
    }

    /// <summary>
    /// Evaluates every active entry of <paramref name="edition"/>'s rosters again, its dates changed: the roster's day and,
    /// without a reference date in the rules, the day ages are counted on moved with them. Not a removed entrant's, nor of an
    /// edition that has ended (as when a membership changes). Call under the rosters lock.
    /// </summary>
    public async Task EvaluateEditionAsync(Edition edition, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        if (edition.EndDate < today)
        {
            return;
        }

        var rosters = await context.Set<Roster>()
            .Include(r => r.Entries)
            .Where(r => r.EditionId == edition.Id
                && r.Entries.Any(e => e.Status == RosterEntryStatus.Active)
                && context.Set<Registration>().Any(g => g.Id == r.RegistrationId && g.Status == RegistrationStatus.Approved))
            .ToListAsync(cancellationToken);
        foreach (var roster in rosters)
        {
            await EvaluateAsync(edition, roster, roster.Entries, today, cancellationToken);
        }
    }

    /// <summary>
    /// Judges <paramref name="entries"/> of <paramref name="roster"/> on <paramref name="day"/> under the edition's current
    /// rules and answers an evaluation for each, by entry, without adding it to the context.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, EligibilityEvaluation>> JudgeAsync(
        Edition edition, Roster roster, IReadOnlyCollection<RosterEntry> entries, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return new Dictionary<Guid, EligibilityEvaluation>();
        }

        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Eligibility is evaluated under the request's tenant.");
        var eligibility = snapshots.Read(edition.RulesCanonicalJson).Values.Eligibility;
        var tenantConsent = await settings.GetMinorRegistrationConsentAsync(tenantId, cancellationToken);
        var rules = new EligibilityRules(
            eligibility.MembershipRequired,
            eligibility.MinAge,
            eligibility.MaxAge,
            EligibilityEvaluator.Stricter(Map(tenantConsent), Map(eligibility.MinorConsentRequired)));

        var standings = (await members.GetPlayersAsync(roster.TeamId, day, cancellationToken))
            .ToLookup(p => p.PersonId, p => p.Status);
        var facts = (await people.GetEligibilityFactsAsync(
                [.. entries.Select(e => e.PersonId).Distinct()], day, eligibility.AgeReferenceDate ?? edition.StartDate, cancellationToken))
            .ToDictionary(f => f.PersonId);

        var now = timeProvider.GetUtcNow();
        var evaluations = new Dictionary<Guid, EligibilityEvaluation>();
        foreach (var entry in entries)
        {
            // A person is never deleted (AR-18): one on a roster is always among Registry's facts.
            var person = facts.TryGetValue(entry.PersonId, out var found)
                ? found
                : throw new InvalidOperationException("A person on a roster exists in its tenant.");
            var outcome = EligibilityEvaluator.Evaluate(rules, new EligibilityFacts(
                StandingOf(standings[entry.PersonId]),
                person.AgeStatus == AgeStatus.Adult,
                person.AgeOnReferenceDate,
                person.ActiveConsentScopes.Contains(PersonConsentScope.DataProcessing)));
            evaluations[entry.Id] = new EligibilityEvaluation(
                entry.Id, outcome, rules.Consent, edition.CurrentRulesVersion, day, now);
        }

        return evaluations;
    }

    /// <summary>The latest evaluation of each of <paramref name="entryIds"/> that has one.</summary>
    public static async Task<Dictionary<Guid, EligibilityEvaluation>> LatestAsync(
        CompetitionsDbContext context, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entryIds);
        if (entryIds.Count == 0)
        {
            return [];
        }

        var ids = entryIds.Distinct().ToArray();
        return await context.Set<EligibilityEvaluation>().AsNoTracking()
            .Where(e => ids.Contains(e.RosterEntryId))
            .GroupBy(e => e.RosterEntryId)
            .Select(g => g.OrderByDescending(e => e.Sequence).First())
            .ToDictionaryAsync(e => e.RosterEntryId, cancellationToken);
    }

    /// <summary>
    /// Each of <paramref name="entryIds"/>' current eligibility on <paramref name="today"/> (the tenant's date): its latest
    /// evaluation and the override that still holds on it, if any (S09 D11, T4b2). <paramref name="unsaved"/> are
    /// evaluations not saved yet (a submit's) or never to be (a lineup's check, S11 D3), latest for their entries.
    /// </summary>
    public static async Task<Dictionary<Guid, EntryEligibility>> CurrentAsync(
        CompetitionsDbContext context,
        IReadOnlyCollection<Guid> entryIds,
        DateOnly today,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<Guid, EligibilityEvaluation>? unsaved = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entryIds);
        var latest = await LatestAsync(context, entryIds, cancellationToken);
        foreach (var (entryId, evaluation) in unsaved ?? new Dictionary<Guid, EligibilityEvaluation>())
        {
            latest[entryId] = evaluation;
        }

        if (latest.Count == 0)
        {
            return [];
        }

        var ids = latest.Keys.ToArray();
        var overrides = await context.Set<EligibilityOverride>().AsNoTracking()
            .Where(o => ids.Contains(o.RosterEntryId))
            .GroupBy(o => o.RosterEntryId)
            .Select(g => g.OrderByDescending(o => o.Sequence).First())
            .ToListAsync(cancellationToken);
        var unexpired = overrides.Where(o => o.ExpiresOn is not { } last || today <= last).ToList();
        var later = new List<EligibilityEvaluation>();
        if (unexpired.Count > 0)
        {
            var overridden = unexpired.Select(o => o.RosterEntryId).ToArray();
            var since = unexpired.Min(o => o.EvaluationSequence);
            later = await context.Set<EligibilityEvaluation>().AsNoTracking()
                .Where(e => overridden.Contains(e.RosterEntryId) && e.Sequence > since)
                .ToListAsync(cancellationToken);
        }

        var live = unexpired
            .Where(o => EligibilityOverrides.IsLive(
                o,
                [
                    .. later.Where(e => e.RosterEntryId == o.RosterEntryId && e.Sequence > o.EvaluationSequence),
                    .. unsaved is not null && unsaved.TryGetValue(o.RosterEntryId, out var fresh) ? [fresh] : Array.Empty<EligibilityEvaluation>(),
                ],
                today))
            .ToDictionary(o => o.RosterEntryId);
        return latest.ToDictionary(
            pair => pair.Key,
            pair => new EntryEligibility(pair.Value, live.TryGetValue(pair.Key, out var holding) ? holding : null));
    }

    // Any active membership in the team counts, a loan too; else a suspended one; else none (D11).
    private static MembershipStanding StandingOf(IEnumerable<MembershipStatus> statuses)
    {
        var all = statuses.ToList();
        return all.Contains(MembershipStatus.Active) ? MembershipStanding.Active
            : all.Contains(MembershipStatus.Suspended) ? MembershipStanding.Suspended
            : MembershipStanding.Missing;
    }

    private static ConsentRequirement Map(MinorRegistrationConsent consent) => consent switch
    {
        MinorRegistrationConsent.Required => ConsentRequirement.Required,
        MinorRegistrationConsent.Recommended => ConsentRequirement.Recommended,
        MinorRegistrationConsent.Off => ConsentRequirement.Off,
        _ => throw new ArgumentOutOfRangeException(nameof(consent)),
    };

    private static ConsentRequirement? Map(MinorConsentRequirement consent) => consent switch
    {
        MinorConsentRequirement.TenantDefault => null,
        MinorConsentRequirement.Required => ConsentRequirement.Required,
        MinorConsentRequirement.Recommended => ConsentRequirement.Recommended,
        MinorConsentRequirement.Off => ConsentRequirement.Off,
        _ => throw new ArgumentOutOfRangeException(nameof(consent)),
    };
}

/// <summary>An entry's current eligibility: its latest evaluation and the override holding on it, if any.</summary>
public sealed record EntryEligibility(EligibilityEvaluation Evaluation, EligibilityOverride? Override)
{
    /// <summary>An <c>INELIGIBLE</c> evaluation no override holds on: it stops a submit (S09 D11).</summary>
    public bool StopsSubmit => Override is null && Evaluation.Result == EligibilityResult.Ineligible;
}
