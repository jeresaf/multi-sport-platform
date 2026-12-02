using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Registry;

/// <summary>
/// <see cref="IPeopleDirectory.GetRoleProfilesAsync"/> (S08 D15): per person of the scope's tenant, the open athlete
/// profile for the variant and the open staff profile's capabilities in it; other variants, other tenants and unknown IDs
/// left out.
/// </summary>
public sealed class PeopleDirectoryRoleProfilesTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task Each_person_answers_the_athlete_profile_and_staff_capabilities_of_the_variant()
    {
        var john = NewPerson(JohnSsekandi);
        john.AddAthleteProfile(TestballFull, new AthleteProfileDetails("TB_STRIKER", [], null, null), SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        john.AddAthleteProfile(Testhoop, new AthleteProfileDetails("TH_GUARD", [], null, null), SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        var denis = NewPerson(DenisOpoka);
        denis.AddAthleteProfile(TestballFull, new AthleteProfileDetails(null, [], null, null), SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        denis.ChangeAthleteProfileStatus(denis.AthleteProfiles.Single().Id, ProfileStatus.Retired, "Retired after the season", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        denis.AddStaffProfile(
            [new StaffCapabilityDetails(TestballFull, "TB_PHYSIO", null), new StaffCapabilityDetails(TestballFull, "TB_COACH", "Level 2"),
             new StaffCapabilityDetails(Testhoop, "TH_COACH", null)],
            SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        var ivan = NewPerson(IvanMukasa);

        // Archived profiles are left out (review #148 R2).
        var mariam = NewPerson(MariamNankya);
        mariam.AddAthleteProfile(TestballFull, new AthleteProfileDetails("TB_MID", [], null, null), SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        mariam.ChangeAthleteProfileStatus(mariam.AthleteProfiles.Single().Id, ProfileStatus.Archived, "Added by mistake", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        mariam.AddStaffProfile([new StaffCapabilityDetails(TestballFull, "TB_COACH", null)], SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        mariam.ChangeStaffProfileStatus(mariam.StaffProfiles.Single().Id, ProfileStatus.Archived, "Added by mistake", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        await using (var scope = ScopeFor(App.Services, Kmsa, out var context))
        {
            context.AddRange(john, denis, ivan, mariam);
            await context.SaveChangesAsync(Ct);
        }

        var elsscs = await SavePersonAsync(App.Services, Elssc, BrendaAkello, Ct);

        var profiles = (await RoleProfilesAsync(Kmsa, TestballFull, john.Id, denis.Id, ivan.Id, mariam.Id, elsscs.Id, Guid.CreateVersion7()))
            .ToDictionary(p => p.PersonId);

        profiles.Keys.ShouldBe([john.Id, denis.Id, ivan.Id, mariam.Id], ignoreOrder: true);
        (profiles[mariam.Id].Athlete, profiles[mariam.Id].StaffCapabilities.Count).ShouldBe((null, 0));
        profiles[john.Id].Athlete.ShouldBe(new AthleteProfileSummary(RoleProfileStatus.Active, "TB_STRIKER"));
        profiles[john.Id].StaffCapabilities.ShouldBeEmpty();
        profiles[denis.Id].Athlete.ShouldBe(new AthleteProfileSummary(RoleProfileStatus.Retired, null));
        profiles[denis.Id].StaffCapabilities.ShouldBe(
            [new StaffCapabilitySummary("TB_COACH", RoleProfileStatus.Active), new StaffCapabilitySummary("TB_PHYSIO", RoleProfileStatus.Active)]);
        (profiles[ivan.Id].Athlete, profiles[ivan.Id].StaffCapabilities.Count).ShouldBe((null, 0));
        (await RoleProfilesAsync(Kmsa, Testhoop, denis.Id)).Single().StaffCapabilities
            .ShouldBe([new StaffCapabilitySummary("TH_COACH", RoleProfileStatus.Active)]);
        (await RoleProfilesAsync(Kmsa, TestballFull)).ShouldBeEmpty();
    }

    private async Task<IReadOnlyList<PersonRoleProfiles>> RoleProfilesAsync(Guid tenantId, string variant, params Guid[] personIds)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IPeopleDirectory>().GetRoleProfilesAsync(personIds, variant, Ct);
    }
}
