using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Consents;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using PersonStatus = SportsPlatform.Modules.Registry.Contracts.People.PersonStatus;

namespace SportsPlatform.IntegrationTests.Registry;

/// <summary>
/// <see cref="IPeopleDirectory.GetEligibilityFactsAsync"/> (S09 D16): per person of the scope's tenant, the status, the
/// age status on the day asked about, the age in whole years on the reference date and the consents active on that day;
/// other tenants and unknown IDs left out.
/// </summary>
public sealed class PeopleDirectoryEligibilityFactsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly DateOnly _editionStart = new(2027, 2, 6);

    [Fact]
    public async Task Each_person_answers_the_facts_eligibility_needs_on_the_day()
    {
        var john = await SavePersonAsync(App.Services, Kmsa, JohnSsekandi, Ct);
        var brenda = await SavePersonAsync(App.Services, Kmsa, BrendaAkello, Ct);
        var ivan = await SavePersonAsync(App.Services, Kmsa, IvanMukasa, Ct);
        var mariam = await SavePersonAsync(App.Services, Kmsa, MariamNankya, Ct);
        var elsscs = await SavePersonAsync(App.Services, Elssc, ShamimNankya, Ct);
        await RecordConsentAsync(brenda.Id, [ConsentScope.DataProcessing, ConsentScope.Photo], withdraw: false);
        await RecordConsentAsync(mariam.Id, [ConsentScope.DataProcessing], withdraw: true);

        var facts = (await FactsAsync(_editionStart, john.Id, brenda.Id, ivan.Id, mariam.Id, elsscs.Id, Guid.CreateVersion7()))
            .ToDictionary(f => f.PersonId);

        facts.Keys.ShouldBe([john.Id, brenda.Id, ivan.Id, mariam.Id], ignoreOrder: true);
        facts[john.Id].ShouldBe(new PersonEligibilityFacts(john.Id, PersonStatus.Active, AgeStatus.Adult, 25, []), new FactsComparer());
        facts[brenda.Id].ShouldBe(
            new PersonEligibilityFacts(brenda.Id, PersonStatus.Active, AgeStatus.Minor, 15, [PersonConsentScope.DataProcessing, PersonConsentScope.Photo]),
            new FactsComparer());
        facts[ivan.Id].ShouldBe(new PersonEligibilityFacts(ivan.Id, PersonStatus.Active, AgeStatus.Unknown, null, []), new FactsComparer());

        // A withdrawn consent counts no more.
        facts[mariam.Id].ShouldBe(new PersonEligibilityFacts(mariam.Id, PersonStatus.Active, AgeStatus.Adult, 22, []), new FactsComparer());
    }

    [Fact]
    public async Task A_consent_counts_from_the_day_it_was_given_and_the_age_status_follows_the_day()
    {
        var brenda = await SavePersonAsync(App.Services, Kmsa, BrendaAkello, Ct);
        await RecordConsentAsync(brenda.Id, [ConsentScope.DataProcessing], withdraw: false);

        // Given on 10 October 2026: not yet on the 1st. The age is counted on the reference date, the status on the day.
        var before = (await FactsAsync(new DateOnly(2026, 10, 1), brenda.Id, referenceDate: new DateOnly(2029, 3, 2))).Single();

        before.ActiveConsentScopes.ShouldBeEmpty();
        before.AgeStatus.ShouldBe(AgeStatus.Minor);
        before.AgeOnReferenceDate.ShouldBe(18);
        (await FactsAsync(new DateOnly(2029, 3, 2), brenda.Id)).Single().AgeStatus.ShouldBe(AgeStatus.Adult);
    }

    private async Task RecordConsentAsync(Guid personId, IReadOnlyCollection<ConsentScope> scopes, bool withdraw)
    {
        await using var scope = ScopeFor(App.Services, Kmsa, out var context);
        var person = await context.Set<Person>().Include(p => p.Consents).SingleAsync(p => p.Id == personId, Ct);
        var details = new GuardianConsentDetails("Grace Akello", GuardianRelationship.Mother, "+256 772 410 233", scopes, new DateOnly(2026, 10, 10));
        var consent = person.RecordConsent(details, AgeStatus.Minor, SystemActor.Instance, Now).Value;
        if (withdraw)
        {
            person.WithdrawConsent(consent.Id, scopes, "Recorded for the wrong person", SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }

        await context.SaveChangesAsync(Ct);
    }

    private async Task<IReadOnlyList<PersonEligibilityFacts>> FactsAsync(DateOnly onDate, params Guid[] personIds) =>
        await FactsAsync(onDate, personIds, _editionStart);

    private async Task<IReadOnlyList<PersonEligibilityFacts>> FactsAsync(DateOnly onDate, Guid personId, DateOnly referenceDate) =>
        await FactsAsync(onDate, [personId], referenceDate);

    private async Task<IReadOnlyList<PersonEligibilityFacts>> FactsAsync(DateOnly onDate, Guid[] personIds, DateOnly referenceDate)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(Kmsa);
        return await scope.ServiceProvider.GetRequiredService<IPeopleDirectory>().GetEligibilityFactsAsync(personIds, onDate, referenceDate, Ct);
    }

    /// <summary>Records compare their lists by reference; the facts are compared by value.</summary>
    private sealed class FactsComparer : IEqualityComparer<PersonEligibilityFacts>
    {
        public bool Equals(PersonEligibilityFacts? x, PersonEligibilityFacts? y) =>
            x is not null && y is not null
            && (x.PersonId, x.Status, x.AgeStatus, x.AgeOnReferenceDate) == (y.PersonId, y.Status, y.AgeStatus, y.AgeOnReferenceDate)
            && x.ActiveConsentScopes.SequenceEqual(y.ActiveConsentScopes);

        public int GetHashCode(PersonEligibilityFacts obj) => obj.PersonId.GetHashCode();
    }
}
