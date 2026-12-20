using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using static SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility.EligibilityReason;
using static SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility.EligibilityResult;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>Eligibility v1 (S09 D11): membership, age and minors' consent, the worst result deciding.</summary>
public sealed class EligibilityEvaluatorTests
{
    private static readonly EligibilityRules _open = new(MembershipRequired: true, MinAge: null, MaxAge: null, ConsentRequirement.Off);
    private static readonly EligibilityFacts _adultMember = new(MembershipStanding.Active, KnownAdult: true, Age: 27, HasDataProcessingConsent: false);

    private static void ShouldBe(EligibilityOutcome outcome, EligibilityResult result, params EligibilityReason[] reasons)
    {
        outcome.Result.ShouldBe(result);
        outcome.Reasons.ShouldBe(reasons);
    }

    [Fact]
    public void An_adult_with_an_active_membership_and_no_limits_is_eligible() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open, _adultMember), Eligible);

    [Fact]
    public void A_person_without_a_membership_on_the_rosters_day_is_ineligible() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open, _adultMember with { Membership = MembershipStanding.Missing }), Ineligible, MembershipMissing);

    [Fact]
    public void A_suspended_membership_is_conditional() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open, _adultMember with { Membership = MembershipStanding.Suspended }), Conditional, MembershipSuspended);

    [Fact]
    public void Without_membership_required_a_missing_membership_is_not_checked() =>
        ShouldBe(
            EligibilityEvaluator.Evaluate(_open with { MembershipRequired = false }, _adultMember with { Membership = MembershipStanding.Missing }),
            Eligible);

    [Theory]
    [InlineData(17, Eligible)]
    [InlineData(23, Eligible)]
    [InlineData(16, Ineligible)]
    [InlineData(24, Ineligible)]
    public void An_age_outside_the_limits_is_ineligible(int age, EligibilityResult expected)
    {
        var outcome = EligibilityEvaluator.Evaluate(_open with { MinAge = 17, MaxAge = 23 }, _adultMember with { Age = age });
        if (expected == Eligible)
        {
            ShouldBe(outcome, Eligible);
        }
        else
        {
            ShouldBe(outcome, Ineligible, AgeOutOfRange);
        }
    }

    [Fact]
    public void One_limit_alone_applies() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open with { MaxAge = 20 }, _adultMember with { Age = 21 }), Ineligible, AgeOutOfRange);

    [Fact]
    public void Under_an_age_limit_a_person_without_a_date_of_birth_is_ineligible() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open with { MaxAge = 20 }, _adultMember with { KnownAdult = false, Age = null }), Ineligible, AgeUnknown);

    [Fact]
    public void Without_an_age_limit_an_unknown_age_is_not_checked() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open, _adultMember with { Age = null }), Eligible);

    [Theory]
    [InlineData(ConsentRequirement.Required, Ineligible)]
    [InlineData(ConsentRequirement.Recommended, Conditional)]
    public void A_minor_without_consent_is_ineligible_when_consent_is_required_and_conditional_when_recommended(
        ConsentRequirement consent, EligibilityResult expected) =>
        ShouldBe(
            EligibilityEvaluator.Evaluate(_open with { Consent = consent }, _adultMember with { KnownAdult = false, Age = 15 }),
            expected, ConsentMissing);

    [Fact]
    public void A_minor_without_consent_passes_when_the_rule_is_off() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open, _adultMember with { KnownAdult = false, Age = 15 }), Eligible);

    [Fact]
    public void A_minor_with_a_data_processing_consent_passes_a_required_rule() =>
        ShouldBe(
            EligibilityEvaluator.Evaluate(
                _open with { Consent = ConsentRequirement.Required },
                _adultMember with { KnownAdult = false, Age = 15, HasDataProcessingConsent = true }),
            Eligible);

    [Fact]
    public void A_person_not_known_to_be_an_adult_needs_consent_like_a_minor() =>
        ShouldBe(
            EligibilityEvaluator.Evaluate(_open with { Consent = ConsentRequirement.Required }, _adultMember with { KnownAdult = false, Age = null }),
            Ineligible, ConsentMissing);

    [Fact]
    public void An_adult_needs_no_consent() =>
        ShouldBe(EligibilityEvaluator.Evaluate(_open with { Consent = ConsentRequirement.Required }, _adultMember), Eligible);

    [Fact]
    public void Every_failing_check_gives_its_reason_and_the_worst_result_decides() =>
        ShouldBe(
            EligibilityEvaluator.Evaluate(
                new EligibilityRules(MembershipRequired: true, MinAge: 17, MaxAge: null, ConsentRequirement.Recommended),
                new EligibilityFacts(MembershipStanding.Suspended, KnownAdult: false, Age: 15, HasDataProcessingConsent: false)),
            Ineligible, MembershipSuspended, AgeOutOfRange, ConsentMissing);

    [Theory]
    [InlineData(ConsentRequirement.Recommended, null, ConsentRequirement.Recommended)] // TENANT_DEFAULT
    [InlineData(ConsentRequirement.Recommended, ConsentRequirement.Required, ConsentRequirement.Required)] // tightened
    [InlineData(ConsentRequirement.Required, ConsentRequirement.Off, ConsentRequirement.Required)] // never loosened
    [InlineData(ConsentRequirement.Required, ConsentRequirement.Recommended, ConsentRequirement.Required)]
    [InlineData(ConsentRequirement.Off, ConsentRequirement.Recommended, ConsentRequirement.Recommended)]
    [InlineData(ConsentRequirement.Off, ConsentRequirement.Off, ConsentRequirement.Off)]
    public void The_stricter_of_the_tenants_rule_and_the_editions_applies(
        ConsentRequirement tenant, ConsentRequirement? edition, ConsentRequirement expected) =>
        EligibilityEvaluator.Stricter(tenant, edition).ShouldBe(expected);

    [Fact]
    public void An_evaluation_is_eligible_exactly_when_it_has_no_reason()
    {
        Should.Throw<ArgumentException>(() => new EligibilityEvaluation(
            Guid.CreateVersion7(), new EligibilityOutcome(Ineligible, []), ConsentRequirement.Off, 1, new DateOnly(2027, 2, 6), DateTimeOffset.UnixEpoch));
        Should.Throw<ArgumentException>(() => new EligibilityEvaluation(
            Guid.CreateVersion7(), new EligibilityOutcome(Eligible, [AgeUnknown]), ConsentRequirement.Off, 1, new DateOnly(2027, 2, 6), DateTimeOffset.UnixEpoch));
    }
}
