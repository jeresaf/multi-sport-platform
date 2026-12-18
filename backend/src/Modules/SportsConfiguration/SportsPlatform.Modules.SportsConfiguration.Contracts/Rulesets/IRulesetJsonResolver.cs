using System.Text.Json;

namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

/// <summary>
/// Resolves a ruleset request as a client sent it (S09 D5): the format's parameters and the overrides still JSON, so a
/// value that doesn't read (<c>1.5</c>, an object, a <c>null</c> where none fits) is a problem on its own field beside the
/// resolver's problems, not an unreadable body. The preview (<c>POST /ruleset-templates/{code}/preview</c>) and the
/// edition's rules (Competitions) go through it, so one request gives one snapshot and one hash in both. Problem fields
/// are as <see cref="RulesetProblem"/> names them (<c>format.parameters.cycles</c>, <c>overrides.roster.min</c>,
/// <c>template</c>); the caller prefixes them with where the request sits in its own body.
/// </summary>
public interface IRulesetJsonResolver
{
    /// <summary>The snapshot, or every problem with the field it names.</summary>
    Task<RulesetResolution> ResolveAsync(RulesetJsonRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// A template (its latest version when <see cref="TemplateVersion"/> is null), one of its formats (the latest version
/// when <see cref="FormatVersion"/> is null) with its parameters by code, and the overrides keyed by the template's
/// editable paths, the values as sent.
/// </summary>
public sealed record RulesetJsonRequest(
    string TemplateCode,
    int? TemplateVersion,
    string FormatCode,
    int? FormatVersion,
    IReadOnlyDictionary<string, JsonElement>? Parameters,
    IReadOnlyDictionary<string, JsonElement>? Overrides);
