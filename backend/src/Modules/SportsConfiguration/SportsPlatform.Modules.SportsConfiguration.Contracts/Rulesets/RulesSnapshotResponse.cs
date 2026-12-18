using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

/// <summary>
/// An effective-rules snapshot in the API's names (docs/domain/rulesets.md): the exact sport definition, format and
/// template versions, the format's parameters with the defaults filled in, the rules and the snapshot's <c>hash</c>.
/// The hash is of the snapshot's canonical JSON (snake_case, RFC 8785), which an edition stores (S09); this answer
/// carries the same content in camelCase. In Contracts so every module that shows a snapshot (the preview, an edition's
/// rules versions, S09-T2c) answers it in one shape.
/// </summary>
public sealed record RulesSnapshotResponse(
    RulesSnapshotSportResponse Sport,
    RulesSnapshotFormatResponse Format,
    RulesSnapshotTemplateResponse Template,
    RulesetValuesResponse Values,
    string Hash)
{
    public static RulesSnapshotResponse From(RulesSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new(
            new(snapshot.Sport.Variant, snapshot.Sport.Version, snapshot.Sport.Hash),
            new(snapshot.Format.Code, snapshot.Format.Version, snapshot.Format.Parameters
                .OrderBy(parameter => parameter.Key, StringComparer.Ordinal)
                .ToDictionary(parameter => parameter.Key, parameter => parameter.Value, StringComparer.Ordinal)),
            new(snapshot.Template.Code, snapshot.Template.Version),
            RulesetValuesResponse.From(snapshot.Values),
            snapshot.Hash);
    }
}

/// <summary>The sport definition the template pins, with its content hash.</summary>
public sealed record RulesSnapshotSportResponse(string Variant, int Version, string Hash);

/// <summary>The format at its exact version, with every parameter (the ones sent and the defaults) by code.</summary>
public sealed record RulesSnapshotFormatResponse(string Code, int Version, IReadOnlyDictionary<string, ParameterValue> Parameters);

public sealed record RulesSnapshotTemplateResponse(string Code, int Version);

/// <summary>The template's rules, laid out as docs/domain/rulesets.md's snapshot.</summary>
public sealed record RulesetValuesResponse(
    RulesetContestResponse Contest,
    RulesetLineupResponse Lineup,
    RulesetSubstitutionsResponse Substitutions,
    RulesetRosterResponse Roster,
    RulesetStandingsResponse Standings,
    RulesetOperationsResponse Operations,
    RulesetEligibilityResponse Eligibility)
{
    public static RulesetValuesResponse From(RulesetValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var (contest, lineup, substitutions, roster, standings, operations, eligibility) =
            (values.Contest, values.Lineup, values.Substitutions, values.Roster, values.Standings, values.Operations, values.Eligibility);
        var points = standings.Points;
        return new RulesetValuesResponse(
            new RulesetContestResponse(contest.PeriodSeconds, contest.TieResolution, contest.ExtraPeriodSequence, contest.CoverageDefault),
            new RulesetLineupResponse(
                lineup.Starters,
                lineup.BenchMax,
                lineup.RequiresApproval,
                lineup.Positions.ToDictionary(position => position.Key, position => new CountRangeResponse(position.Value.Min, position.Value.Max), StringComparer.Ordinal)),
            new RulesetSubstitutionsResponse(substitutions.Max, substitutions.Windows, substitutions.ExtraInExtraTime),
            new RulesetRosterResponse(roster.Min, roster.Max, roster.RequiresApproval, roster.LockPolicy),
            new RulesetStandingsResponse(
                new StandingsPointsResponse(points.Win, points.Draw, points.Loss, points.NoResult, points.ForfeitWin, points.ForfeitLoss),
                new ForfeitScoreResponse(standings.ForfeitScore.Scored, standings.ForfeitScore.Conceded),
                standings.Tiebreakers,
                standings.HeadToHeadReapply),
            new RulesetOperationsResponse(operations.Readiness, operations.OfficialsMinimum, operations.ScorerCorrectionWindowMinutes, operations.StartingSoonMinutes),
            new RulesetEligibilityResponse(eligibility.MembershipRequired, eligibility.MinAge, eligibility.MaxAge, eligibility.AgeReferenceDate, eligibility.MinorConsentRequired));
    }
}

/// <summary><c>periodSeconds</c> is keyed by the definition's period codes.</summary>
public sealed record RulesetContestResponse(
    IReadOnlyDictionary<string, int> PeriodSeconds,
    string TieResolution,
    IReadOnlyList<string> ExtraPeriodSequence,
    CoverageLevel CoverageDefault);

/// <summary><c>positions</c> is keyed by a position code or group of the definition.</summary>
public sealed record RulesetLineupResponse(int Starters, int BenchMax, bool RequiresApproval, IReadOnlyDictionary<string, CountRangeResponse> Positions);

public sealed record CountRangeResponse(int Min, int Max);

public sealed record RulesetSubstitutionsResponse(int Max, int Windows, int ExtraInExtraTime);

public sealed record RulesetRosterResponse(int Min, int Max, bool RequiresApproval, RosterLockPolicy LockPolicy);

/// <summary><c>tiebreakers</c> in the order they apply; <c>headToHeadReapply</c> is the file's <c>h2h_reapply</c>.</summary>
public sealed record RulesetStandingsResponse(
    StandingsPointsResponse Points,
    ForfeitScoreResponse ForfeitScore,
    IReadOnlyList<string> Tiebreakers,
    bool HeadToHeadReapply);

public sealed record StandingsPointsResponse(int Win, int Draw, int Loss, int NoResult, int ForfeitWin, int ForfeitLoss);

/// <summary>The score recorded for a forfeit (the file's <c>for</c> and <c>against</c>).</summary>
public sealed record ForfeitScoreResponse(int Scored, int Conceded);

/// <summary><c>officialsMinimum</c> is keyed by the definition's official role codes.</summary>
public sealed record RulesetOperationsResponse(
    IReadOnlyList<ReadinessCheck> Readiness,
    IReadOnlyDictionary<string, int> OfficialsMinimum,
    int ScorerCorrectionWindowMinutes,
    int StartingSoonMinutes);

/// <summary>Ages in whole years on <c>ageReferenceDate</c>; null means no limit.</summary>
public sealed record RulesetEligibilityResponse(
    bool MembershipRequired,
    int? MinAge,
    int? MaxAge,
    DateOnly? AgeReferenceDate,
    MinorConsentRequirement MinorConsentRequired);
