using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Registry;

/// <summary>
/// Officials through <see cref="IPeopleDirectory"/> (S11 D3): the open official profile's capabilities for a variant with
/// grade and licence day, and a search by variant and role; never the licence number, an archived profile or another
/// tenant's people.
/// </summary>
public sealed class PeopleDirectoryOfficialsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _licenceNumber = "KMSA-REF-0417";

    private static readonly DateOnly _validUntil = new(2027, 6, 30);

    [Fact]
    public async Task Each_person_answers_the_official_capabilities_of_the_variant_without_the_licence_number()
    {
        var richard = Official(
            "Richard", "Ekwaro",
            new OfficialCapabilityDetails(TestballFull, "TB_REFEREE", "Class 1", _licenceNumber, _validUntil),
            new OfficialCapabilityDetails(TestballFull, "TB_ASSISTANT", null, null, null),
            new OfficialCapabilityDetails(Testhoop, "TH_REFEREE", "Level 2", null, null));
        var retired = Official("Moses", "Ekwaro", Referee());
        Move(retired, ProfileStatus.Retired);
        var archived = Official("Agnes", "Ekwaro", Referee());
        Move(archived, ProfileStatus.Archived);
        var none = NewPerson(IvanMukasa);
        await SaveAsync(Kmsa, richard, retired, archived, none);
        var elsscs = Official("Lydia", "Ekwaro", Referee());
        await SaveAsync(Elssc, elsscs);

        var profiles = (await InTenantAsync(Kmsa, people => people.GetRoleProfilesAsync(
                [richard.Id, retired.Id, archived.Id, none.Id, elsscs.Id], TestballFull, Ct)))
            .ToDictionary(p => p.PersonId);

        profiles.Keys.ShouldBe([richard.Id, retired.Id, archived.Id, none.Id], ignoreOrder: true);
        profiles[richard.Id].OfficialCapabilities.ShouldBe([
            new OfficialCapabilitySummary("TB_ASSISTANT", null, null, RoleProfileStatus.Active),
            new OfficialCapabilitySummary("TB_REFEREE", "Class 1", _validUntil, RoleProfileStatus.Active),
        ]);
        profiles[retired.Id].OfficialCapabilities.Single().Status.ShouldBe(RoleProfileStatus.Retired);
        profiles[archived.Id].OfficialCapabilities.ShouldBeEmpty();
        profiles[none.Id].OfficialCapabilities.ShouldBeEmpty();
        JsonSerializer.Serialize(profiles.Values).ShouldNotContain(_licenceNumber);
    }

    [Fact]
    public async Task A_search_finds_officials_by_variant_and_role_with_the_profile_s_status()
    {
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var referee = Official("Agnes", "Ekwaro", Referee());
        var inactive = Official("Brian", "Ekwaro", Referee());
        Move(inactive, ProfileStatus.Inactive);
        var assistant = Official("Charles", "Ekwaro", new OfficialCapabilityDetails(TestballFull, "TB_ASSISTANT", null, null, null));

        // The role asked for, but in another variant.
        var otherVariant = Official("Daniel", "Ekwaro", new OfficialCapabilityDetails(TestballShort, "TB_REFEREE", null, null, null));
        var archivedProfile = Official("Esther", "Ekwaro", Referee());
        Move(archivedProfile, ProfileStatus.Archived);
        var archivedPerson = Official("Florence", "Ekwaro", Referee());
        archivedPerson.ChangeStatus(PersonTransition.Archive, "Recorded twice", SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        var noProfile = NewPerson(new PersonBiodata("Grace", "Ekwaro"));
        await SaveAsync(kmsa, referee, inactive, assistant, otherVariant, archivedProfile, archivedPerson, noProfile);
        await SaveAsync(elssc, Official("Henry", "Ekwaro", Referee()));

        var found = await InTenantAsync(kmsa, people => people.SearchAsync(
            "Ekwaro", PeopleSearchFilter.Officials(TestballFull, "TB_REFEREE"), 10, Ct));

        found.HasMore.ShouldBeFalse();
        found.Items.Select(p => (p.Id, p.ProfileStatus)).ShouldBe([
            (referee.Id, RoleProfileStatus.Active),
            (inactive.Id, RoleProfileStatus.Inactive),
        ]);
        JsonSerializer.Serialize(found).ShouldNotContain(_licenceNumber);

        var first = await InTenantAsync(kmsa, people => people.SearchAsync(
            "Ekwaro", PeopleSearchFilter.Officials(TestballFull, "TB_REFEREE"), 1, Ct));
        (first.Items.Single().Id, first.HasMore).ShouldBe((referee.Id, true));
    }

    private static OfficialCapabilityDetails Referee() => new(TestballFull, "TB_REFEREE", "Class 1", _licenceNumber, _validUntil);

    private static Person Official(string firstName, string lastName, params OfficialCapabilityDetails[] capabilities)
    {
        var person = NewPerson(new PersonBiodata(firstName, lastName));
        person.AddOfficialProfile(capabilities, SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        return person;
    }

    private static void Move(Person person, ProfileStatus to) =>
        person.ChangeOfficialProfileStatus(person.OfficialProfiles.Single().Id, to, "No longer officiating", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();

    private async Task SaveAsync(Guid tenantId, params Person[] people)
    {
        await using var scope = ScopeFor(App.Services, tenantId, out var context);
        context.AddRange(people);
        await context.SaveChangesAsync(Ct);
    }

    private async Task<T> InTenantAsync<T>(Guid tenantId, Func<IPeopleDirectory, Task<T>> read)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await read(scope.ServiceProvider.GetRequiredService<IPeopleDirectory>());
    }
}
