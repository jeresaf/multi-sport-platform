using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.IntegrationTests.Api;

/// <summary>Every endpoint that reads its body member by member answers 400 when there is none, though a filter runs before it.</summary>
public sealed partial class StrictJsonNoBodyTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task A_request_without_a_body_is_malformed()
    {
        var tenant = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        App.Authorization.AllowAll();
        using var client = App.CreateClient().AsUser(TenantTestData.StaffId, memberOf: [tenant]);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        var endpoints = App.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<StrictJsonBodyMetadata>() is not null).ToList();
        endpoints.Count.ShouldBeGreaterThan(9);

        foreach (var endpoint in endpoints)
        {
            var path = RouteValue().Replace(endpoint.RoutePattern.RawText!, _ => Guid.CreateVersion7().ToString());
            var method = endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.ShouldHaveSingleItem();
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative)) { Content = new ByteArrayContent([]) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var response = await client.SendAsync(request, Ct);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{method} {path}");
            var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
            problem.GetProperty("code").GetString().ShouldBe("VALIDATION_MALFORMED_REQUEST", $"{method} {path}");
        }
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteValue();
}
