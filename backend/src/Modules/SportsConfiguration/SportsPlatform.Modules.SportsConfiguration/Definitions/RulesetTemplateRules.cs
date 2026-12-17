using System.Text.Json;
using System.Text.Json.Nodes;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.SportsConfiguration.Definitions;

/// <summary>
/// The rules JSON Schema can't express for a ruleset template (S05 D3, D11): the sport definition at the pinned version
/// exists; every format exists and pairs the sport's contest shape; each editable parameter names a value of its type
/// (or null, when the parameter is nullable), with bounds in order that hold the value, and allowed codes the sport, the
/// catalogue and the consent rules know; and the values keep <see cref="RulesetValueChecks"/>. Runs only on a file whose shape is valid.
/// </summary>
internal sealed class RulesetTemplateRules
{
    private readonly string _file;
    private readonly JsonObject _root;
    private readonly RulesetReferences _references;
    private readonly List<DefinitionProblem> _problems = [];

    private RulesetTemplateRules(string file, JsonObject root, RulesetReferences references)
    {
        _file = file;
        _root = root;
        _references = references;
    }

    public static IReadOnlyList<DefinitionProblem> Check(string file, JsonObject root, RulesetReferences references)
    {
        var rules = new RulesetTemplateRules(file, root, references);
        rules.Run();
        return rules._problems;
    }

    private void Run()
    {
        var reference = _root["sport"]!;
        var (variant, version) = (Text(reference["variant"]), (int)Number(reference["version"]));
        var sport = _references.Sport(variant, version);
        if (sport is null)
        {
            Problem("$.sport", $"no sport definition {variant}@{version}");
        }

        var formats = _root["formats"]!.AsArray();
        for (var index = 0; index < formats.Count; index++)
        {
            var code = Text(formats[index]);
            var format = _references.Format(code);
            if (format is null)
            {
                Problem($"$.formats[{index}]", $"unknown format \"{code}\"");
            }
            else if (sport is not null && !format.CompatibleShapes.Contains(sport.Shape))
            {
                Problem($"$.formats[{index}]", $"format {code} doesn't take {RulesetValueChecks.Upper(sport.Shape)} contests");
            }
        }

        var values = _root["values"]!;
        foreach (var (path, parameter) in _root["editable"]!.AsObject())
        {
            Editable(path, parameter!.AsObject(), values, sport);
        }

        if (sport is not null)
        {
            foreach (var problem in RulesetValueChecks.Check(RulesetTemplateContent.ReadValues(values), sport, _references.Tiebreaker))
            {
                Problem($"$.values.{problem.Path}", problem.Message);
            }
        }
    }

    private void Editable(string path, JsonObject parameter, JsonNode values, SportDefinition? sport)
    {
        var at = $"$.editable.{path}";
        if (!RulesetTemplateContent.TryGetValue(values, path, out var value))
        {
            Problem(at, $"no value at values.{path}");
            return;
        }

        var type = Text(parameter["type"]);
        var nullable = parameter["nullable"]?.GetValue<bool>() == true;
        if (value is null && !nullable)
        {
            Problem(at, $"the value at values.{path} is null, and the parameter isn't nullable");
            return;
        }

        if (value is not null && !Fits(type, value))
        {
            Problem(at, $"the value at values.{path} is not {(type is "int" or "enum" ? "an" : "a")} {type}");
            return;
        }

        if (nullable && value is not null && !NullAllowed(path))
        {
            Problem($"{at}.nullable", $"values.{path} can't be null");
            return;
        }

        switch (type)
        {
            case "int":
                var (min, max) = (Number(parameter["min"]), Number(parameter["max"]));
                if (max < min)
                {
                    Problem($"{at}.max", $"{max} is below min ({min})");
                }
                else if (value is not null && Number(value) is var number && (number < min || number > max))
                {
                    Problem(at, $"the value at values.{path} ({number}) is outside {min}..{max}");
                }

                break;
            case "enum" or "list":
                var allowed = parameter["values"]!.AsArray().Select(Text).ToList();
                IEnumerable<string> current = type == "enum" ? [Text(value)] : value!.AsArray().Select(Text);
                foreach (var code in current.Where(code => !allowed.Contains(code, StringComparer.Ordinal)))
                {
                    Problem(at, $"the value at values.{path} has \"{code}\", which is not one of the values");
                }

                if (path is not (RulesetValueChecks.StandingsTiebreakersPath or RulesetValueChecks.TieResolutionPath
                    or RulesetValueChecks.CoverageDefaultPath or RulesetValueChecks.MinorConsentRequiredPath))
                {
                    Problem(at, $"values.{path} can't be a tenant's choice: only {RulesetValueChecks.StandingsTiebreakersPath}, " +
                        $"{RulesetValueChecks.TieResolutionPath}, {RulesetValueChecks.CoverageDefaultPath} and " +
                        $"{RulesetValueChecks.MinorConsentRequiredPath} are");
                }
                else if (sport is not null)
                {
                    AllowedCodes($"{at}.values", path, allowed, sport, values);
                }

                break;
        }
    }

