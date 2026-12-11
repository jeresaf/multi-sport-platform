using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.Candidates;

/// <summary>
/// <c>/api/admin/v1/teams/{teamId}/player-candidates</c> and <c>…/staff-candidates</c> (S08 D17): the add forms' person
/// searches, scoped by the team as the memberships are (D14).
/// </summary>
internal static class CandidatesEndpoints
{
    public const string Tag = "Team candidates";

    /// <summary>At most this many people (S08 D17): enough to pick from, typed further otherwise (<c>hasMore</c>).</summary>
    public const int Limit = 20;

    /// <summary>What both endpoints' descriptions say of <c>q</c>, <c>past</c> and the answer.</summary>
    public const string Rules =
        "`q` is required, 1–100 characters. With `past=true` (the add of a past membership, which only needs the person to " +
        "exist) no profile is required and archived people are found too. At most 20, sorted by last name, first name; " +
        "`hasMore` says more people matched, so the user types more. Each with the birth year, age status, status and the " +
        "status of the profile for the variant (null without one; a current add needs it `ACTIVE`).";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/teams/{teamId:guid}").WithTags(Tag).ScopedBy(AssignmentScope.Team, "teamId");

    /// <summary>Documents <c>q</c> and <c>past</c>, so the generated client types them.</summary>
    public static RouteHandlerBuilder DocumentsSearch(this RouteHandlerBuilder builder) => builder
        .DocumentsQueryText("q", 1, SearchTextRules.MaxLength, required: true)
        .DocumentsQueryValues("past", SearchTextRules.PastValues);
}

/// <summary>
/// A person a search found (S08 D17): who, born when (the year only), whether active, and the status of their profile
/// for the team's variant (the athlete profile for players, the staff profile holding the capability for staff; null
/// without one). <c>primaryPosition</c> is the athlete profile's primary position (a position code of the variant), so
/// Add player starts from it for a team manager too, who can't read people (S08 D8, Q65); null for staff.
/// </summary>
public sealed record CandidatePersonResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName,
    [property: PersonalData(PersonalDataClass.Internal)] int? BirthYear,
    [property: PersonalData(PersonalDataClass.Internal)] AgeStatus AgeStatus,
    [property: PersonalData(PersonalDataClass.Internal)] PersonStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RoleProfileStatus? ProfileStatus,
    [property: PersonalData(PersonalDataClass.Public)] string? PrimaryPosition)
{
    public static CandidatePersonResponse From(PersonCandidate person, string? primaryPosition = null)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new(
            person.Id, person.DisplayName, person.BirthYear, person.AgeStatus, person.Status, person.ProfileStatus, primaryPosition);
    }
}

/// <summary>
/// A team a candidate is in now (S08 D17): the team as it is now and since when; the loan flag for players (null for
/// staff, who have none) and the role for staff (null for players).
/// </summary>
public sealed record CandidateMembershipResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] bool? IsLoan,
    [property: PersonalData(PersonalDataClass.Public)] string? Role);

/// <summary>A candidate with the open memberships (players) or assignments (staff) in the team's sport variant.</summary>
public sealed record CandidateResponse(
    [property: PersonalData(PersonalDataClass.Public)] CandidatePersonResponse Person,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<CandidateMembershipResponse> Current);

/// <summary>The people found (at most 20) and whether more matched.</summary>
public sealed record CandidatesResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<CandidateResponse> Items,
    [property: PersonalData(PersonalDataClass.Public)] bool HasMore);

/// <summary>
/// <c>q</c>: required, as the People directory's (S06 D22); <c>past</c>: <c>true</c> or <c>false</c>. Messages never echo
/// what was sent.
/// </summary>
internal static class SearchTextRules
{
    /// <summary>As the People directory's <c>q</c>.</summary>
    public const int MaxLength = 100;

    public static readonly IReadOnlyList<string> PastValues = ["true", "false"];

    public static void Apply<T>(IRuleBuilderInitial<T, string?> rule) => rule
        .Must(q => !string.IsNullOrWhiteSpace(q))
        .WithMessage("'q' is required.")
        .Must(q => q is null || q.Length <= MaxLength)
        .WithMessage($"'q' is at most {MaxLength} characters.")
        // PostgreSQL refuses a NUL in text, and no name or identifier holds a control character.
        .Must(q => q is null || !q.Any(char.IsControl))
        .WithMessage("'q' can't contain control characters.");

    public static void ApplyPast<T>(IRuleBuilderInitial<T, string?> rule) => rule
        .Must(past => past is null || PastValues.Contains(past, StringComparer.Ordinal))
        .WithMessage("'past' must be true or false.");

    public static bool IsPast(string? past) => string.Equals(past, "true", StringComparison.Ordinal);
}

/// <summary>The teams of candidates' memberships, as they are now (current names: the memberships are open).</summary>
internal static class CandidateTeams
{
    public static async Task<Dictionary<Guid, MembershipTeamResponse>> ByIdAsync(
        ITeamDirectory teams, IEnumerable<Guid> teamIds, CancellationToken cancellationToken) =>
        (await teams.GetSummariesAsync([.. teamIds.Distinct()], onDate: null, cancellationToken))
            .ToDictionary(t => t.Id, MembershipTeamResponse.From);
}
