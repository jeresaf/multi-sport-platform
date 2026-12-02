using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

/// <summary>
/// The person of a membership as Registry's directory answers it (id, display name, status, whether a minor), whatever
/// the person's status now.
/// </summary>
public sealed record MemberPersonResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName,
    [property: PersonalData(PersonalDataClass.Internal)] PersonStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] AgeStatus AgeStatus)
{
    public static MemberPersonResponse From(PersonSummary person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new(person.Id, person.DisplayName, person.Status, person.AgeStatus);
    }
}

/// <summary>
/// A membership in a team's list (S08 D17, D18): who, from and to when, position, shirt number, loan flag and status are
/// <c>PUBLIC</c>; the end reason and the version are <c>INTERNAL</c>.
/// </summary>
public sealed record PlayerMembershipSummaryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MemberPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] PlayerMembershipStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Public)] string? Position,
    [property: PersonalData(PersonalDataClass.Public)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Public)] bool IsLoan,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record ListPlayerMembershipsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PlayerMembershipSummaryResponse> Items);

/// <summary>One row of a membership's status history (S08 D2, D18: internal).</summary>
public sealed record PlayerMembershipStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] PlayerMembershipStatus? FromStatus,
    [property: PersonalData(PersonalDataClass.Internal)] PlayerMembershipStatus ToStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>
/// A membership as the admin reads it (S08 D17): the list's fields, the team and variant, the end note and source
/// (<c>INTERNAL</c>), and the status history, newest first. <c>version</c> is also the <c>ETag</c>.
/// </summary>
public sealed record PlayerMembershipResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid TeamId,
    [property: PersonalData(PersonalDataClass.Public)] MemberPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] PlayerMembershipStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] string? EndNote,
    [property: PersonalData(PersonalDataClass.Public)] string? Position,
    [property: PersonalData(PersonalDataClass.Public)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Public)] bool IsLoan,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<PlayerMembershipStatusChangeResponse> StatusHistory,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>A team as a conflict names it (S08 D6): id, name, slug and category, as the team is now.</summary>
public sealed record MembershipTeamResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] GenderCategory GenderCategory,
    [property: PersonalData(PersonalDataClass.Public)] AgeGroup AgeGroup,
    [property: PersonalData(PersonalDataClass.Public)] TeamLevel Level)
{
    public static MembershipTeamResponse From(TeamSummary team)
    {
        ArgumentNullException.ThrowIfNull(team);
        return new(team.Id, team.Name, team.Slug, team.GenderCategory, team.AgeGroup, team.Level);
    }
}

/// <summary>
/// The membership in the way of a create (S08 D6, Q66): its id, team, dates and loan flag. <c>endDate</c> is null for an
/// open one. With <c>PLAYER_MEMBERSHIP_CONFLICT</c>, an open one is ended with this one by sending its id as
/// <c>endCurrent.membershipId</c>; with <c>PLAYER_MEMBERSHIP_EXISTS</c> (the same team) it is ended or voided on its own
/// first (<c>POST …/end</c>; Q67, Q68).
/// </summary>
public sealed record CurrentMembershipResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] bool IsLoan);

/// <summary>The member who wears a number a create or an update asked for (S08 D7).</summary>
public sealed record ShirtNumberHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid MembershipId,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName);

/// <summary>
/// The Problem Details of a membership create or update refused with <c>409</c> or <c>422</c>, for the OpenAPI document
/// and the generated client: <c>current</c> is present only with <c>PLAYER_MEMBERSHIP_CONFLICT</c> and
/// <c>PLAYER_MEMBERSHIP_EXISTS</c>, <c>heldBy</c> only with <c>PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN</c> and
/// <c>PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED</c>.
/// </summary>
public sealed class PlayerMembershipConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public CurrentMembershipResponse? Current { get; init; }

    [PersonalData(PersonalDataClass.Public)]
    public ShirtNumberHolderResponse? HeldBy { get; init; }
}

/// <summary>The audit metadata of a create that ended the person's current membership (a move, S08 D6).</summary>
public sealed record MembershipMoveAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] Guid EndedMembershipId,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason EndReason);

/// <summary>The audit metadata of an end (S08 D5): the reason and the last day as a member; the note is the entry's reason.</summary>
public sealed record MembershipEndAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly EndDate);
