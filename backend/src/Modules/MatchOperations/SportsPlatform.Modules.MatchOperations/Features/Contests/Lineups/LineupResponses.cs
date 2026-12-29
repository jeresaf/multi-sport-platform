using Microsoft.AspNetCore.Http;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.Registry.Contracts.People;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// One side's lineup (S11 D6): <c>team</c> is null while the side is still a slot; <c>status</c> is null, and <c>version</c>
/// 0, until the first save. Each list is in the order it was saved. <c>problems</c> is what keeps it from being submitted
/// or approved, judged now, and null when it is neither a draft nor submitted, or the contest's lineups can't change.
/// </summary>
public sealed record ContestLineupResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ContestSide Side,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] LineupStatus? Status,
    [property: PersonalData(PersonalDataClass.Internal)] int Revision,
    [property: PersonalData(PersonalDataClass.Internal)] bool ShortConfirmed,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupPlayerResponse> Starters,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupPlayerResponse> Bench,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupStaffResponse> Staff,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupProblem>? Problems,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    /// <summary>The version of a lineup nobody has saved.</summary>
    public const uint UnsavedVersion = 0;

    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>A selected player, with what they wear, play and hold in this contest.</summary>
public sealed record LineupPlayerResponse(
    [property: PersonalData(PersonalDataClass.Internal)] LineupPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] Guid RosterEntryId,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Internal)] string? Position,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<string> SpecialRoles)
{
    public static LineupPlayerResponse Of(SelectedPlayer player, IReadOnlyDictionary<Guid, PersonSummary> people)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(people);
        return new(LineupPersonResponse.Of(people[player.PersonId]), player.RosterEntryId, player.ShirtNumber, player.Position, player.SpecialRoles);
    }
}

/// <summary>A selected staff member and their role at the team.</summary>
public sealed record LineupStaffResponse(
    [property: PersonalData(PersonalDataClass.Internal)] LineupPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] string Role);

/// <summary>A person as Registry names them now, and whether they are a minor: never their age or date of birth.</summary>
public sealed record LineupPersonResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string DisplayName,
    [property: PersonalData(PersonalDataClass.Internal)] AgeStatus AgeStatus)
{
    public static LineupPersonResponse Of(PersonSummary person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new(person.Id, person.DisplayName, person.AgeStatus);
    }
}
