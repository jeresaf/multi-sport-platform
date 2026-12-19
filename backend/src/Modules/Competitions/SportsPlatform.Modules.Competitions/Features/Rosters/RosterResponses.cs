using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// A roster as the admin reads it (S09 D18): its team named on the edition's start, the limits of the edition's current
/// rules, the active entries (by shirt number, those without one last) and the removed ones apart, and the status
/// history, oldest first. The entries' person, number and position are what the public pages may show once published
/// (D19); the rest is <c>INTERNAL</c>. Eligibility joins with S09-T4b.
/// </summary>
public sealed record RosterResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid EditionId,
    [property: PersonalData(PersonalDataClass.Public)] Guid RegistrationId,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Internal)] RosterStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationStatus RegistrationStatus,
    [property: PersonalData(PersonalDataClass.Internal)] int? CheckedRulesVersion,
    [property: PersonalData(PersonalDataClass.Internal)] RosterLimitsResponse Limits,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<RosterEntryResponse> Entries,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<RosterEntryResponse> RemovedEntries,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<RosterStatusChangeResponse> History,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>
/// The roster rules of the edition's current rules (S09 D10): <c>min</c> is checked at submit, <c>max</c> when adding;
/// without required approval a submitted roster is approved at once.
/// </summary>
public sealed record RosterLimitsResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Min,
    [property: PersonalData(PersonalDataClass.Internal)] int Max,
    [property: PersonalData(PersonalDataClass.Internal)] bool RequiresApproval)
{
    public static RosterLimitsResponse From(RulesetRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        return new(roster.Min, roster.Max, roster.RequiresApproval);
    }
}

/// <summary>A person on a roster, with the membership they came from; the removal's day and reason only on a removed entry.</summary>
public sealed record RosterEntryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] RosterPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] Guid MembershipId,
    [property: PersonalData(PersonalDataClass.Public)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Public)] string? Position,
    [property: PersonalData(PersonalDataClass.Internal)] RosterEntryStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly AddedOn,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? RemovedOn,
    [property: PersonalData(PersonalDataClass.Internal)] string? RemovalReason);

/// <summary>A person as Registry names them now (<c>IPeopleDirectory.GetSummariesAsync</c>).</summary>
public sealed record RosterPersonResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName);

/// <summary>One row of a roster's status history; <c>fromStatus</c> is null on the first.</summary>
public sealed record RosterStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] RosterStatus? FromStatus,
    [property: PersonalData(PersonalDataClass.Internal)] RosterStatus ToStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>One roster in an edition's list (<c>GET …/rosters</c>): the team, the status and the number of active entries.</summary>
public sealed record RosterSummaryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid RegistrationId,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Internal)] RosterStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationStatus RegistrationStatus,
    [property: PersonalData(PersonalDataClass.Internal)] int ActiveEntries,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

/// <summary><c>GET …/editions/{editionId}/rosters</c>: every roster of the edition, by team name.</summary>
public sealed record RosterListResponse(IReadOnlyList<RosterSummaryResponse> Items);

/// <summary>
/// One of the team's players on the roster's day (S09 D10): the membership's number and position are the entry's
/// defaults; <c>entryId</c> is their active entry on this roster, if any.
/// </summary>
public sealed record RosterCandidateResponse(
    [property: PersonalData(PersonalDataClass.Public)] RosterPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] Guid MembershipId,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Internal)] string? Position,
    [property: PersonalData(PersonalDataClass.Internal)] bool IsLoan,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? EntryId);

/// <summary><c>GET …/rosters/{rosterId}/candidates</c>: the roster's day and the team's players on it, by shirt number.</summary>
public sealed record RosterCandidateListResponse(
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly OnDate,
    IReadOnlyList<RosterCandidateResponse> Items);

/// <summary>The entry wearing a refused number (<c>ROSTER_SHIRT_NUMBER_TAKEN</c>), or the roster holding a refused person.</summary>
public sealed record RosterHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid RosterId,
    [property: PersonalData(PersonalDataClass.Public)] Guid? EntryId,
    [property: PersonalData(PersonalDataClass.Public)] string Name);

/// <summary>
/// The Problem Details of a refused entry change, for the OpenAPI document and the generated client: <c>heldBy</c> is
/// present with <c>ROSTER_SHIRT_NUMBER_TAKEN</c> (the entry and the person's name) and
/// <c>ROSTER_PERSON_ON_ANOTHER_ROSTER</c> (the other roster and its team's name).
/// </summary>
public sealed class RosterConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public RosterHolderResponse? HeldBy { get; init; }
}
