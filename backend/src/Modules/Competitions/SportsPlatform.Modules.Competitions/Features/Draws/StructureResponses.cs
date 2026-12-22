using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// An edition's structure (<c>GET …/structure</c>, S09 D13, D18): its status; while <c>DRAFT</c>, whether the draw is stale
/// and why; the current draw; and its stages, rounds and pairings with the entrants named as on the edition's start.
/// <c>NONE</c> has no draw and no stages. The structure is what the public pages show once published (D19); the draw's
/// seed and inputs are <c>INTERNAL</c>.
/// </summary>
public sealed record StructureResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid EditionId,
    [property: PersonalData(PersonalDataClass.Public)] StructureStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool Stale,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<StaleReason> StaleReasons,
    [property: PersonalData(PersonalDataClass.Internal)] DrawResponse? Draw,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<StageResponse> Stages);

/// <summary>
/// A draw: what the generator was given (the entrants as registration IDs in order, a null for a bye; every parameter;
/// the seed, as a string since a 64-bit number doesn't fit a JSON number safely; the format) and its
/// <c>outputHash</c>, an override's reason, who drew it and when. <c>current</c> says whether it is the structure.
/// </summary>
public sealed record DrawResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] DrawKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] string? Seeding,
    [property: PersonalData(PersonalDataClass.Internal)] string Seed,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<Guid?> Entrants,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyDictionary<string, ParameterValue> Parameters,
    [property: PersonalData(PersonalDataClass.Internal)] string FormatCode,
    [property: PersonalData(PersonalDataClass.Internal)] int FormatVersion,
    [property: PersonalData(PersonalDataClass.Internal)] string OutputHash,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] Guid DrawnBy,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset DrawnAt,
    [property: PersonalData(PersonalDataClass.Internal)] bool Current);

/// <summary>An edition's draws (<c>GET …/draws</c>), newest first.</summary>
public sealed record DrawListResponse(IReadOnlyList<DrawResponse> Items);

/// <summary>A stage with its rounds in playing order.</summary>
public sealed record StageResponse(
    [property: PersonalData(PersonalDataClass.Public)] string Code,
    [property: PersonalData(PersonalDataClass.Public)] StageType Type,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<RoundResponse> Rounds);

/// <summary>A round: its number, code (<c>ROUND_3</c>, <c>SEMI_FINALS</c>), a knockout round's places left, and its pairings.</summary>
public sealed record RoundResponse(
    [property: PersonalData(PersonalDataClass.Public)] int Number,
    [property: PersonalData(PersonalDataClass.Public)] string Code,
    [property: PersonalData(PersonalDataClass.Public)] int? BracketPlaces,
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PairingResponse> Pairings);

/// <summary>A pairing (<c>ROUND_3_2</c>) with its home and away sides; a bye pairing makes no contest.</summary>
public sealed record PairingResponse(
    [property: PersonalData(PersonalDataClass.Public)] string Code,
    [property: PersonalData(PersonalDataClass.Public)] PairingSideResponse Home,
    [property: PersonalData(PersonalDataClass.Public)] PairingSideResponse Away,
    [property: PersonalData(PersonalDataClass.Public)] bool Bye);

/// <summary>
/// A side: an entrant (<c>entrant</c>: its registration and team), the winner or loser of an earlier pairing
/// (<c>pairing</c>: that pairing's code), or a bye (neither).
/// </summary>
public sealed record PairingSideResponse(
    [property: PersonalData(PersonalDataClass.Public)] PairingSideKind Kind,
    [property: PersonalData(PersonalDataClass.Public)] DrawEntrantResponse? Entrant,
    [property: PersonalData(PersonalDataClass.Public)] string? Pairing);

/// <summary>
/// An entrant in a pairing: its registration, the registration's status now (<c>WITHDRAWN</c> or <c>DISQUALIFIED</c> for an
/// entrant removed after the draw: a published structure keeps it, D8) and its team as named on the edition's start.
/// </summary>
public sealed record DrawEntrantResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid RegistrationId,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationStatus Status,
    [property: PersonalData(PersonalDataClass.Public)] RegistrationTeamResponse Team);

/// <summary><c>STAGE_DRAW_STALE</c> (S09 D13): why the draft structure's draw no longer matches the edition.</summary>
public sealed class StructureStaleProblem : ProblemDetails
{
    public const string ReasonsExtension = "staleReasons";

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<StaleReason>? StaleReasons { get; init; }
}
