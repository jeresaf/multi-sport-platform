using System.Text.Json.Nodes;
using SportsPlatform.Host.OpenApi;
using SportsPlatform.IntegrationTests.Infrastructure;

namespace SportsPlatform.IntegrationTests.OpenApi;

/// <summary>
/// A query parameter bound as text that declares its values (<c>DocumentsQueryValues</c>) shows them as its
/// <c>enum</c>, so the generated client types it (S03 follow-up, S04 D14). The validator still refuses a bad value.
/// </summary>
public sealed class QueryValuesDocumentationTests(HostOnlyApp factory) : IClassFixture<HostOnlyApp>
{
    [Fact]
    public async Task The_capabilities_scopeType_lists_the_resource_types()
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]!["/api/admin/v1/me/capabilities"]!["get"]!["parameters"]!.AsArray();
        var scopeType = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "scopeType")!;
        scopeType["in"]!.GetValue<string>().ShouldBe("query");
        scopeType["schema"]!["type"]!.GetValue<string>().ShouldBe("string");
        scopeType["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ShouldBe(["COMPETITION", "TEAM", "CONTEST"]);

        var scopeId = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "scopeId")!;
        scopeId["schema"]!.AsObject().ContainsKey("enum").ShouldBeFalse();
    }

    // S07-T2b-2: the organisation directory's type and status list their values.
    [Theory]
    [InlineData("type", new[] { "CLUB", "SCHOOL", "UNIVERSITY", "ACADEMY", "FEDERATION", "ASSOCIATION", "COMPANY", "COMMUNITY", "GOVERNMENT", "OTHER" })]
    [InlineData("status", new[] { "ACTIVE", "INACTIVE", "SUSPENDED", "DISSOLVED", "ARCHIVED" })]
    public async Task The_organisation_directorys_type_and_status_list_their_values(string name, string[] values)
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]!["/api/admin/v1/organisations"]!["get"]!["parameters"]!.AsArray();
        var parameter = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == name)!;

        parameter["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ShouldBe(values);
    }

    // S08-T3b (S03-T6c1, S07-T1b-2 carry-over): the members' and invitations' status list their values.
    [Theory]
    [InlineData("/api/admin/v1/members", new[] { "ACTIVE", "SUSPENDED", "REMOVED" })]
    [InlineData("/api/admin/v1/invitations", new[] { "PENDING", "EXPIRED", "ACCEPTED", "REVOKED" })]
    public async Task The_members_and_invitations_status_list_their_values(string path, string[] values)
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]![path]!["get"]!["parameters"]!.AsArray();
        var parameter = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "status")!;

        parameter["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ShouldBe(values, ignoreOrder: true);
    }

    // S07-T1b-2: a list's limit is an integer with its bounds and default, so the client types it.
    [Theory]
    [InlineData("/api/admin/v1/people")]
    [InlineData("/api/admin/v1/venues")]
    [InlineData("/api/admin/v1/organisations")]
    [InlineData("/api/admin/v1/members")] // S08-T3b (S03-T6c1 carry-over)
    [InlineData("/api/admin/v1/invitations")]
    public async Task A_lists_limit_is_an_integer_from_1_to_100_defaulting_to_25(string path)
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]![path]!["get"]!["parameters"]!.AsArray();
        var schema = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "limit")!["schema"]!;

        (schema["type"]!.GetValue<string>(), schema["minimum"]!.GetValue<int>(), schema["maximum"]!.GetValue<int>(), schema["default"]!.GetValue<int>())
            .ShouldBe(("integer", 1, 100, 25));
    }

    // S07-T2c-2: an ID filter is a string in the uuid format, so the client types it.
    [Fact]
    public async Task The_organisation_directorys_parentId_is_a_uuid()
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]!["/api/admin/v1/organisations"]!["get"]!["parameters"]!.AsArray();
        var schema = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "parentId")!["schema"]!;

        (schema["type"]!.GetValue<string>(), schema["format"]!.GetValue<string>()).ShouldBe(("string", "uuid"));
    }

    // S07-T4a (pre-review): the public asset route's variant, a path segment bound as text, lists its values.
    [Fact]
    public async Task The_public_asset_routes_variant_lists_thumbnail_and_medium()
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]!["/api/public/v1/assets/{assetId}/{variant}"]!["get"]!["parameters"]!.AsArray();
        var variant = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "variant")!;

        variant["in"]!.GetValue<string>().ShouldBe("path");
        variant["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ShouldBe(["thumbnail", "medium"]);
    }

    // Review #155 R2: the candidate searches' q is required text of 1–100 characters, past lists its values, and the
    // staff search's role is optional text of at most 50, so the client types them.
    [Theory]
    [InlineData("/api/admin/v1/teams/{teamId}/player-candidates")]
    [InlineData("/api/admin/v1/teams/{teamId}/staff-candidates")]
    public async Task A_candidate_searchs_q_is_required_text_and_past_lists_true_and_false(string path)
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]![path]!["get"]!["parameters"]!.AsArray();
        var q = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "q")!;
        var past = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "past")!;

        q["required"]!.GetValue<bool>().ShouldBeTrue();
        (q["schema"]!["type"]!.GetValue<string>(), q["schema"]!["minLength"]!.GetValue<int>(), q["schema"]!["maxLength"]!.GetValue<int>())
            .ShouldBe(("string", 1, 100));
        (past["required"]?.GetValue<bool>() ?? false).ShouldBeFalse();
        past["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ShouldBe(["true", "false"]);
    }

    [Fact]
    public async Task The_staff_searchs_role_is_optional_text_of_at_most_50()
    {
        var document = JsonNode.Parse(await ApiDocumentation.ExportAsync(factory.Services, TestContext.Current.CancellationToken))!;

        var parameters = document["paths"]!["/api/admin/v1/teams/{teamId}/staff-candidates"]!["get"]!["parameters"]!.AsArray();
        var role = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "role")!;

        (role["required"]?.GetValue<bool>() ?? false).ShouldBeFalse();
        (role["schema"]!["minLength"]!.GetValue<int>(), role["schema"]!["maxLength"]!.GetValue<int>()).ShouldBe((1, 50));
    }
}
