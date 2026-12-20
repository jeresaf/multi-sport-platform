namespace SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;

/// <summary>
/// Eligibility v1 (S09 D11): membership, age and minors' consent, each adding its reason; the worst result decides.
/// </summary>
public static class EligibilityEvaluator
{
    public static EligibilityOutcome Evaluate(EligibilityRules rules, EligibilityFacts facts)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(facts);
        var result = EligibilityResult.Eligible;
        var reasons = new List<EligibilityReason>();

        void Fail(EligibilityResult failed, EligibilityReason reason)
        {
            result = failed > result ? failed : result;
            reasons.Add(reason);
        }

        if (rules.MembershipRequired)
        {
            switch (facts.Membership)
            {
                case MembershipStanding.Missing:
                    Fail(EligibilityResult.Ineligible, EligibilityReason.MembershipMissing);
                    break;
                case MembershipStanding.Suspended:
                    Fail(EligibilityResult.Conditional, EligibilityReason.MembershipSuspended);
                    break;
            }
        }

        if (rules.HasAgeLimit)
        {
            if (facts.Age is not { } age)
            {
                Fail(EligibilityResult.Ineligible, EligibilityReason.AgeUnknown);
            }
            else if (age < rules.MinAge || age > rules.MaxAge)
            {
                Fail(EligibilityResult.Ineligible, EligibilityReason.AgeOutOfRange);
            }
        }

        if (!facts.KnownAdult && !facts.HasDataProcessingConsent)
        {
            switch (rules.Consent)
            {
                case ConsentRequirement.Required:
                    Fail(EligibilityResult.Ineligible, EligibilityReason.ConsentMissing);
                    break;
                case ConsentRequirement.Recommended:
                    Fail(EligibilityResult.Conditional, EligibilityReason.ConsentMissing);
                    break;
            }
        }

        return new EligibilityOutcome(result, reasons);
    }

    /// <summary>
    /// The stricter of the tenant's rule and the edition's (Q73, Q74): an edition can tighten the tenant's rule, never
    /// loosen it; null (the edition's <c>TENANT_DEFAULT</c>) is the tenant's.
    /// </summary>
    public static ConsentRequirement Stricter(ConsentRequirement tenant, ConsentRequirement? edition) =>
        edition is { } own && own > tenant ? own : tenant;
}
