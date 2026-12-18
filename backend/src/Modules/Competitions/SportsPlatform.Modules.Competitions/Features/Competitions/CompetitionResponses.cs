using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Registry.Contracts.Organisations;

namespace SportsPlatform.Modules.Competitions.Features.Competitions;

/// <summary>
/// A competition as the admin reads it (S09 D18). The name, short name, slug, variant, governing organisation and status
/// are fields the public pages may show (D19); the description, the logo's signed URLs and the version are
/// <c>INTERNAL</c>, so a public read must not reuse this DTO whole. The governing organisation is a summary of the
/// tenant's record, whatever its status now (null without one). A new or removed logo moves the version. The editions
/// are every edition of the competition, the latest start first (S09 D18); a change to an edition doesn't move the
/// competition's version.
/// </summary>
public sealed record CompetitionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] GoverningOrganisationResponse? GoverningOrganisation,
    [property: PersonalData(PersonalDataClass.Internal)] string? Description,
    [property: PersonalData(PersonalDataClass.Public)] CompetitionStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] CompetitionImageResponse? Logo,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<EditionSummaryResponse> Editions,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>The organisation that governs a competition (S09 D2), as Registry names it, whatever its status now.</summary>
public sealed record GoverningOrganisationResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string DisplayName,
    [property: PersonalData(PersonalDataClass.Public)] OrganisationStatus Status);

/// <summary>The competition that already has a name (<c>heldBy</c> with <c>COMPETITION_NAME_TAKEN</c>).</summary>
public sealed record CompetitionHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name);

/// <summary>
/// The Problem Details of a create, update or unarchive refused with <c>409</c>, for the OpenAPI document and the
/// generated client: <c>heldBy</c> is present only with <c>COMPETITION_NAME_TAKEN</c>.
/// </summary>
public sealed class CompetitionConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public CompetitionHolderResponse? HeldBy { get; init; }
}
