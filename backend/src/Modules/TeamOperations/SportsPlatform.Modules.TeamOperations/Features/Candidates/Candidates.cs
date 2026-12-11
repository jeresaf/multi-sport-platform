using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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

    /// <summary>At most this many people (S08 D17): enough to pick from, typed further otherwise.</summary>
    public const int Limit = 20;

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/teams/{teamId:guid}").WithTags(Tag).ScopedBy(AssignmentScope.Team, "teamId");
}

/// <summary>A person a search found (S08 D17): who, born when (the year only) and whether active.</summary>
public sealed record CandidatePersonResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName,
    [property: PersonalData(PersonalDataClass.Internal)] int? BirthYear,
    [property: PersonalData(PersonalDataClass.Internal)] AgeStatus AgeStatus,
    [property: PersonalData(PersonalDataClass.Internal)] PersonStatus Status)
{
    public static CandidatePersonResponse From(PersonCandidate person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new(person.Id, person.DisplayName, person.BirthYear, person.AgeStatus, person.Status);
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

public sealed record CandidatesResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<CandidateResponse> Items);

/// <summary>The player search's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record PlayerCandidatesRequest([FromQuery(Name = "q")] string? Q);

/// <summary>The staff search's query parameters: <c>q</c> and an optional staff role code of the team's variant.</summary>
public sealed record StaffCandidatesRequest([FromQuery(Name = "q")] string? Q, [FromQuery(Name = "role")] string? Role)
{
    public const int RoleMaxLength = 50;
}

/// <summary><c>q</c>: required, as the People directory's (S06 D22). Messages never echo what was sent.</summary>
internal static class SearchTextRules
{
    /// <summary>As the People directory's <c>q</c>.</summary>
    public const int MaxLength = 100;

    public static void Apply<T>(IRuleBuilderInitial<T, string?> rule) => rule
        .Must(q => !string.IsNullOrWhiteSpace(q))
        .WithMessage("'q' is required.")
        .Must(q => q is null || q.Length <= MaxLength)
        .WithMessage($"'q' is at most {MaxLength} characters.")
        // PostgreSQL refuses a NUL in text, and no name or identifier holds a control character.
        .Must(q => q is null || !q.Any(char.IsControl))
        .WithMessage("'q' can't contain control characters.");
}

public sealed class PlayerCandidatesRequestValidator : AbstractValidator<PlayerCandidatesRequest>
{
    public PlayerCandidatesRequestValidator() => SearchTextRules.Apply(RuleFor(request => request.Q));
}

public sealed class StaffCandidatesRequestValidator : AbstractValidator<StaffCandidatesRequest>
{
    public StaffCandidatesRequestValidator()
    {
        SearchTextRules.Apply(RuleFor(request => request.Q));
        RuleFor(request => request.Role)
            .Must(role => role is null || (!string.IsNullOrWhiteSpace(role) && role.Length <= StaffCandidatesRequest.RoleMaxLength))
            .WithMessage($"'role' must be a staff role code of at most {StaffCandidatesRequest.RoleMaxLength} characters.");
    }
}

/// <summary>The teams of candidates' memberships, as they are now (current names: the memberships are open).</summary>
internal static class CandidateTeams
{
    public static async Task<Dictionary<Guid, MembershipTeamResponse>> ByIdAsync(
        ITeamDirectory teams, IEnumerable<Guid> teamIds, CancellationToken cancellationToken) =>
        (await teams.GetSummariesAsync([.. teamIds.Distinct()], onDate: null, cancellationToken))
            .ToDictionary(t => t.Id, MembershipTeamResponse.From);
}
