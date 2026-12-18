using System.Text.Json;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.SportsConfiguration.Features.Rulesets;

/// <summary>
/// <see cref="IRulesetJsonResolver"/>: resolves a template at a version (the latest by default) with a format and changes
/// as sent (S05 D16, S09 D5). Nothing is stored. A value that isn't a whole number, true or false, a code, a list of codes,
/// a day or null is a problem on its own field, beside the resolver's problems for the values that read:
/// <c>RULESET_PARAMETER_UNKNOWN</c> when the template has no such editable path (as the resolver would answer for a value
/// that reads), otherwise as a value of the wrong type.
/// </summary>
public sealed class RulesetJsonResolver(IRulesetResolver resolver, IRulesetTemplates templates) : IRulesetJsonResolver
{
    private const string _expected = "must be a whole number, true or false, a code, a list of codes, a day (2027-01-01) or null";

    public async Task<RulesetResolution> ResolveAsync(RulesetJsonRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var code = request.TemplateCode;
        var version = request.TemplateVersion;

        List<RulesetProblem> problems = [];
        var parameters = Read(request.Parameters, "format.parameters.", _ => (SportsConfigurationErrors.FormatParameterInvalid, null), problems);

        // Only when an override doesn't read: the resolver loads the template itself (and answers a missing one).
        var editable = request.Overrides?.Values.Any(value => TryRead(value) is null) == true
            ? (await templates.GetAsync(code, version, cancellationToken))?.Editable
            : null;
        var overrides = Read(
            request.Overrides,
            "overrides.",
            path => editable is not null && !editable.ContainsKey(path)
                ? (SportsConfigurationErrors.RulesetParameterUnknown, $"{code} has no parameter {path} a competition may change")
                : (SportsConfigurationErrors.RulesetParameterOutOfRange, null),
            problems);

        var resolution = await resolver.ResolveAsync(
            new RulesetResolutionRequest(code, version, new RulesetFormatSelection(request.FormatCode, request.FormatVersion, parameters), overrides),
            cancellationToken);
        return problems.Count == 0 ? resolution : RulesetResolution.Failure([.. problems, .. resolution.Problems]);
    }

    // problemFor gives a key's error, and its message when it isn't the wrong shape.
    private static Dictionary<string, ParameterValue> Read(
        IReadOnlyDictionary<string, JsonElement>? values,
        string fieldPrefix,
        Func<string, (Error Error, string? Message)> problemFor,
        List<RulesetProblem> problems)
    {
        var read = new Dictionary<string, ParameterValue>(StringComparer.Ordinal);
        foreach (var (key, element) in values ?? new Dictionary<string, JsonElement>())
        {
            if (TryRead(element) is { } value)
            {
                read[key] = value;
            }
            else
            {
                var (error, message) = problemFor(key);
                problems.Add(new(fieldPrefix + key, error, message ?? $"{key} {_expected}"));
            }
        }

        return read;
    }

    private static ParameterValue? TryRead(JsonElement element)
    {
        try
        {
            return element.Deserialize<ParameterValue>();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
