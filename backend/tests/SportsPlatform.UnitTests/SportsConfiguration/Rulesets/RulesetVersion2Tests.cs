using System.Text.Json;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Definitions;
using SportsPlatform.Modules.SportsConfiguration.Features.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Hashing;
using static SportsPlatform.UnitTests.SportsConfiguration.Rulesets.RulesetTestData;

namespace SportsPlatform.UnitTests.SportsConfiguration.Rulesets;

// S09-T2a (D12, Q73): FOOTBALL_LEAGUE@2 and FOOTBALL_CUP@2 make the eligibility rules editable, with an optional age
// range, an optional reference day and a minors' consent rule; @1 resolves exactly as before beside them. And D16's
// IRulesSnapshots.Read: a stored snapshot reads back into the snapshot the resolver gave.
public sealed class RulesetVersion2Tests
{
    private const string _minAge = "eligibility.min_age";

    private const string _maxAge = "eligibility.max_age";

    private const string _referenceDay = "eligibility.age_reference_date";

    private const string _consent = "eligibility.minor_consent_required";

    private static readonly RulesetResolver _resolver = Resolver(templates: [League, Cup, League2, Cup2]);

    private static readonly RulesSnapshots _snapshots = new();

    private static readonly DateOnly _day = new(2027, 1, 1);

    [Fact]
    public async Task Version_1_resolves_to_its_pinned_hash_when_version_2_is_published()
    {
        var snapshot = await _resolver.ResolveAsync(Request(
            templateVersion: 1, parameters: [("cycles", ParameterValue.Of(2))], overrides: ("standings.points.win", ParameterValue.Of(4))));

        snapshot.Hash.ShouldBe(RulesetResolverTests.DemoHash);
        snapshot.Template.ShouldBe(new RulesSnapshotTemplate("FOOTBALL_LEAGUE", 1));
    }

    [Fact]
    public async Task The_latest_version_is_2_and_with_no_changes_has_version_1s_rules()
    {
        var latest = await _resolver.ResolveAsync(Request());
        var first = await _resolver.ResolveAsync(Request(templateVersion: 1));

        latest.Template.ShouldBe(new RulesSnapshotTemplate("FOOTBALL_LEAGUE", 2));
        latest.Hash.ShouldNotBe(first.Hash);
        CanonicalJson.Serialize(RulesetTemplateContent.WriteValues(latest.Values))
            .ShouldBe(CanonicalJson.Serialize(RulesetTemplateContent.WriteValues(first.Values)));
    }

    [Fact]
    public async Task Version_2_takes_an_age_limit_with_its_reference_day_and_a_consent_rule()
    {
        var snapshot = await _resolver.ResolveAsync(Request(overrides:
        [
            (_maxAge, ParameterValue.Of(17)),
            (_referenceDay, ParameterValue.Of(_day)),
            (_consent, ParameterValue.Of("REQUIRED")),
        ]));

        snapshot.Values.Eligibility.ShouldBe(new RulesetEligibility(true, null, 17, _day, MinorConsentRequirement.Required));
        snapshot.CanonicalJson.ShouldContain("\"eligibility\":{\"age_reference_date\":\"2027-01-01\",\"max_age\":17,\"membership_required\":true,\"min_age\":null,\"minor_consent_required\":\"REQUIRED\"}");
    }

    [Fact]
    public async Task Version_2_takes_an_age_range_and_both_ends_may_be_equal()
    {
        var snapshot = await _resolver.ResolveAsync(Request(template: "FOOTBALL_CUP", format: "KNOCKOUT", overrides:
            [(_minAge, ParameterValue.Of(16)), (_maxAge, ParameterValue.Of(16))]));

        (snapshot.Values.Eligibility.MinAge, snapshot.Values.Eligibility.MaxAge).ShouldBe((16, 16));
        snapshot.Template.ShouldBe(new RulesSnapshotTemplate("FOOTBALL_CUP", 2));
    }

