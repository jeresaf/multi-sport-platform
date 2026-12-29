using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;

/// <summary>A contest's readiness (S11 D10). <c>ready</c> is true when no check is <c>FAILED</c>; it says nothing of the contest's day.</summary>
public sealed record ContestReadinessResponse(
    [property: PersonalData(PersonalDataClass.Internal)] bool Ready,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<ContestCheckResponse> Checks)
{
    public static ContestReadinessResponse Of(IReadOnlyList<ContestCheckResponse> checks) =>
        new(checks.All(c => c.Status != ContestCheckStatus.Failed), checks);
}

public enum ContestCheckStatus
{
    Passed,
    Overridden,
    Failed,
}

/// <summary>
/// A check: <c>problems</c> says what is missing, empty when it <c>PASSED</c>. <c>override</c> is the one recorded for the
/// current schedule, kept even if the check has passed since.
/// </summary>
public sealed record ContestCheckResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ContestCheck Check,
    [property: PersonalData(PersonalDataClass.Internal)] ContestCheckStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool Overridable,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<ReadinessProblem> Problems,
    [property: PersonalData(PersonalDataClass.Internal)] ReadinessOverrideResponse? Override);

public sealed record ReadinessOverrideResponse(
    [property: PersonalData(PersonalDataClass.Internal)] string Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

public enum ReadinessProblemCode
{
    SideUndecided,
    EntrantRemoved,
    EditionNotInProgress,
    LineupMissing,
    LineupNotApproved,
    LineupInvalid,
    OfficialsTooFew,
    VenueMissing,
    VenueClosed,
}

/// <summary>
/// One thing missing: of which <c>side</c>, or in which official <c>role</c> with how many there are (<c>count</c>) of how many
/// (<c>min</c>). <c>lineupProblems</c> are those of an approved lineup that is no longer valid.
/// </summary>
public sealed record ReadinessProblem(
    [property: PersonalData(PersonalDataClass.Internal)] ReadinessProblemCode Code,
    [property: PersonalData(PersonalDataClass.Internal)] ContestSide? Side = null,
    [property: PersonalData(PersonalDataClass.Internal)] string? Role = null,
    [property: PersonalData(PersonalDataClass.Internal)] int? Count = null,
    [property: PersonalData(PersonalDataClass.Internal)] int? Min = null,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupProblem>? LineupProblems = null);
