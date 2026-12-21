using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using static SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility.EligibilityReason;
using static SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility.EligibilityResult;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Overrides (S09 D11, T4b2): what can be overridden, and how long an override lasts: through its last day while every
/// later evaluation has the result and reasons it overrode and nothing that can't be overridden.
/// </summary>
public sealed class EligibilityOverrideTests
{
    private static readonly Guid _entry = Guid.CreateVersion7();
    private static readonly DateOnly _today = new(2026, 10, 17);
    private static readonly DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);

    private static EligibilityEvaluation Evaluation(
        EligibilityResult result, ConsentRequirement consent = ConsentRequirement.Recommended, params EligibilityReason[] reasons) =>
        new(_entry, new EligibilityOutcome(result, reasons), consent, 1, new DateOnly(2027, 2, 6), _now);

    private static EligibilityOverride Override(EligibilityEvaluation evaluation, DateOnly? expiresOn = null) =>
        new(evaluation, "Over-age player allowed by the league board", expiresOn, Guid.CreateVersion7(), _now);

    private static readonly EligibilityEvaluation _overAge = Evaluation(Ineligible, ConsentRequirement.Recommended, AgeOutOfRange);

    [Fact]
    public void An_eligible_entry_has_nothing_to_override() =>
        EligibilityOverrides.BarrierOf(Evaluation(Eligible)).ShouldBe(OverrideBarrier.AlreadyEligible);

    [Fact]
    public void A_missing_consent_under_REQUIRED_can_t_be_overridden_even_with_other_reasons() =>
        EligibilityOverrides.BarrierOf(Evaluation(Ineligible, ConsentRequirement.Required, AgeOutOfRange, ConsentMissing))
            .ShouldBe(OverrideBarrier.ConsentRequired);

    [Theory]
    [InlineData(Ineligible, ConsentRequirement.Recommended, AgeUnknown)]
    [InlineData(Conditional, ConsentRequirement.Recommended, ConsentMissing)]
    [InlineData(Conditional, ConsentRequirement.Required, MembershipSuspended)]
    public void Ineligible_and_conditional_entries_can_be_overridden(EligibilityResult result, ConsentRequirement consent, EligibilityReason reason) =>
        EligibilityOverrides.BarrierOf(Evaluation(result, consent, reason)).ShouldBe(OverrideBarrier.None);

    [Fact]
    public void Overriding_what_can_t_be_overridden_is_a_bug() =>
        Should.Throw<ArgumentException>(() => Override(Evaluation(Ineligible, ConsentRequirement.Required, ConsentMissing)));

    [Fact]
    public void The_reason_is_required_and_at_most_500_characters()
    {
        Should.Throw<ArgumentException>(() => new EligibilityOverride(_overAge, " ", null, Guid.CreateVersion7(), _now));
        Should.Throw<ArgumentOutOfRangeException>(() => new EligibilityOverride(_overAge, new string('a', 501), null, Guid.CreateVersion7(), _now));
    }

    [Fact]
    public void An_override_keeps_what_it_overrode()
    {
        var holding = Override(_overAge, new DateOnly(2026, 10, 31));

        (holding.RosterEntryId, holding.EvaluationId, holding.OverriddenResult, holding.ExpiresOn)
            .ShouldBe((_entry, _overAge.Id, Ineligible, new DateOnly(2026, 10, 31)));
        holding.OverriddenReasons.ShouldBe([AgeOutOfRange]);
    }

    [Fact]
    public void An_override_holds_through_its_last_day_and_ends_the_day_after()
    {
        var holding = Override(_overAge, new DateOnly(2026, 10, 20));

        EligibilityOverrides.IsLive(holding, [], new DateOnly(2026, 10, 20)).ShouldBeTrue();
        EligibilityOverrides.IsLive(holding, [], new DateOnly(2026, 10, 21)).ShouldBeFalse();
    }

    [Fact]
    public void Later_evaluations_with_the_same_result_and_reasons_keep_it() =>
        EligibilityOverrides.IsLive(Override(_overAge), [Evaluation(Ineligible, ConsentRequirement.Recommended, AgeOutOfRange)], _today)
            .ShouldBeTrue();

    [Fact]
    public void A_later_evaluation_with_another_result_ends_it_for_good() =>
        EligibilityOverrides.IsLive(
                Override(_overAge),
                [Evaluation(Eligible), Evaluation(Ineligible, ConsentRequirement.Recommended, AgeOutOfRange)],
                _today)
            .ShouldBeFalse();

    [Fact]
    public void A_later_evaluation_with_the_same_result_for_another_reason_ends_it() =>
        EligibilityOverrides.IsLive(
                Override(_overAge), [Evaluation(Ineligible, ConsentRequirement.Recommended, MembershipMissing, AgeOutOfRange)], _today)
            .ShouldBeFalse();

    [Fact]
    public void A_stricter_consent_rule_later_ends_it_though_the_result_and_reasons_stay()
    {
        var both = Evaluation(Ineligible, ConsentRequirement.Recommended, AgeOutOfRange, ConsentMissing);

        EligibilityOverrides.IsLive(
                Override(both), [Evaluation(Ineligible, ConsentRequirement.Required, AgeOutOfRange, ConsentMissing)], _today)
            .ShouldBeFalse();
    }
}
