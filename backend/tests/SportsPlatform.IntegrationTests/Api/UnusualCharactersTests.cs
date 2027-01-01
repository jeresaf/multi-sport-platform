using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.MatchOperations;
using SportsPlatform.Modules.Registry.Features;
using SportsPlatform.Modules.Registry.Features.People;

namespace SportsPlatform.IntegrationTests.Api;

/// <summary>
/// Text no field may have (a NUL, a noncharacter, half of a surrogate pair) is a field's error in every module, never a 500,
/// and hides no audit entry.
/// </summary>
public sealed class UnusualCharactersTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Theory]
    [InlineData("\\u0000")]
    [InlineData("\\ufffe")]
    public async Task Text_no_field_may_have_is_refused_naming_the_field(string character)
    {
        var s = await PublishedAsync(2);
        foreach (var (path, field) in new[]
        {
            ("/api/admin/v1/people", "firstName"),
            ("/api/admin/v1/organisations", "displayName"),
            ("/api/admin/v1/competitions", "name"),
            ($"{StructurePath(s)}/reopen", "reason"),
        })
        {
            using var body = new StringContent($$"""{"{{field}}":"Metro{{character}}Cup"}""", Encoding.UTF8, "application/json");
            using var response = await s.Owner.PostAsync(path, body, Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, path);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            problem.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldBe([field], path);
        }
    }

    [Fact]
    public async Task Half_of_a_surrogate_pair_is_a_malformed_request()
    {
        var s = await PublishedAsync(2);
        foreach (var body in new[] { """{"timeZone":"\ud800"}""", """{"\ud800":1}""" })
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await s.Owner.PatchAsync("/api/admin/v1/tenant/settings", content, Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
        }
    }

    [Fact]
    public async Task A_cursor_that_holds_them_is_a_bad_request()
    {
        var s = await PublishedAsync(2);
        var directory = new DirectoryCursor("a\0b", Guid.CreateVersion7()).Encode();
        foreach (var path in new[]
        {
            $"organisations?cursor={directory}",
            $"venues?cursor={directory}",
            $"competitions?cursor={directory}",
            $"people?cursor={new PersonCursor("a\0b", "c", Guid.CreateVersion7()).Encode()}",
        })
        {
            using var response = await s.Owner.GetAsync($"/api/admin/v1/{path}", Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, path);
        }
    }

    [Fact]
    public async Task A_sign_in_with_them_is_refused_not_failed()
    {
        using var client = App.CreateClient();
        using var body = new StringContent("""{"email":"grace\ufffe@kmsa.example","password":"Kampala-2027"}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/account/v1/login", body, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
