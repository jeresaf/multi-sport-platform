using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>Paths and requests of staff assignments (S08 D10, D17), and the staff the tests start from.</summary>
public static class StaffAssignmentRequests
{
    /// <summary>KMSA's head coach (docs/product/pilot-customer.md).</summary>
    public static PersonBiodata CharlesMwesigwa { get; } = new("Charles", "Mwesigwa");

    /// <summary>A physiotherapist the demo adds (docs/product/pilot-customer.md).</summary>
    public static PersonBiodata FlorenceAkurut { get; } = new("Florence", "Akurut");

    public static string AssignmentsPath(Guid teamId) => $"/api/admin/v1/teams/{teamId}/staff-assignments";

    public static string AssignmentPath(Guid teamId, Guid assignmentId) => $"{AssignmentsPath(teamId)}/{assignmentId}";

    /// <summary>Adds an assignment and answers it (201 expected).</summary>
    public static async Task<JsonElement> AddStaffAsync(HttpClient client, Guid teamId, object body)
    {
        using var response = await client.PostAsJsonAsync(AssignmentsPath(teamId), body, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A person of <paramref name="tenantId"/> with an <c>ACTIVE</c> staff profile holding each capability (variant, role),
    /// saved directly (the test's starting point).
    /// </summary>
    public static Task<Person> SaveStaffAsync(
        IServiceProvider services, Guid tenantId, PersonBiodata biodata, params (string Variant, string Role)[] capabilities) =>
        SaveStaffAsync(services, tenantId, biodata, ProfileStatus.Active, capabilities);

    /// <summary>As above, with the staff profile moved to <paramref name="profileStatus"/>.</summary>
    public static async Task<Person> SaveStaffAsync(
        IServiceProvider services,
        Guid tenantId,
        PersonBiodata biodata,
        ProfileStatus profileStatus,
        params (string Variant, string Role)[] capabilities)
    {
        await using var scope = RegistryTestData.ScopeFor(services, tenantId, out var context);
        var person = RegistryTestData.NewPerson(biodata);
        var profile = person.AddStaffProfile(
            [.. capabilities.Select(c => new StaffCapabilityDetails(c.Variant, c.Role, null))], SystemActor.Instance, RegistryTestData.Now);
        profile.IsSuccess.ShouldBeTrue();
        if (profileStatus != ProfileStatus.Active)
        {
            person.ChangeStaffProfileStatus(profile.Value.Id, profileStatus, "Took a break from coaching", SystemActor.Instance, RegistryTestData.Now)
                .IsSuccess.ShouldBeTrue();
        }

        context.Add(person);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return person;
    }

    /// <summary>The assignments of <paramref name="tenantId"/> as stored, with their histories.</summary>
    public static async Task<List<StaffAssignment>> StoredAssignmentsAsync(IServiceProvider services, Guid tenantId)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        return await context.Set<StaffAssignment>().AsNoTracking().Include(a => a.StatusHistory)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
