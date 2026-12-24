using System.Text.Json;
using System.Text.Json.Nodes;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Hashing;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Definitions;

namespace SportsPlatform.Modules.SportsConfiguration.Features.Rulesets;

/// <summary>
/// <see cref="IRulesSnapshots"/>: the snapshot the resolver wrote (<c>sport</c>, <c>format</c> and <c>template</c>, with
/// the rules' sections beside them), read with the template files' model, so the values read back equal the ones resolved.
/// The text is canonicalised again, so a snapshot read back from <c>jsonb</c> (keys reordered, spaces added) has the
/// canonical text and hash it was stored with.
/// </summary>
public sealed class RulesSnapshots : IRulesSnapshots
{
    private static readonly string[] _origins = ["sport", "format", "template"];

    public RulesSnapshot Read(string canonicalJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalJson);
        try
        {
            return ReadSnapshot(canonicalJson);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            // A node of another kind than expected (an array for an object, text for a number): not a snapshot's shape.
            throw new JsonException($"A rules snapshot has the wrong shape: {exception.Message}", exception);
        }
    }

    private static RulesSnapshot ReadSnapshot(string canonicalJson)
    {
        var root = JsonNode.Parse(canonicalJson) as JsonObject ?? throw new JsonException("A rules snapshot is a JSON object.");

        var sport = Required(root, "sport");
        var format = Required(root, "format");
        var template = Required(root, "template");
        var parameters = new SortedDictionary<string, ParameterValue>(StringComparer.Ordinal);
        foreach (var (code, value) in Required(format, "parameters"))
        {
            parameters[code] = value.Deserialize<ParameterValue>()!;
        }

        var sections = new JsonObject();
        foreach (var (section, node) in root.Where(entry => !_origins.Contains(entry.Key, StringComparer.Ordinal)))
        {
            sections[section] = node?.DeepClone();
        }

        return new RulesSnapshot(
            new RulesSnapshotSport(Text(sport, "variant"), Number(sport, "version"), Text(sport, "hash")),
            new RulesSnapshotFormat(Text(format, "code"), Number(format, "version"), parameters),
            new RulesSnapshotTemplate(Text(template, "code"), Number(template, "version")),
            RulesetTemplateContent.ReadValues(sections),
            CanonicalJson.Serialize(root),
            CanonicalJson.Hash(root));
    }

    private static JsonObject Required(JsonObject node, string key) =>
        node[key] as JsonObject ?? throw new JsonException($"A rules snapshot has no {key}.");

    private static string Text(JsonObject node, string key) =>
        node[key]?.GetValue<string>() ?? throw new JsonException($"A rules snapshot has no {key}.");

    private static int Number(JsonObject node, string key) =>
        node[key]?.GetValue<int>() ?? throw new JsonException($"A rules snapshot has no {key}.");
}
