using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>A contest's officials: those assigned, in the order they were, then those removed, the latest first.</summary>
public sealed record ContestOfficialsResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<ContestOfficialResponse> Items);

/// <summary>
/// An official's assignment (S11 D4). <c>role</c> is an official role's code of the sport definition; <c>grade</c> and
/// <c>licenceValidUntil</c> are as they were when assigned. <c>flags</c> is what stands against it now, whether or not it was
/// confirmed; empty once it is removed or the contest is over or off. <c>removal</c> is null while it stands.
/// </summary>
public sealed record ContestOfficialResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] OfficialPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] string Role,
    [property: PersonalData(PersonalDataClass.Internal)] OfficialAssignmentStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] string? Grade,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? LicenceValidUntil,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind AssignedByKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid AssignedById,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset AssignedAt,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OfficialFlagResponse> Flags,
    [property: PersonalData(PersonalDataClass.Internal)] OfficialRemovalResponse? Removal);

/// <summary>The official, by the name they have now.</summary>
public sealed record OfficialPersonResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string DisplayName);

/// <summary>When, by whom and why an official was removed.</summary>
public sealed record OfficialRemovalResponse(
    [property: PersonalData(PersonalDataClass.Internal)] string Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>The contest an official already has at that time: <c>contest</c> is null to a caller who may not read it (S11 D5).</summary>
public sealed record OfficialConflictResponse(
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictingFixtureResponse? Contest);

/// <summary>What a manager confirms before assigning someone (S11 D5).</summary>
public enum OfficialReviewCode
{
    LicenceExpired,
    TeamInvolved,
}

/// <summary>
/// Something to confirm on the contest's day: their licence's last day is before it, or they are a player or staff member of
/// <c>team</c>, one of the two (null for a licence).
/// </summary>
public sealed record OfficialReviewResponse(
    [property: PersonalData(PersonalDataClass.Internal)] OfficialReviewCode Code,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team);

/// <summary>What can stand against an assigned official (S11 D5), found on read: a later change never fails because of one.</summary>
public enum OfficialFlagCode
{
    Conflict,
    LicenceExpired,
    TeamInvolved,
}

/// <summary>
/// A flag of an assigned official: <c>conflict</c> is the other contest of a <c>CONFLICT</c>, <c>team</c> the team of a
/// <c>TEAM_INVOLVED</c>; null otherwise.
/// </summary>
public sealed record OfficialFlagResponse(
    [property: PersonalData(PersonalDataClass.Internal)] OfficialFlagCode Code,
    [property: PersonalData(PersonalDataClass.Internal)] OfficialConflictResponse? Conflict,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team);

/// <summary><c>OFFICIAL_REVIEW_REQUIRED</c>: everything there is to confirm.</summary>
public sealed class OfficialReviewProblem : ProblemDetails
{
    public const string ReviewsExtension = "reviews";

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<OfficialReviewResponse>? Reviews { get; init; }
}

/// <summary><c>OFFICIAL_CONFLICT</c>: the earliest contest in the way.</summary>
public sealed class OfficialConflictProblem : ProblemDetails
{
    public const string ConflictExtension = "conflict";

    [PersonalData(PersonalDataClass.Internal)]
    public OfficialConflictResponse? Conflict { get; init; }
}
