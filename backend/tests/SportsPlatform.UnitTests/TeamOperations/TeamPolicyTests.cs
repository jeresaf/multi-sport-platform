using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;

namespace SportsPlatform.UnitTests.TeamOperations;

/// <summary>The tenant's team rules (S08 D11): created with both rules, changed whole, a change that changes nothing said so.</summary>
public sealed class TeamPolicyTests
{
    [Fact]
    public void The_rules_are_replaced_whole_and_an_unchanged_request_changes_nothing()
    {
        var policy = TeamPolicy.Create(MembershipConcurrency.Any, ShirtNumberClash.Refuse);

        var same = policy.Change(MembershipConcurrency.Any, ShirtNumberClash.Refuse);
        var changed = policy.Change(MembershipConcurrency.OnePerVariant, ShirtNumberClash.Warn);

        (same, changed).ShouldBe((false, true));
        (policy.MembershipConcurrency, policy.ShirtNumberClash).ShouldBe((MembershipConcurrency.OnePerVariant, ShirtNumberClash.Warn));
        policy.Id.ShouldNotBe(Guid.Empty);
    }
}
