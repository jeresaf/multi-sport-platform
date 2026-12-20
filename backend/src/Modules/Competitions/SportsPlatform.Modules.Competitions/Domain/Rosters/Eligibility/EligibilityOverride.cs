using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

/// <summary>
/// A competition manager's override of an entry's evaluation (<c>competition.eligibility_overrides</c>, append-only,
/// tenant-owned, S09 D11): the evaluation it overrode with that evaluation's result and reasons, why (kept permanently, no
/// personal data), an optional last day, who and when. The entry's newest override (highest <see cref="Sequence"/>) is
/// the one that counts, while <see cref="EligibilityOverrides.IsLive"/> holds.
/// </summary>
public sealed class EligibilityOverride : Entity, ITenantOwned
{
    public const int ReasonMaxLength = RosterStatusChange.ReasonMaxLength;

    private readonly List<EligibilityReason> _overriddenReasons = [];

    public EligibilityOverride(
        EligibilityEvaluation evaluation, string reason, DateOnly? expiresOn, Guid overriddenBy, DateTimeOffset overriddenAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Trim().Length, ReasonMaxLength, nameof(reason));
        if (EligibilityOverrides.BarrierOf(evaluation) != OverrideBarrier.None)
        {
            throw new ArgumentException("This evaluation can't be overridden.", nameof(evaluation));
        }

        RosterEntryId = evaluation.RosterEntryId;
        EvaluationId = evaluation.Id;
        EvaluationSequence = evaluation.Sequence;
        OverriddenResult = evaluation.Result;
        _overriddenReasons.AddRange(evaluation.Reasons);
        Reason = reason.Trim();
        ExpiresOn = expiresOn;
        OverriddenBy = overriddenBy;
        OverriddenAt = overriddenAt;
    }

    private EligibilityOverride()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>Set by the database (an identity column): the order overrides were written in.</summary>
    public long Sequence { get; private set; }

    public Guid RosterEntryId { get; private set; }

    public Guid EvaluationId { get; private set; }

    /// <summary>The overridden evaluation's <see cref="EligibilityEvaluation.Sequence"/>: later evaluations come after it.</summary>
    public long EvaluationSequence { get; private set; }

    public EligibilityResult OverriddenResult { get; private set; }

    public IReadOnlyList<EligibilityReason> OverriddenReasons => _overriddenReasons;

    public string Reason { get; private set; } = string.Empty;

    /// <summary>The last day (the tenant's date) the override holds; null for no end.</summary>
    public DateOnly? ExpiresOn { get; private set; }

    public Guid OverriddenBy { get; private set; }

    public DateTimeOffset OverriddenAt { get; private set; }
}

/// <summary>Why an evaluation can't be overridden (S09 D11, ADR-0015).</summary>
public enum OverrideBarrier
{
    None,

    /// <summary>The entry is <see cref="EligibilityResult.Eligible"/>: there's nothing to override.</summary>
    AlreadyEligible,

    /// <summary><see cref="EligibilityReason.ConsentMissing"/> under <see cref="ConsentRequirement.Required"/>: a legal requirement.</summary>
    ConsentRequired,
}

/// <summary>
/// The override rules (S09 D11, owner on the T4b2 plan): what can be overridden, and how long an override lasts. It holds
/// through its <see cref="EligibilityOverride.ExpiresOn"/> while every later evaluation of the entry has the result and the
/// reasons it overrode and nothing that can't be overridden; the first that differs ends it for good.
/// </summary>
public static class EligibilityOverrides
{
    public static OverrideBarrier BarrierOf(EligibilityEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        if (evaluation.Result == EligibilityResult.Eligible)
        {
            return OverrideBarrier.AlreadyEligible;
        }

        return evaluation.ConsentRequirement == ConsentRequirement.Required && evaluation.Reasons.Contains(EligibilityReason.ConsentMissing)
            ? OverrideBarrier.ConsentRequired
            : OverrideBarrier.None;
    }

    /// <summary>
    /// Whether <paramref name="eligibilityOverride"/> still holds on <paramref name="today"/>, given the entry's evaluations
    /// written after the one it overrode (<paramref name="later"/>, in any order).
    /// </summary>
    public static bool IsLive(EligibilityOverride eligibilityOverride, IEnumerable<EligibilityEvaluation> later, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(eligibilityOverride);
        ArgumentNullException.ThrowIfNull(later);
        return (eligibilityOverride.ExpiresOn is not { } last || today <= last)
            && later.All(evaluation => Covers(eligibilityOverride, evaluation));
    }

    private static bool Covers(EligibilityOverride eligibilityOverride, EligibilityEvaluation evaluation) =>
        evaluation.RosterEntryId == eligibilityOverride.RosterEntryId
        && evaluation.Result == eligibilityOverride.OverriddenResult
        && evaluation.Reasons.ToHashSet().SetEquals(eligibilityOverride.OverriddenReasons)
        && BarrierOf(evaluation) == OverrideBarrier.None;
}
