using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// An edition as the admin reads it (S09 D18). The label, slug, dates and status are fields the public pages may show
/// (D19); the entry mode, the rules and the version are <c>INTERNAL</c>, so a public read must not reuse this DTO whole.
/// <see cref="Rules"/> is what the edition asked the resolver, with the versions it pinned, in the request's shape (so a
/// read can be sent back as an update), and the snapshot's hash. The checklist's facts (entrants, rosters, structure)
/// come with the tasks that build them.
/// </summary>
public sealed record EditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid CompetitionId,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationOpensOn,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationClosesOn,
    [property: PersonalData(PersonalDataClass.Internal)] EditionEntryMode EntryMode,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] EditionRulesResponse Rules,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>The rules an edition asked for (S09 D5): the template and format at the versions used, the format's parameters and the overrides as sent, and the snapshot's hash.</summary>
public sealed record EditionRulesResponse(
    EditionTemplateResponse Template,
    EditionFormatResponse Format,
    IReadOnlyDictionary<string, ParameterValue> Overrides,
    string Hash);

public sealed record EditionTemplateResponse(string Code, int Version);

public sealed record EditionFormatResponse(string Code, int Version, IReadOnlyDictionary<string, ParameterValue> Parameters);

/// <summary>An edition in its competition's list (S09 D18): what the competition page shows of it.</summary>
public sealed record EditionSummaryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Internal)] EditionEntryMode EntryMode,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status);

/// <summary>The edition that already has a label (<c>heldBy</c> with <c>EDITION_LABEL_TAKEN</c>).</summary>
public sealed record EditionHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label);

/// <summary>
/// The Problem Details of a create or update refused with <c>409</c>, for the OpenAPI document and the generated client:
/// <c>heldBy</c> is present only with <c>EDITION_LABEL_TAKEN</c>.
/// </summary>
public sealed class EditionConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public EditionHolderResponse? HeldBy { get; init; }
}