    // Allowed codes a tenant could pick must be codes the sport supports, as the values' own are. Only paths whose codes
    // are checked here may be choices or lists: any other would let a tenant pick a code nothing checks.
    private void AllowedCodes(string at, string path, List<string> allowed, SportDefinition sport, JsonNode values)
    {
        foreach (var code in allowed)
        {
            var problem = path switch
            {
                RulesetValueChecks.StandingsTiebreakersPath => _references.Tiebreaker(code) switch
                {
                    null => $"unknown tiebreaker \"{code}\"",
                    { } tiebreaker when !tiebreaker.AppliesTo(sport.Sport) => $"tiebreaker \"{code}\" doesn't apply to {sport.Name}",
                    _ => null,
                },
                RulesetValueChecks.TieResolutionPath when !sport.Supports.TieResolutions.Contains(code, StringComparer.Ordinal) =>
                    $"the sport doesn't support \"{code}\"",
                RulesetValueChecks.TieResolutionPath => TieResolutionProblem(code, sport, values),
                RulesetValueChecks.CoverageDefaultPath when !sport.CoverageLevels.Any(level => RulesetValueChecks.Upper(level) == code) =>
                    $"the sport has no {code} coverage",
                RulesetValueChecks.MinorConsentRequiredPath when !RulesetValueChecks.MinorConsentCodes.Contains(code, StringComparer.Ordinal) =>
                    $"\"{code}\" is not a minors' consent rule ({string.Join(", ", RulesetValueChecks.MinorConsentCodes)})",
                _ => null,
            };
            if (problem is not null)
            {
                Problem(at, problem);
            }
        }
    }

    // A tenant can't change the extra periods, so a tie resolution they may pick must fit the template's own sequence.
    private string? TieResolutionProblem(string code, SportDefinition sport, JsonNode values)
    {
        var typed = RulesetTemplateContent.ReadValues(values);
        var chosen = typed with { Contest = typed.Contest with { TieResolution = code } };
        // Problems the template's own values have too (a broken sequence) are reported once, on the values.
        var own = RulesetValueChecks.Check(typed, sport, _references.Tiebreaker).ToHashSet();
        var problem = RulesetValueChecks.Check(chosen, sport, _references.Tiebreaker)
            .FirstOrDefault(found => found.Kind == RulesetValueProblemKind.TieResolution && !own.Contains(found));
        return problem is null ? null : $"\"{code}\" doesn't fit the template's extra periods: {problem.Message}";
    }

    // A nullable parameter must name a value the schema lets be null (an age limit, a day), or a tenant's null would only
    // fail when the resolver checks the merged values.
    private bool NullAllowed(string path)
    {
        var copy = _root.DeepClone().AsObject();
        var segments = path.Split('.');
        var node = copy["values"]!.AsObject();
        foreach (var segment in segments[..^1])
        {
            node = node[segment]!.AsObject();
        }

        node[segments[^1]] = null;
        var at = $"$.values.{path}";
        return !RulesetTemplateValidator.ShapeProblems(copy).Any(problem => problem.Path == at);
    }

    private static bool Fits(string type, JsonNode? value) => type switch
    {
        "int" => value is JsonValue number && number.GetValueKind() == JsonValueKind.Number,
        "bool" => value is JsonValue flag && flag.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        "enum" => value is JsonValue text && text.GetValueKind() == JsonValueKind.String,
        "list" => value is JsonArray list && list.All(item => item is JsonValue text && text.GetValueKind() == JsonValueKind.String),
        "date" => value is JsonValue day && day.GetValueKind() == JsonValueKind.String
            && Contracts.Parameters.ParameterValueJsonConverter.TryReadDate(day.GetValue<string>(), out _),
        _ => false,
    };

    private void Problem(string path, string message) => _problems.Add(new DefinitionProblem(_file, path, message));

    private static string Text(JsonNode? node) => node!.GetValue<string>();

    // YamlJson reads whole numbers as long.
    private static long Number(JsonNode? node) => node!.GetValue<long>();
}
