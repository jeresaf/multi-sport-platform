using Microsoft.AspNetCore.Http;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// A fixture as the admin reads show it (S10 D19). <c>structureChanged</c>: it isn't of the edition's published structure
/// (another draw since, or none published now). <c>entrantRemoved</c>: a side's entrant is no longer one.
/// </summary>
public sealed record FixtureResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] ContestSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureStageResponse Stage,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureRoundResponse Round,
    [property: PersonalData(PersonalDataClass.Internal)] string? PairingCode,
    [property: PersonalData(PersonalDataClass.Internal)] int Sequence,
    [property: PersonalData(PersonalDataClass.Internal)] FixturePublication Publication,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse? Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] bool StructureChanged,
    [property: PersonalData(PersonalDataClass.Internal)] bool EntrantRemoved,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>The stage a fixture or round belongs to: its place in the structure, from 1, and its code.</summary>
public sealed record FixtureStageResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] int Position,
    [property: PersonalData(PersonalDataClass.Internal)] string Code);

/// <summary>The round of its stage: its number in playing order and its code.</summary>
public sealed record FixtureRoundResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] int Number,
    [property: PersonalData(PersonalDataClass.Internal)] string Code);

/// <summary>
/// A side: an entrant with its registration and team (<c>removed</c> when its registration is no longer approved), or the
/// pairing whose winner or loser takes it.
/// </summary>
public sealed record FixtureSideResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ParticipantKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? RegistrationId,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] bool Removed,
    [property: PersonalData(PersonalDataClass.Internal)] string? SourcePairingCode);

/// <summary>
/// When a fixture is planned: the instant it starts, its day and time (<c>HH:mm</c>) by the clocks of <c>timeZone</c>, and
/// when it should be over by the edition's rules (S10 D9). Null while it has no date.
/// </summary>
public sealed record FixtureScheduleResponse(
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset StartsAt,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly LocalDate,
    [property: PersonalData(PersonalDataClass.Internal)] string LocalTime,
    [property: PersonalData(PersonalDataClass.Internal)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset PlannedEndAt);

/// <summary>The venue as it is now: it can have closed since it was chosen.</summary>
public sealed record FixtureVenueResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string City,
    [property: PersonalData(PersonalDataClass.Public)] VenueStatus Status);

/// <summary>A team, named as it was on the fixture's day, or as it is today without one.</summary>
public sealed record FixtureTeamResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Code);
