using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;

/// <summary>
/// Published fixtures (S10 D21). Asked for by day, <c>day</c> says which one and the page holds all of it; asked for by
/// edition or team, <c>day</c> is null and <c>page</c> leads to the rest.
/// </summary>
public sealed record ListPublicFixturesResponse(
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureDayResponse? Day,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PublicFixtureResponse> Items,
    [property: PersonalData(PersonalDataClass.Public)] PublicPageInfo Page);

/// <summary>The day read, and the nearest days before and after it that have fixtures (null without one).</summary>
public sealed record PublicFixtureDayResponse(
    [property: PersonalData(PersonalDataClass.Public)] DateOnly Date,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? PreviousDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? NextDate);

/// <summary>
/// A published fixture: its <c>PUBLIC</c> fields only (D22). <c>localDate</c> is its day in <c>timeZone</c>. A postponed one
/// has no <c>startsAt</c>; it stays on the last day it had, and <c>previousStartsAt</c> is when it was to start.
/// <c>rescheduled</c> says it was moved since it was published, with <c>previousStartsAt</c> when its time changed.
/// <c>startingSoon</c>: it hasn't started and does so within the tenant's window (S11 D23), as of the answer.
/// </summary>
public sealed record PublicFixtureResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureCompetitionResponse Competition,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Public)] string StageCode,
    [property: PersonalData(PersonalDataClass.Public)] string RoundCode,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly LocalDate,
    [property: PersonalData(PersonalDataClass.Public)] DateTimeOffset? StartsAt,
    [property: PersonalData(PersonalDataClass.Public)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Public)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Public)] bool StartingSoon,
    [property: PersonalData(PersonalDataClass.Public)] bool Rescheduled,
    [property: PersonalData(PersonalDataClass.Public)] DateTimeOffset? PreviousStartsAt,
    [property: PersonalData(PersonalDataClass.Public)] string? PublicNote);

public sealed record PublicFixtureCompetitionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] string Variant);

public sealed record PublicFixtureEditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug);

/// <summary>A side: a team, or the pairing whose winner or loser takes the place.</summary>
public sealed record PublicFixtureSideResponse(
    [property: PersonalData(PersonalDataClass.Public)] ParticipantKind Kind,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Public)] string? SourcePairingCode);

/// <summary>A team, named as on the fixture's day. <c>slug</c> is null once it is archived: it has no public page.</summary>
public sealed record PublicFixtureTeamResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Slug,
    [property: PersonalData(PersonalDataClass.Public)] PublicFixtureBadgeResponse? Badge);

/// <summary>A team's badge: the paths of its two variants on the public asset route.</summary>
public sealed record PublicFixtureBadgeResponse(
    [property: PersonalData(PersonalDataClass.Public)] string ThumbnailUrl,
    [property: PersonalData(PersonalDataClass.Public)] string MediumUrl);

/// <summary>The venue as it is now. <c>slug</c> is null once it is archived: it has no public page.</summary>
public sealed record PublicFixtureVenueResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? Slug,
    [property: PersonalData(PersonalDataClass.Public)] string City);
