using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.PublicCompetitions;

/// <summary>A competition's logo as the public reads link it: the paths of its two variants on the public asset route.</summary>
public sealed record PublicCompetitionLogoResponse(
    [property: PersonalData(PersonalDataClass.Public)] string ThumbnailUrl,
    [property: PersonalData(PersonalDataClass.Public)] string MediumUrl);

/// <summary>A competition in the public list (S10 D21): its <c>PUBLIC</c> fields only (S09 D19).</summary>
public sealed record PublicCompetitionListItem(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] PublicCompetitionLogoResponse? Logo);

// The cursor carries only a sort key built from the public name and an ID. A plain comment: a summary would reach OpenAPI.
public sealed record ListPublicCompetitionsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PublicCompetitionListItem> Items,
    [property: PersonalData(PersonalDataClass.Public)] PublicPageInfo Page);

/// <summary>A public edition of a competition: never one that is, or was only ever, a draft.</summary>
public sealed record PublicEditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status);

/// <summary>A competition on the public site, with its public editions, the latest start first.</summary>
public sealed record PublicCompetitionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] PublicCompetitionLogoResponse? Logo,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PublicEditionResponse> Editions);
