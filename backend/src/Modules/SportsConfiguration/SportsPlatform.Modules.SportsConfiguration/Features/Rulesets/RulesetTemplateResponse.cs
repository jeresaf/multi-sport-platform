using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Definitions;

namespace SportsPlatform.Modules.SportsConfiguration.Features.Rulesets;

/// <summary>
/// A published ruleset template as the API shows it (docs/domain/rulesets.md): camelCase names, UPPER_SNAKE values, with
/// its version's hash and publication time. <c>parameters</c> are keyed by their dotted path into the rules as the files
/// write it (<c>standings.points.win</c>, <c>contest.period_seconds.FIRST_HALF</c>); maps keyed by codes keep the codes.
/// <c>tiebreakers</c> describes every tiebreaker the template lists or allows, in the catalogue's order.
/// </summary>
public sealed record RulesetTemplateResponse(
    string Code,
    int Version,
    string Name,
    string? Description,
    int SchemaVersion,
    string ContentHash,
    DateTimeOffset PublishedAt,
    RulesetSportResponse Sport,
    IReadOnlyList<string> Formats,
    IReadOnlyDictionary<string, RulesetParameterResponse> Parameters,
    RulesetValuesResponse Values,
    IReadOnlyList<TiebreakerResponse> Tiebreakers)
{
    public static RulesetTemplateResponse From(RulesetTemplate template, IReadOnlyList<TiebreakerDefinition> catalogue)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(catalogue);
        var used = template.Values.Standings.Tiebreakers
            .Concat(template.Editable.GetValueOrDefault(RulesetValueChecks.StandingsTiebreakersPath)?.Values ?? [])
            .ToHashSet(StringComparer.Ordinal);
        return new RulesetTemplateResponse(
            template.Code,
            template.Version,
            template.Name,
            template.Description,
            template.SchemaVersion,
            template.ContentHash,
            template.PublishedAt,
            new RulesetSportResponse(template.Sport.Variant, template.Sport.Version),
            template.Formats,
            template.Editable.ToDictionary(parameter => parameter.Key, parameter => RulesetParameterResponse.From(parameter.Value), StringComparer.Ordinal),
            RulesetValuesResponse.From(template.Values),
            [.. catalogue.Where(tiebreaker => used.Contains(tiebreaker.Code)).Select(tiebreaker => new TiebreakerResponse(tiebreaker.Code, tiebreaker.Label, tiebreaker.Description))]);
    }
}

/// <summary>The sport definition the template is written for, at the exact version.</summary>
public sealed record RulesetSportResponse(string Variant, int Version);

/// <summary>A tiebreaker of the catalogue.</summary>
public sealed record TiebreakerResponse(string Code, string Label, string Description);

/// <summary>
/// A parameter a competition may change: <c>min</c> and <c>max</c> for a number; <c>values</c> for a choice or a list
/// (the codes a list may hold, each once, in any order); empty otherwise. A <c>nullable</c> number or day may also be
/// <c>null</c> (no limit, no day). <c>default</c> is the template's value (a day as <c>2027-01-01</c>; <c>null</c> only
/// when nullable).
/// </summary>
public sealed record RulesetParameterResponse(
    RulesetParameterType Type,
    string Label,
    string? Description,
    int? Min,
    int? Max,
    IReadOnlyList<string> Values,
    bool Nullable,
    ParameterValue Default)
{
    public static RulesetParameterResponse From(ParameterDefinition parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        var type = parameter.Type switch
        {
            ParameterType.Number => RulesetParameterType.Number,
            ParameterType.Flag => RulesetParameterType.Flag,
            ParameterType.Choice => RulesetParameterType.Choice,
            ParameterType.List => RulesetParameterType.List,
            ParameterType.Date => RulesetParameterType.Date,
            _ => throw new InvalidOperationException($"Unknown parameter type {parameter.Type}."),
        };
        return new RulesetParameterResponse(type, parameter.Label, parameter.Description, parameter.Min, parameter.Max, parameter.Values, parameter.Nullable, parameter.Default);
    }
}

/// <summary>A template parameter's type in the API; the files write <c>enum</c>, <c>date</c>, <c>bool</c>, <c>list</c>, <c>int</c>.</summary>
public enum RulesetParameterType
{
    Choice,
    Date,
    Flag,
    List,
    Number,
}
