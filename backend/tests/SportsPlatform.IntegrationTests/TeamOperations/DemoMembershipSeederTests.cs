using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Platform.Domain.Audit;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Seed.Demo;
using SportsPlatform.Modules.Tenancy.Seed.Demo;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// The DEMO memberships (S08 D21, Q60; pilot-customer.md): KMSA's players in the teams their clubs name, with shirt
/// numbers and positions from their profiles, its head coach and player-coach, a past membership of an archived
/// person; ELSSC's pupils in their school's under-16 team by gender; created through Team Operations' commands as
/// <c>SYSTEM</c>, idempotent (S08-T6 acceptance 1). The test clock's tenant date is 2026-10-17 (Kampala).
/// </summary>
public sealed class DemoMembershipSeederTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _seederKey = "teamops.demo.memberships";

    private static readonly Guid _kmsaId = DemoTenantSeeder.TenantId("kmsa");
    private static readonly Guid _elsscId = DemoTenantSeeder.TenantId("elssc");
    private static readonly DateOnly _today = new(2026, 10, 17);

    [Fact]
    public async Task Seeding_DEMO_twice_gives_the_demo_teams_their_players_and_staff_and_changes_nothing_the_second_time()
    {
        var report = await SeedDemoAsync(App);

        report.Seeders.Single(s => s.Key == _seederKey).Outcome.ShouldBe(new SeedOutcome(Inserted: 48, Updated: 0, Deactivated: 0));
        var kmsa = await MembershipsAsync(_kmsaId);
        kmsa.Players.Count.ShouldBe(36);
        kmsa.Players.Count(p => p.Membership.Status == PlayerMembershipStatus.Active).ShouldBe(35);
        kmsa.Players.ShouldAllBe(p => p.Membership.Variant == "FOOTBALL_ASSOCIATION" && !p.Membership.IsLoan);
        kmsa.Staff.Select(s => (s.Team, s.Person, s.Assignment.Role, s.Assignment.Status)).ShouldBe(
            [
                ("ntinda-swifts-fc-senior-men", "Charles Mwesigwa", "HEAD_COACH", StaffAssignmentStatus.Active),
                ("kansanga-harriers-fc-senior-men", "Denis Opoka", "ASSISTANT_COACH", StaffAssignmentStatus.Active),
            ],
            ignoreOrder: true);
        var elssc = await MembershipsAsync(_elsscId);
        elssc.Players.Count.ShouldBe(10);
        elssc.Staff.ShouldBeEmpty();

        // Again, with the seeder run: everyone is found in their team, nothing is added or audited.
        var before = (await MembershipAuditEntriesAsync()).Count;
        await using var rerun = WithSeeder(App, new RerunSeeder());
        var unchanged = await SeedDemoAsync(rerun);

        unchanged.Seeders.Single(s => s.Key == RerunSeeder.Key).Outcome.ShouldBe(SeedOutcome.None);
        (await MembershipAuditEntriesAsync()).Count.ShouldBe(before);
        (await MembershipsAsync(_kmsaId)).Players.Count.ShouldBe(36);
        (await MembershipsAsync(_elsscId)).Players.Count.ShouldBe(10);
    }

    [Fact]
    public async Task KMSAs_squads_have_their_numbers_positions_and_dates_and_leave_the_demos_moves_open()
    {
        await SeedDemoAsync(App);
        var kmsa = await MembershipsAsync(_kmsaId);
        PlayerRow Player(string person) => kmsa.Players.Single(p => p.Person == person);

        var john = Player("John Ssekandi");
        (john.Team, john.Membership.ShirtNumber, john.Membership.Position, john.Membership.StartDate, john.Membership.EndDate)
            .ShouldBe(("ntinda-swifts-fc-senior-men", "9", "ST", _today.AddDays(-820), (DateOnly?)null));
        john.Membership.StatusHistory.ShouldHaveSingleItem().ToStatus.ShouldBe(PlayerMembershipStatus.Active);

        // The slice demo adds Peter Ochieng Okot (his display name, so a search for "Peter Ochieng" finds two) here with 15 after John's 9, and moves him from Bukoto Comets.
        kmsa.Players.Where(p => p.Team == "ntinda-swifts-fc-senior-men").Select(p => p.Person).ShouldBe(["John Ssekandi"]);
        Player("Peter Ochieng Okot").Team.ShouldBe("bukoto-comets-fc-senior-men");
        Player("Peter Ochieng").Team.ShouldBe("kisaasi-kestrels-fc-senior-men");
        kmsa.Players.ShouldNotContain(p => p.Person == "Shamim Nankya" || p.Person == "Florence Akurut");
        kmsa.Staff.ShouldNotContain(s => s.Person == "Florence Akurut");

        // Denis Opoka keeps goal and coaches in the same team.
        var denis = Player("Denis Opoka");
        (denis.Team, denis.Membership.Position, denis.Membership.ShirtNumber).ShouldBe(("kansanga-harriers-fc-senior-men", "GK", "1"));

        // Ivan Mukasa was released before he was archived: a past membership only needs the person to exist (D3).
        var ivan = Player("Ivan Mukasa");
        (ivan.Team, ivan.Membership.Status, ivan.Membership.EndReason, ivan.Membership.StartDate, ivan.Membership.EndDate, ivan.Membership.ShirtNumber)
            .ShouldBe(("nakawa-nomads-fc-senior-men", PlayerMembershipStatus.Ended, (MembershipEndReason?)MembershipEndReason.Released,
                _today.AddDays(-1100), (DateOnly?)_today.AddDays(-200), (string?)null));

        // Under-17 girls play in their club's women's team (Q60), the boys in its under-17 team.
        Player("Brenda Akello").Team.ShouldBe("kisaasi-kestrels-fc-senior-women");
        Player("Faith Nalubega").Team.ShouldBe("ntinda-swifts-fc-senior-women");
        Player("Timothy Kasozi").Team.ShouldBe("kisaasi-kestrels-fc-u17-men");

        // Every open member has a position from their profile, and no two open members of a team share a number.
        var open = kmsa.Players.Where(p => p.Membership.Status == PlayerMembershipStatus.Active).ToList();
        open.ShouldAllBe(p => p.Membership.Position != null && p.Membership.ShirtNumber != null);
        open.GroupBy(p => (p.Team, p.Membership.ShirtNumber)).ShouldAllBe(g => g.Count() == 1);
    }

    [Fact]
    public async Task ELSSCs_pupils_play_in_their_schools_under_16_team_by_gender()
    {
        await SeedDemoAsync(App);

        var elssc = await MembershipsAsync(_elsscId);

        elssc.Players.ShouldAllBe(p => p.Membership.Status == PlayerMembershipStatus.Active && p.Membership.ShirtNumber != null);
        elssc.Players.ShouldAllBe(p => p.TeamGender == (p.PersonGender == Gender.Female ? GenderCategory.Women : GenderCategory.Men));
        elssc.Players.ShouldAllBe(p => p.TeamAgeGroup == AgeGroup.U16);
        elssc.Players.Select(p => p.Team).Distinct().Count().ShouldBe(8);
    }

    [Fact]
    public async Task Every_record_is_created_through_the_commands_as_the_system_and_publishes_its_change()
    {
        await SeedDemoAsync(App);

        var entries = await MembershipAuditEntriesAsync();

        entries.ShouldAllBe(e => e.Source == AuditSource.System && e.ActorKind == ActorKind.System && e.ActorId == SystemActor.Id
            && e.Outcome == AuditOutcome.Success && (e.TenantId == _kmsaId || e.TenantId == _elsscId));
        entries.GroupBy(e => e.ActionCode).ToDictionary(g => g.Key, g => g.Count()).ShouldBe(
            new Dictionary<string, int> { ["player_membership.create"] = 46, ["staff_assignment.create"] = 2 },
            ignoreOrder: true);
        (await ChangedEventsAsync(_kmsaId)).ShouldBe(38);
        (await ChangedEventsAsync(_elsscId)).ShouldBe(10);
    }

    [Fact]
    public async Task A_person_the_registry_doesnt_hold_stops_the_run_naming_them()
    {
        await SeedDemoAsync(App);
        const string data = """
            {
              "_comment": "Test data: a person the demo adds by hand, so the registry doesn't hold her.",
              "tenants": [
                { "slug": "kmsa", "players": [{ "team": "kisaasi-kestrels-fc-senior-women", "person": "Shamim Nankya", "startDaysAgo": 10 }], "staff": [] }
              ]
            }
            """;

        await using var app = WithSeeder(App, new DataSeeder(data));
        var failure = await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(app));

        failure.Message.ShouldContain("'Shamim Nankya'");
        (await MembershipsAsync(_kmsaId)).Players.Count.ShouldBe(36);
    }

    [Fact]
    public async Task A_slug_the_tenant_doesnt_hold_stops_the_run_naming_it()
    {
        await SeedDemoAsync(App);
        const string data = """
            {
              "_comment": "Test data: a team the demo tenants don't have.",
              "tenants": [
                { "slug": "elssc", "players": [{ "team": "ntinda-swifts-fc-senior-men", "person": "Ibrahim Waiswa", "startDaysAgo": 10 }], "staff": [] }
              ]
            }
            """;

        await using var app = WithSeeder(App, new DataSeeder(data));
        var failure = await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(app));

        failure.Message.ShouldContain("'ntinda-swifts-fc-senior-men'");
        (await MembershipsAsync(_elsscId)).Players.Count.ShouldBe(10);
    }

    [Fact]
    public async Task A_demo_tenant_that_isnt_active_is_skipped()
    {
        await SeedDemoAsync(App);
        App.Authorization.AllowAll();
        using (var client = App.CreateClient().AsUser(TenantTestData.StaffId))
        {
            using var suspended = await client.PostAsJsonAsync(
                new Uri($"{TenantTestData.TenantsPath}/{_kmsaId}/suspend", UriKind.Relative), new { reason = "Season fees outstanding" }, Ct);
            suspended.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        const string data = """
            {
              "_comment": "Test data: an assignment the seeder would add to KMSA if KMSA were active.",
              "tenants": [
                { "slug": "kmsa", "players": [], "staff": [{ "team": "kisaasi-kestrels-fc-senior-men", "person": "Florence Akurut", "role": "PHYSIOTHERAPIST", "startDaysAgo": 10 }] }
              ]
            }
            """;

        await using var app = WithSeeder(App, new DataSeeder(data));
        var report = await SeedDemoAsync(app);

        report.Seeders.Single(s => s.Key == DataSeeder.Key).Outcome.ShouldBe(SeedOutcome.None);
        (await MembershipsAsync(_kmsaId)).Staff.ShouldNotContain(s => s.Person == "Florence Akurut");
    }

    private static Task<SeedReport> SeedDemoAsync(WebApplicationFactory<Program> app) =>
        app.Services.GetRequiredService<SeedRunner>().RunAsync(new SeedRequest(SeedCategory.Demo), Ct);

    /// <summary>The app with one more DEMO seeder, run after the real ones.</summary>
    private static WebApplicationFactory<Program> WithSeeder(WebApplicationFactory<Program> app, ISeeder seeder) =>
        app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped(_ => seeder)));

    /// <summary>The tenant's memberships and assignments, each with its team's slug and category and its person's name and gender.</summary>
    private async Task<(List<PlayerRow> Players, List<StaffRow> Staff)> MembershipsAsync(Guid tenantId)
    {
        List<PlayerMembership> memberships;
        List<StaffAssignment> assignments;
        await using (var scope = App.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
            var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
            memberships = await context.Set<PlayerMembership>().AsNoTracking().Include(m => m.StatusHistory).ToListAsync(Ct);
            assignments = await context.Set<StaffAssignment>().AsNoTracking().ToListAsync(Ct);
        }

        await using var registry = RegistryTestData.ScopeFor(App.Services, tenantId, out var registryContext);
        var teams = await registryContext.Set<Team>().AsNoTracking().ToDictionaryAsync(t => t.Id, Ct);
        var people = await registryContext.Set<Person>().AsNoTracking().ToDictionaryAsync(p => p.Id, Ct);
        return (
            [.. memberships.Select(m => new PlayerRow(
                teams[m.TeamId].Slug, teams[m.TeamId].GenderCategory, teams[m.TeamId].AgeGroup, people[m.PersonId].DisplayName,
                people[m.PersonId].Gender, m))],
            [.. assignments.Select(a => new StaffRow(teams[a.TeamId].Slug, people[a.PersonId].DisplayName, a))]);
    }

    private async Task<List<AuditEntry>> MembershipAuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        string[] prefixes = ["player_membership.", "staff_assignment."];
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => prefixes.Any(p => e.ActionCode.StartsWith(p, StringComparison.Ordinal)))];
    }

    /// <summary>The tenant's <c>TeamMembershipChanged</c> messages (the outbox has no RLS, Q15: filtered by its tenant).</summary>
    private async Task<int> ChangedEventsAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>().Set<OutboxMessage>()
            .CountAsync(m => m.EventName == "TeamMembershipChanged" && m.TenantId == tenantId, Ct);
    }

    private sealed record PlayerRow(
        string Team, GenderCategory TeamGender, AgeGroup TeamAgeGroup, string Person, Gender? PersonGender, PlayerMembership Membership);

    private sealed record StaffRow(string Team, string Person, StaffAssignment Assignment);

    /// <summary>The DEMO memberships seeder again, after the real one, with a checksum of its own.</summary>
    private sealed class RerunSeeder : ISeeder
    {
        public const string Key = "test.demo.memberships-rerun";

        private readonly DemoMembershipSeeder _seeder = new();

        string ISeeder.Key => Key;

        public SeedCategory Category => SeedCategory.Demo;

        public int Order => _seeder.Order + 50;

        public string Checksum { get; } = Guid.NewGuid().ToString("N");

        public Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken) => _seeder.RunAsync(context, cancellationToken);
    }

    /// <summary>The DEMO memberships seeder over test data, after the real one.</summary>
    private sealed class DataSeeder(string data) : ISeeder
    {
        public const string Key = "test.demo.memberships-data";

        private readonly DemoMembershipSeeder _seeder = DemoMembershipSeeder.FromData(Encoding.UTF8.GetBytes(data));

        string ISeeder.Key => Key;

        public SeedCategory Category => SeedCategory.Demo;

        public int Order => _seeder.Order + 50;

        public string Checksum { get; } = Guid.NewGuid().ToString("N");

        public Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken) => _seeder.RunAsync(context, cancellationToken);
    }
}
