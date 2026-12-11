namespace SportsPlatform.Modules.Registry.Contracts.People;

/// <summary>A person's stored states (docs/domain/state-machines.md, Registry).</summary>
public enum PersonStatus
{
    Active,
    Inactive,
    Deceased,
    Archived,
}

/// <summary>
/// Whether a person is an adult on the tenant's date (S06 D13): computed from the date of birth on every read, never
/// stored. <see cref="Unknown"/> means no date of birth is recorded; such a person is treated as a minor wherever data
/// is shown publicly.
/// </summary>
public enum AgeStatus
{
    Adult,
    Minor,
    Unknown,
}

/// <summary>What another module may show of a person: no name parts, no date of birth.</summary>
public sealed record PersonSummary(Guid Id, string DisplayName, PersonStatus Status, AgeStatus AgeStatus);

/// <summary>A role profile's stored states (docs/domain/state-machines.md, Registry, role profiles).</summary>
public enum RoleProfileStatus
{
    Active,
    Inactive,
    Retired,
}

/// <summary>A person's open athlete profile for a variant (S08 D15): its status and primary position (a definition code).</summary>
public sealed record AthleteProfileSummary(RoleProfileStatus Status, string? PrimaryPosition);

/// <summary>One staff capability of a person's open staff profile for a variant: the role (a definition code) and the profile's status.</summary>
public sealed record StaffCapabilitySummary(string Role, RoleProfileStatus Status);

/// <summary>
/// What a person holds for one sport variant (S08 D15): the open athlete profile (null without one) and the open staff
/// profile's capabilities in the variant (empty without them). Archived profiles are left out.
/// </summary>
public sealed record PersonRoleProfiles(
    Guid PersonId, AthleteProfileSummary? Athlete, IReadOnlyList<StaffCapabilitySummary> StaffCapabilities);

/// <summary>
/// Which people a search keeps (S08 D15): with <see cref="AthleteVariant"/>, those holding an open (not archived) athlete
/// profile for that variant; with <see cref="StaffVariant"/>, those whose open staff profile holds a capability for that
/// variant, and for <see cref="StaffRole"/> in it when given. Without either, anyone. Archived people are left out.
/// With <see cref="Past"/> (a past membership or assignment, which only needs the person to exist, S08 D3), no profile is
/// required and archived people are kept; the variant still names the profile whose status is answered.
/// </summary>
public sealed record PeopleSearchFilter(
    string? AthleteVariant = null, string? StaffVariant = null, string? StaffRole = null, bool Past = false)
{
    public static readonly PeopleSearchFilter Anyone = new();

    public static PeopleSearchFilter Athletes(string variant, bool past = false) => new(AthleteVariant: variant, Past: past);

    public static PeopleSearchFilter Staff(string variant, string? role = null, bool past = false) =>
        new(StaffVariant: variant, StaffRole: role, Past: past);
}

/// <summary>
/// A person a search found (S08 D15): enough to tell two people of one name apart (the birth year, null without a date
/// of birth) and no more. <see cref="ProfileStatus"/> is the status of the profile the filter names (the open athlete
/// profile for its variant, or the open staff profile holding its capability), null without one or without a variant:
/// a current membership needs it <c>ACTIVE</c>. The caller shows the birth year to those who may create memberships only.
/// </summary>
public sealed record PersonCandidate(
    Guid Id, string DisplayName, int? BirthYear, AgeStatus AgeStatus, PersonStatus Status, RoleProfileStatus? ProfileStatus);

/// <summary>The people a search found, at most its limit, and whether more matched (S08 D17: type more).</summary>
public sealed record PeopleSearchResult(IReadOnlyList<PersonCandidate> Items, bool HasMore);

/// <summary>
/// The people of the scope's tenant by ID, for modules that point at people (teams, registrations; S06 D22). Call it
/// after the scope's tenant is set. The caller checks its own action; this read checks none and is not audited.
/// </summary>
public interface IPeopleDirectory
{
    /// <summary>
    /// The summaries of the people among <paramref name="personIds"/> that exist in the scope's tenant, in no
    /// particular order; unknown IDs and other tenants' people are left out.
    /// </summary>
    Task<IReadOnlyList<PersonSummary>> GetSummariesAsync(IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken);

    /// <summary>
    /// The role profiles for <paramref name="variant"/> of the people among <paramref name="personIds"/> that exist in
    /// the scope's tenant (S08 D15), whatever the person's status, in no particular order; unknown IDs and other
    /// tenants' people are left out.
    /// </summary>
    Task<IReadOnlyList<PersonRoleProfiles>> GetRoleProfilesAsync(
        IReadOnlyCollection<Guid> personIds, string variant, CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> people of the scope's tenant matching <paramref name="text"/> as the People
    /// directory's <c>q</c> does (a name or an alias by prefix or similarity, an external identifier exactly), kept by
    /// <paramref name="filter"/> (S08 D15), and whether more matched. Archived people are left out unless the filter is
    /// for a past membership; inactive and deceased ones are answered with their status. Sorted as the directory: last
    /// name, first name, ID.
    /// </summary>
    Task<PeopleSearchResult> SearchAsync(
        string text, PeopleSearchFilter filter, int limit, CancellationToken cancellationToken);
}
