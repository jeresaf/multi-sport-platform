using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Registrations;

/// <summary>
/// A registration as the admin reads it (S09 D18), with its team named as it was on the edition's start. The team and
/// the status are what the public pages may show of an entrant (D19); the rest is <c>INTERNAL</c>. <see cref="History"/>
/// is the status history, oldest first (empty in a list).
/// </summary>
public sealed record RegistrationResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid EditionId,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? SubmittedAt,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? DecidedAt,
    [property: PersonalData(PersonalDataClass.Internal)] string? DecisionReason,
    [property: PersonalData(PersonalDataClass.Internal)] string? Note,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<RegistrationStatusChangeResponse> History,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>
/// The registered team as Registry names it on the edition's start date (S07 D8): its name, short name and code then,
/// and its status now.
/// </summary>
public sealed record RegistrationTeamResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Code,
    [property: PersonalData(PersonalDataClass.Internal)] TeamStatus Status);

/// <summary>One row of a registration's status history; <c>fromStatus</c> is null on the first.</summary>
public sealed record RegistrationStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationStatus? FromStatus,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationStatus ToStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>An edition's registrations (<c>GET …/registrations</c>), oldest first.</summary>
public sealed record RegistrationListResponse(IReadOnlyList<RegistrationResponse> Items);

/// <summary>The registration that holds a team's place (<c>current</c> with <c>REGISTRATION_EXISTS</c>).</summary>
public sealed record RegistrationHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationStatus Status);

/// <summary>
/// The Problem Details of a direct entry refused with <c>409</c>, for the OpenAPI document and the generated client:
/// <c>current</c> is present only with <c>REGISTRATION_EXISTS</c>.
/// </summary>
public sealed class RegistrationConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public RegistrationHolderResponse? Current { get; init; }
}