    // Null is the template's default for an age limit and the reference day, so stating it changes nothing.
    [Fact]
    public async Task Stating_null_for_an_optional_value_gives_the_hash_of_leaving_it_out()
    {
        var bare = await _resolver.ResolveAsync(Request());
        var stated = await _resolver.ResolveAsync(Request(overrides:
            [(_minAge, ParameterValue.Null), (_maxAge, ParameterValue.Null), (_referenceDay, ParameterValue.Null)]));

        stated.Hash.ShouldBe(bare.Hash);
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public async Task An_invalid_eligibility_change_is_refused_on_its_field(string name)
    {
        var (request, expected) = _invalid[name];

        var resolution = await _resolver.ResolveAsync(request, TestContext.Current.CancellationToken);

        resolution.Problems.Select(problem => (problem.Field, problem.Error.Code)).ShouldBe(expected, name);
        resolution.Problems.ShouldAllBe(problem => !string.IsNullOrWhiteSpace(problem.Message));
    }

    [Fact]
    public async Task A_null_where_a_value_is_needed_says_so()
    {
        var resolution = await _resolver.ResolveAsync(Request(overrides: ("roster.min", ParameterValue.Null)), TestContext.Current.CancellationToken);

        resolution.Problems.ShouldHaveSingleItem().Message.ShouldBe("roster.min is a whole number, not null");
    }

    [Fact]
    public async Task A_youngest_age_above_the_oldest_names_the_rule()
    {
        var resolution = await _resolver.ResolveAsync(
            Request(overrides: [(_minAge, ParameterValue.Of(19)), (_maxAge, ParameterValue.Of(16))]), TestContext.Current.CancellationToken);

        var problem = resolution.Problems.ShouldHaveSingleItem();
        (problem.Field, problem.Message).ShouldBe(("overrides.eligibility.max_age", "eligibility.max_age: 16 is below min_age (19)"));
    }

    public static TheoryData<string> InvalidCases => [.. _invalid.Keys];

    private static readonly Dictionary<string, (RulesetResolutionRequest Request, (string Field, string Code)[] Expected)> _invalid = new(StringComparer.Ordinal)
    {
        ["version 1 doesn't let a competition set an age limit"] = (Request(templateVersion: 1, overrides: (_maxAge, ParameterValue.Of(17))),
            [("overrides.eligibility.max_age", "RULESET_PARAMETER_UNKNOWN")]),
        ["an age below 5"] = (Request(overrides: (_minAge, ParameterValue.Of(4))), [("overrides.eligibility.min_age", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["an age above 99"] = (Request(overrides: (_maxAge, ParameterValue.Of(100))), [("overrides.eligibility.max_age", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["a day for an age"] = (Request(overrides: (_minAge, ParameterValue.Of(_day))), [("overrides.eligibility.min_age", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["an age for the reference day"] = (Request(overrides: (_referenceDay, ParameterValue.Of(16))),
            [("overrides.eligibility.age_reference_date", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["a reference day that isn't a day"] = (Request(overrides: (_referenceDay, ParameterValue.Of("2027-02-30"))),
            [("overrides.eligibility.age_reference_date", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["a youngest age above the oldest, on the changes"] = (Request(overrides: [(_minAge, ParameterValue.Of(19)), (_maxAge, ParameterValue.Of(16))]),
            [("overrides.eligibility.max_age", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["a consent rule that doesn't exist"] = (Request(overrides: (_consent, ParameterValue.Of("SOMETIMES"))),
            [("overrides.eligibility.minor_consent_required", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["no consent rule"] = (Request(overrides: (_consent, ParameterValue.Null)), [("overrides.eligibility.minor_consent_required", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["null for a rule that needs a value"] = (Request(overrides: ("roster.min", ParameterValue.Null)), [("overrides.roster.min", "RULESET_PARAMETER_OUT_OF_RANGE")]),
        ["null for a format parameter"] = (Request(parameters: [("cycles", ParameterValue.Null)]), [("format.parameters.cycles", "FORMAT_PARAMETER_INVALID")]),
    };

    [Fact]
    public async Task A_stored_snapshot_reads_back_into_the_snapshot_resolved()
    {
        var resolved = await _resolver.ResolveAsync(Request(
            parameters: [("cycles", ParameterValue.Of(2))],
            overrides: [("lineup.bench_max", ParameterValue.Of(7)), (_minAge, ParameterValue.Of(16)), (_referenceDay, ParameterValue.Of(_day))]));

        var read = _snapshots.Read(resolved.CanonicalJson);

        ShouldBeTheSame(read, resolved);
        read.Values.Lineup.BenchMax.ShouldBe(7);
        read.Values.Eligibility.ShouldBe(new RulesetEligibility(true, 16, null, _day, MinorConsentRequirement.TenantDefault));
    }

    [Fact]
    public async Task A_version_1_snapshot_reads_back_with_its_pinned_hash()
    {
        var resolved = await _resolver.ResolveAsync(Request(
            templateVersion: 1, parameters: [("cycles", ParameterValue.Of(2))], overrides: ("standings.points.win", ParameterValue.Of(4))));

        var read = _snapshots.Read(resolved.CanonicalJson);

        ShouldBeTheSame(read, resolved);
        read.Hash.ShouldBe(RulesetResolverTests.DemoHash);
    }

    // The reader works the hash out from the text it was given; it reads no template, so a stored snapshot reads the
    // same after newer versions are published (and needs no database).
    [Fact]
    public async Task The_reader_works_the_hash_out_from_the_text()
    {
        var resolved = await _resolver.ResolveAsync(Request(template: "FOOTBALL_CUP", format: "KNOCKOUT"));
        var changed = resolved.CanonicalJson.Replace("\"bench_max\":9", "\"bench_max\":8", StringComparison.Ordinal);

        var read = _snapshots.Read(changed);

        read.Values.Lineup.BenchMax.ShouldBe(8);
        read.Hash.ShouldNotBe(resolved.Hash);
        read.CanonicalJson.ShouldBe(changed);
    }

    // What jsonb gives back: the same tree in another key order, with spaces. The reader answers the canonical text and
    // the hash the snapshot was stored with.
    [Fact]
    public async Task A_snapshot_in_another_key_order_and_spacing_reads_as_the_canonical_one()
    {
        var resolved = await _resolver.ResolveAsync(Request(overrides: (_referenceDay, ParameterValue.Of(_day))));
        var root = System.Text.Json.Nodes.JsonNode.Parse(resolved.CanonicalJson)!.AsObject();
        var reordered = new System.Text.Json.Nodes.JsonObject(root.Reverse().Select(entry => KeyValuePair.Create(entry.Key, entry.Value?.DeepClone())));
        var spaced = reordered.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        spaced.ShouldNotBe(resolved.CanonicalJson);

        var read = _snapshots.Read(spaced);

        (read.CanonicalJson, read.Hash).ShouldBe((resolved.CanonicalJson, resolved.Hash));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"sport":{"variant":"FOOTBALL_ASSOCIATION","version":1,"hash":"sha256:00"},"format":{"code":"ROUND_ROBIN","version":1,"parameters":{}},"template":{"code":"FOOTBALL_LEAGUE","version":1}}""")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"sport":[],"format":{},"template":{}}""")]
    [InlineData("""{"sport":{"variant":"FOOTBALL_ASSOCIATION","version":"1","hash":"sha256:00"},"format":{"code":"ROUND_ROBIN","version":1,"parameters":{}},"template":{"code":"FOOTBALL_LEAGUE","version":1}}""")]
    [InlineData("""{"sport":{"variant":"FOOTBALL_ASSOCIATION","version":1,"hash":"sha256:00"},"format":{"code":"ROUND_ROBIN","version":1,"parameters":{"cycles":1.5}},"template":{"code":"FOOTBALL_LEAGUE","version":1}}""")]
    public void Text_that_isnt_a_snapshot_throws(string json)
    {
        Should.Throw<JsonException>(() => _snapshots.Read(json));
    }

    private static void ShouldBeTheSame(RulesSnapshot read, RulesSnapshot resolved)
    {
        (read.Hash, read.CanonicalJson).ShouldBe((resolved.Hash, resolved.CanonicalJson));
        read.Sport.ShouldBe(resolved.Sport);
        read.Template.ShouldBe(resolved.Template);
        (read.Format.Code, read.Format.Version).ShouldBe((resolved.Format.Code, resolved.Format.Version));
        read.Format.Parameters.ShouldBe(resolved.Format.Parameters);
        JsonSerializer.Serialize(RulesetTemplateContent.WriteValues(read.Values))
            .ShouldBe(JsonSerializer.Serialize(RulesetTemplateContent.WriteValues(resolved.Values)));
    }
}
