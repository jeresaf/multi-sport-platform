using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;

/// <summary>
/// The tenant's team rules (<c>teamops.team_policies</c>, S08 D11, Q63): one row per tenant, its own aggregate root. A
/// tenant without a row has the defaults (<c>ONE_PER_VARIANT</c>, <c>REFUSE</c>); the first change creates the row. A
/// change applies to later requests only: memberships that clash under a stricter rule stay.
/// </summary>
public sealed class TeamPolicy : AggregateRoot, ITenantOwned
{
    private TeamPolicy()
    {
    }

    private TeamPolicy(MembershipConcurrency membershipConcurrency, ShirtNumberClash shirtNumberClash)
        : base(NewId())
    {
        MembershipConcurrency = membershipConcurrency;
        ShirtNumberClash = shirtNumberClash;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public MembershipConcurrency MembershipConcurrency { get; private set; }

    public ShirtNumberClash ShirtNumberClash { get; private set; }

    /// <summary>The tenant's first change of the defaults.</summary>
    public static TeamPolicy Create(MembershipConcurrency membershipConcurrency, ShirtNumberClash shirtNumberClash) =>
        new(membershipConcurrency, shirtNumberClash);

    /// <summary>Replaces both rules; whether anything changed.</summary>
    public bool Change(MembershipConcurrency membershipConcurrency, ShirtNumberClash shirtNumberClash)
    {
        if (MembershipConcurrency == membershipConcurrency && ShirtNumberClash == shirtNumberClash)
        {
            return false;
        }

        MembershipConcurrency = membershipConcurrency;
        ShirtNumberClash = shirtNumberClash;
        return true;
    }
}
