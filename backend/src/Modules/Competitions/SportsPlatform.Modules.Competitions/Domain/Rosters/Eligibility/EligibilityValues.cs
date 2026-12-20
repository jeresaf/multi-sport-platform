namespace SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

/// <summary>An evaluation's result (S09 D11), mildest first: the worst check decides.</summary>
public enum EligibilityResult
{
    Eligible,
    Conditional,
    Ineligible,
}

/// <summary>Why an entry isn't plainly eligible (S09 D11), in the order the checks run.</summary>
public enum EligibilityReason
{
    /// <summary>No membership in the team on the roster's day: <see cref="EligibilityResult.Ineligible"/>.</summary>
    MembershipMissing,

    /// <summary>The membership is suspended on the roster's day: <see cref="EligibilityResult.Conditional"/>.</summary>
    MembershipSuspended,

    /// <summary>The age on the reference date is outside the edition's limits: <see cref="EligibilityResult.Ineligible"/>.</summary>
    AgeOutOfRange,

    /// <summary>An age limit applies and no date of birth is recorded (Q38): <see cref="EligibilityResult.Ineligible"/>.</summary>
    AgeUnknown,

    /// <summary>
    /// A person not known to be an adult has no active consent with <c>DATA_PROCESSING</c>: ineligible when consent is
    /// required, conditional when recommended.
    /// </summary>
    ConsentMissing,
}

/// <summary>
/// The minors' consent rule an evaluation applies (S09 D11): the stricter of the tenant's <c>minor_registration_consent</c>
/// and the edition's <c>eligibility.minor_consent_required</c>. Mildest first.
/// </summary>
public enum ConsentRequirement
{
    Off,
    Recommended,
    Required,
}

/// <summary>The edition's eligibility rules as one evaluation applies them (S09 D11, D12).</summary>
/// <param name="MembershipRequired">Whether the person needs a membership in the team (true in every v1 template).</param>
/// <param name="MinAge">The youngest age allowed in whole years on the reference date; null for no limit.</param>
/// <param name="MaxAge">The oldest age allowed; null for no limit.</param>
/// <param name="Consent">The minors' consent rule in effect.</param>
public sealed record EligibilityRules(bool MembershipRequired, int? MinAge, int? MaxAge, ConsentRequirement Consent)
{
    public bool HasAgeLimit => MinAge is not null || MaxAge is not null;
}

/// <summary>A person's membership in the team on the roster's day (a loan counts).</summary>
public enum MembershipStanding
{
    Active,
    Suspended,
    Missing,
}

/// <summary>What the checks know of a person on the roster's day (S09 D11): nothing is copied but the outcome.</summary>
/// <param name="Membership">The best membership in the team on the roster's day.</param>
/// <param name="KnownAdult">Whether the person is known to be an adult on the roster's day (false without a date of birth).</param>
/// <param name="Age">The age in whole years on the reference date; null without a date of birth.</param>
/// <param name="HasDataProcessingConsent">Whether an active guardian consent covers <c>DATA_PROCESSING</c>.</param>
public sealed record EligibilityFacts(MembershipStanding Membership, bool KnownAdult, int? Age, bool HasDataProcessingConsent);

/// <summary>An evaluation's result and its reasons, in the order the checks ran.</summary>
public sealed record EligibilityOutcome(EligibilityResult Result, IReadOnlyList<EligibilityReason> Reasons);
