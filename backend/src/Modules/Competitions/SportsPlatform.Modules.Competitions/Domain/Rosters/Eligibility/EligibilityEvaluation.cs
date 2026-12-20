using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

/// <summary>
/// One evaluation of a roster entry (<c>competition.eligibility_evaluations</c>, append-only, tenant-owned, S09 D11): the
/// result, its reasons as codes, the consent rule applied, the rules version and the roster's day it was evaluated on.
/// The latest (highest <see cref="Sequence"/>) is the entry's current eligibility. Nothing about the person is kept but
/// the outcome (ADR-0015).
/// </summary>
public sealed class EligibilityEvaluation : Entity, ITenantOwned
{
    private readonly List<EligibilityReason> _reasons = [];

    public EligibilityEvaluation(
        Guid rosterEntryId,
        EligibilityOutcome outcome,
        ConsentRequirement consentRequirement,
        int? rulesVersion,
        DateOnly evaluatedOn,
        DateTimeOffset evaluatedAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (rosterEntryId == Guid.Empty)
        {
            throw new ArgumentException("An evaluation belongs to a roster entry.", nameof(rosterEntryId));
        }

        if ((outcome.Result == EligibilityResult.Eligible) != (outcome.Reasons.Count == 0))
        {
            throw new ArgumentException("An entry is eligible exactly when no check gives a reason.", nameof(outcome));
        }

        RosterEntryId = rosterEntryId;
        Result = outcome.Result;
        _reasons.AddRange(outcome.Reasons);
        ConsentRequirement = consentRequirement;
        RulesVersion = rulesVersion;
        EvaluatedOn = evaluatedOn;
        EvaluatedAt = evaluatedAt;
    }

    private EligibilityEvaluation()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>
    /// Set by the database (an identity column): the order evaluations were written in, which version 7 IDs made in one
    /// millisecond don't give.
    /// </summary>
    public long Sequence { get; private set; }

    public Guid RosterEntryId { get; private set; }

    public EligibilityResult Result { get; private set; }

    public IReadOnlyList<EligibilityReason> Reasons => _reasons;

    /// <summary>The minors' consent rule applied: the stricter of the tenant's and the edition's.</summary>
    public ConsentRequirement ConsentRequirement { get; private set; }

    /// <summary>The edition's current rules version when evaluated; null before its rules are frozen.</summary>
    public int? RulesVersion { get; private set; }

    /// <summary>The roster's day the checks ran on (S09 D10).</summary>
    public DateOnly EvaluatedOn { get; private set; }

    public DateTimeOffset EvaluatedAt { get; private set; }
}
