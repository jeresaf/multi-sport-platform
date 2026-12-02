namespace SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

/// <summary>
/// A membership's stored states (docs/domain/state-machines.md, Team Operations; S08 D5). <c>PENDING</c> is not built
/// (Q62): a membership starts <see cref="Active"/>, or <see cref="Ended"/> when recorded as past.
/// </summary>
public enum PlayerMembershipStatus
{
    Active,
    Suspended,
    Ended,
}

/// <summary>
/// Why a membership ended (S08 D5); <see cref="Other"/> needs a note. <see cref="AddedInError"/> voids the membership
/// (owner, review #149 Q1): it stays in the history (AR-18) but counts in no membership rule and makes no one a member,
/// so the corrected membership can cover the same days.
/// </summary>
public enum MembershipEndReason
{
    Released,
    TransferredOut,
    ContractExpired,
    Retired,
    LoanReturned,
    Other,
    AddedInError,
}

/// <summary>Where a membership came from: a user's request or a seeder (as Registry's sources).</summary>
public enum MembershipSource
{
    Manual,
    Seed,
}

/// <summary>
/// The tenant's rule on open memberships in one variant (S08 D6, D11): <see cref="OnePerVariant"/> (the default) allows
/// one open non-loan membership and one open loan; <see cref="Any"/> only forbids two open memberships in one team.
/// </summary>
public enum MembershipConcurrency
{
    OnePerVariant,
    Any,
}

/// <summary>The tenant's rule on a shirt number another open member of the team wears (S08 D7, D11).</summary>
public enum ShirtNumberClash
{
    Refuse,
    Warn,
}

/// <summary>A shirt number (S08 D7): one to three digits, kept as text and compared exactly ("0" and "00" differ).</summary>
public static class ShirtNumbers
{
    public const int MaxLength = 3;

    public static bool IsValid(string? value) =>
        value is { Length: >= 1 and <= MaxLength } && value.All(char.IsAsciiDigit);

    /// <summary>A valid number's value, for sorting a team's list by number ("7" and "07" sort together, before "10").</summary>
    public static int ValueOf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
