using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.MatchOperations.Seed.Demo;
using SportsPlatform.Modules.Platform.Domain.Audit;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Registry.Domain.Venues;
using SportsPlatform.Modules.Tenancy.Seed.Demo;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// The DEMO fixtures (S10 D25; pilot-customer.md): Metro Football League 2027 generated and dated through Match
/// Operations' commands as <c>SYSTEM</c>, rounds 1–9 published without a conflict, 10–18 dated drafts, one round 2 fixture
/// moved to the Sunday and one postponed. A run that stopped at any step resumes, a complete one changes nothing.
/// </summary>
public sealed class DemoFixtureSeederTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _seederKey = "operations.demo.fixtures";
    private const string _comets = "bukoto-comets-fc-senior-men";
    private const string _swifts = "ntinda-swifts-fc-senior-men";
    private const string _ravens = "kyebando-ravens-fc-senior-men";
    private const string _harriers = "kansanga-harriers-fc-senior-men";
    private const string _breakers = "bunga-breakers-fc-senior-men";
    private const string _publicFixtures = "/api/public/v1/fixtures";

    private static readonly Guid _kmsaId = DemoTenantSeeder.TenantId("kmsa");
    private static readonly DateOnly _firstDay = new(2027, 2, 6);

    private static readonly string _data = Encoding.UTF8.GetString(DemoSeed.Read<DemoFixtureSeeder>("demo-fixtures.json"));

    [Fact]
    public async Task Seeding_DEMO_twice_gives_the_league_its_fixtures_and_changes_nothing_the_second_time()
    {
        var report = await SeedDemoAsync(App);

        // 90 drafts; then the dates, nine home grounds, the publication, a reschedule and a postponement.
        report.Seeders.Single(s => s.Key == _seederKey).Outcome.ShouldBe(new SeedOutcome(90, 13, 0));
        await ShouldBeSeededAsync();
        var entries = await FixtureAuditEntriesAsync();
        entries.ShouldAllBe(e => e.Source == AuditSource.System);
        entries.GroupBy(e => e.ActionCode).Select(g => (g.Key, g.Count())).ShouldBe(
            [("fixture.generate", 1), ("fixture.schedule", 10), ("fixture.publish", 1), ("fixture.reschedule", 1), ("contest.postpone", 1)],
            ignoreOrder: true);

        await using var rerun = WithSeeder(App, new OtherSeeder(_data, order: 65));
        var unchanged = await SeedDemoAsync(rerun);

        unchanged.Seeders.Single(s => s.Key == OtherSeeder.Key).Outcome.ShouldBe(SeedOutcome.None);
        await ShouldBeSeededAsync();
        (await FixtureAuditEntriesAsync()).Count.ShouldBe(entries.Count);
    }

    // Each case's file is right up to the step it stops at.
    [Theory]
    [InlineData("dates", "\"intervalDays\": 7", "\"intervalDays\": 0", 0)]
    [InlineData("publication", "\"publishedRounds\": 9", "\"publishedRounds\": 0", 0)]
    [InlineData("reschedule", "\"time\": \"14:00\"", "\"time\": \"25:00\"", 45)]
    [InlineData("postponement", "\"reason\": \"Ground booked for a community event\"", "\"reason\": \"\"", 45)]
    public async Task A_run_that_stopped_partway_is_resumed_where_it_stopped(string step, string right, string wrong, int published)
    {
        await using (var stopping = WithSeeder(App, new OtherSeeder(Changed(right, wrong), order: 55)))
        {
            await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(stopping), step);
        }

        var stopped = await ContestsAsync();
        (stopped.Count, stopped.Count(c => c.Publication == FixturePublication.Published)).ShouldBe((90, published), step);

        await SeedDemoAsync(App);

        await ShouldBeSeededAsync();
        (await FixtureAuditEntriesAsync()).Where(e => e.Outcome == AuditOutcome.Success).GroupBy(e => e.ActionCode).Select(g => (g.Key, g.Count()))
            .ShouldBe(
                [("fixture.generate", 1), ("fixture.schedule", 10), ("fixture.publish", 1), ("fixture.reschedule", 1), ("contest.postpone", 1)],
                ignoreOrder: true,
                step);
    }

    // Nine commands set the home grounds, so a run can stop among them; a draft without a date is dated again.
    [Fact]
    public async Task Drafts_still_without_a_date_or_their_ground_are_completed()
    {
        await using (var stopping = WithSeeder(App, new OtherSeeder(Changed("\"publishedRounds\": 9", "\"publishedRounds\": 0"), order: 55)))
        {
            await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(stopping));
        }

        var teams = await TeamSlugsAsync();
        var breakers = (await ContestsAsync()).Where(c => HomeOf(c, teams) == _breakers).ToList();
        await using (var scope = App.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(_kmsaId);
            var context = scope.ServiceProvider.GetRequiredService<MatchOperationsDbContext>();
            var drafts = await context.Set<Contest>().Where(c => c.Id == breakers[7].Id || c.Id == breakers[8].Id).ToListAsync(Ct);
            var dated = drafts.Single(c => c.Id == breakers[7].Id);
            dated.ScheduleDraft(
                ContestSchedule.At(
                    dated.LocalDate!.Value,
                    ContestSchedule.LocalTimeOf(dated.StartsAt!.Value, dated.TimeZone!),
                    dated.TimeZone!,
                    dated.PlannedEndAt!.Value - dated.StartsAt.Value),
                venueId: null);
            drafts.Single(c => c.Id == breakers[8].Id).ScheduleDraft(null, venueId: null);
            await context.SaveChangesAsync(Ct);
        }

        var report = await SeedDemoAsync(App);

        // The date, two grounds, the publication, the reschedule and the postponement.
        report.Seeders.Single(s => s.Key == _seederKey).Outcome.ShouldBe(new SeedOutcome(0, 6, 0));
        await ShouldBeSeededAsync();
    }

    [Fact]
    public async Task Fixtures_a_user_changed_since_are_left_as_they_are()
    {
        await SeedDemoAsync(App);
        var teams = await TeamSlugsAsync();
        var seeded = await ContestsAsync();
        var moved = Single(seeded, teams, _comets, _swifts);
        var postponed = Single(seeded, teams, _ravens, _harriers);
        var draft = seeded.First(c => c.RoundNumber == 10 && c.Participants.Any(p => p.Side == ContestSide.Home && teams[p.TeamId!.Value] == _breakers));
        App.Authorization.AllowAll();
        using (var client = App.CreateClient().AsUser(TenantTestData.StaffId, memberOf: [_kmsaId]))
        {
            client.DefaultRequestHeaders.Add("X-Tenant-Id", _kmsaId.ToString());
            await SendAsync(client, HttpMethod.Post, moved, "cancel", new { reason = "Both teams withdrew from the date" });
            await SendAsync(client, HttpMethod.Post, postponed, "reschedule", new { date = "2027-02-17", time = "16:00", venueId = postponed.VenueId, reason = "New date agreed" });
            await SendAsync(client, HttpMethod.Put, draft, "schedule", new { date = (string?)null, time = (string?)null, venueId = (Guid?)null });
        }

        await using var rerun = WithSeeder(App, new OtherSeeder(_data, order: 65));
        var report = await SeedDemoAsync(rerun);

        report.Seeders.Single(s => s.Key == OtherSeeder.Key).Outcome.ShouldBe(SeedOutcome.None);
        var after = (await ContestsAsync()).ToDictionary(c => c.Id);
        after[moved.Id].Status.ShouldBe(ContestStatus.Cancelled);
        (after[postponed.Id].Status, after[postponed.Id].LocalDate).ShouldBe((ContestStatus.NotStarted, new DateOnly(2027, 2, 17)));
        (after[draft.Id].StartsAt, after[draft.Id].VenueId).ShouldBe((null, null));
    }

    // Checked before anything is written, but for a fixture's round, which is known only once they are generated.
    [Theory]
    [InlineData("\"competition\": \"metro-football-league\"", "\"competition\": \"kampala-unknown-league\"", "kampala-unknown-league/2027", 0)]
    [InlineData("Seeta Hill Sports Field\"", "Seeta Hill Sports\"", "'Seeta Hill Sports' of demo-fixtures.json matches 0", 0)]
    [InlineData("\"team\": \"bunga-breakers-fc-senior-men\"", "\"team\": \"kampala-unknown-fc-senior-men\"", "kampala-unknown-fc-senior-men", 0)]
    [InlineData("\"round\": 2", "\"round\": 3", "isn't in round 3", 90)]
    public async Task A_name_the_tenant_doesnt_hold_stops_the_run_naming_it(string right, string wrong, string named, int generated)
    {
        await using var app = WithSeeder(App, new OtherSeeder(Changed(right, wrong), order: 55));

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(app));

        thrown.Message.ShouldContain(named);
        (await ContestsAsync()).Count.ShouldBe(generated);
    }

    [Fact]
    public async Task A_demo_tenant_that_isnt_active_is_skipped()
    {
        // Everything before the fixtures, then KMSA suspended.
        await using (var stopping = WithSeeder(App, new OtherSeeder(Changed("\"edition\": \"2027\"", "\"edition\": \"2031\""), order: 55)))
        {
            await Should.ThrowAsync<InvalidOperationException>(() => SeedDemoAsync(stopping));
        }

        App.Authorization.AllowAll();
        using (var client = App.CreateClient().AsUser(TenantTestData.StaffId))
        {
            using var suspended = await client.PostAsJsonAsync(
                new Uri($"{TenantTestData.TenantsPath}/{_kmsaId}/suspend", UriKind.Relative), new { reason = "Season fees outstanding" }, Ct);
            suspended.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var report = await SeedDemoAsync(App);

        report.Seeders.Single(s => s.Key == _seederKey).Outcome.ShouldBe(SeedOutcome.None);
        (await ContestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_public_site_shows_the_published_rounds_and_what_changed_but_no_draft()
    {
        await SeedDemoAsync(App);

        // Round 2: one moved to the Sunday; the postponed one stays listed on its Saturday, without a time.
        var saturday = await PublicDayAsync("2027-02-13");
        var sunday = (await PublicDayAsync("2027-02-14")).ShouldHaveSingleItem();
        (sunday.GetProperty("rescheduled").GetBoolean(), sunday.GetProperty("publicNote").GetString())
            .ShouldBe((true, "Moved to Sunday: the ground is waterlogged."));
        saturday.Count.ShouldBe(4);
        var postponed = saturday.Where(f => f.GetProperty("status").GetString() != "NOT_STARTED").ShouldHaveSingleItem();
        (postponed.GetProperty("status").GetString(), postponed.GetProperty("startsAt").ValueKind).ShouldBe(("POSTPONED", JsonValueKind.Null));
        postponed.GetProperty("publicNote").GetString()!.ShouldStartWith("Postponed: ");
        (await PublicDayAsync("2027-04-03")).Count.ShouldBe(5);

        // Round 10's day: dated drafts only.
        (await ContestsAsync()).Count(c => c.LocalDate == new DateOnly(2027, 4, 10)).ShouldBe(5);
        (await PublicDayAsync("2027-04-10")).ShouldBeEmpty();
    }

    /// <summary>The whole result, whichever way it was reached.</summary>
    private async Task ShouldBeSeededAsync()
    {
        var contests = await ContestsAsync();
        var teams = await TeamSlugsAsync();
        var venues = await VenueNamesAsync();
        contests.Count.ShouldBe(90);
        contests.GroupBy(c => c.RoundNumber).Select(g => (g.Key, g.Count())).ShouldBe(Enumerable.Range(1, 18).Select(round => (round, 5)));
        contests.ShouldAllBe(c => c.Publication == (c.RoundNumber <= 9 ? FixturePublication.Published : FixturePublication.Draft));

        var moved = Single(contests, teams, _comets, _swifts);
        var postponed = Single(contests, teams, _ravens, _harriers);
        foreach (var contest in contests.Where(c => c != moved && c != postponed))
        {
            (contest.Status, contest.LocalDate).ShouldBe((ContestStatus.NotStarted, _firstDay.AddDays(7 * (contest.RoundNumber - 1))));
            contest.ScheduleVersion.ShouldBe(contest.RoundNumber <= 9 ? 1 : null);
        }

        contests.Where(c => c.Status == ContestStatus.NotStarted).Max(c => c.LocalDate).ShouldBe(new DateOnly(2027, 6, 5));

        // Every fixture has a ground, Bunga Breakers' at Seeta Hill, and no two start at one ground at one time.
        contests.ShouldAllBe(c => c.VenueId != null);
        var breakers = contests.Where(c => HomeOf(c, teams) == _breakers).ToList();
        breakers.Count.ShouldBe(9);
        breakers.ShouldAllBe(c => venues[c.VenueId!.Value] == "Seeta Hill Sports Field");
        contests.Where(c => c.StartsAt is not null).GroupBy(c => (c.VenueId, c.StartsAt)).ShouldAllBe(g => g.Count() == 1);

        // 14:00 in Kampala.
        (moved.Status, moved.LocalDate, moved.StartsAt, moved.ScheduleVersion)
            .ShouldBe((ContestStatus.NotStarted, new DateOnly(2027, 2, 14), new DateTimeOffset(2027, 2, 14, 11, 0, 0, TimeSpan.Zero), 2));
        moved.ScheduleVersions.Single(v => v.Version == 2).Reason.ShouldBe("Ground waterlogged");
        (postponed.Status, postponed.StartsAt, postponed.ScheduleVersion).ShouldBe((ContestStatus.Postponed, null, 1));
        postponed.StatusChanges.ShouldHaveSingleItem().PublicNote.ShouldNotBeNullOrEmpty();
    }

    private static string HomeOf(Contest contest, Dictionary<Guid, string> teams) =>
        teams[contest.Participants.Single(p => p.Side == ContestSide.Home).TeamId!.Value];

    /// <summary>The round 2 fixture of two teams.</summary>
    private static Contest Single(List<Contest> contests, Dictionary<Guid, string> teams, string home, string away) =>
        contests.Single(c => c.RoundNumber == 2 && HomeOf(c, teams) == home
            && teams[c.Participants.Single(p => p.Side == ContestSide.Away).TeamId!.Value] == away);

    /// <summary>The seeder's file with the first <paramref name="right"/> replaced.</summary>
    private static string Changed(string right, string wrong)
    {
        var at = _data.IndexOf(right, StringComparison.Ordinal);
        at.ShouldBeGreaterThan(-1, right);
        return string.Concat(_data.AsSpan(0, at), wrong, _data.AsSpan(at + right.Length));
    }

    private static async Task SendAsync(HttpClient client, HttpMethod method, Contest contest, string change, object body)
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri($"/api/admin/v1/competitions/{contest.CompetitionId}/editions/{contest.EditionId}/fixtures/{contest.Id}/{change}", UriKind.Relative))
        {
            Content = JsonContent.Create(body),
        };
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<JsonElement>> PublicDayAsync(string date)
    {
        var answer = await App.Server.GetAsync($"{_publicFixtures}?date={date}", "kmsa.localhost");
        answer.Status.ShouldBe(200, answer.Body);
        return [.. answer.Json.GetProperty("items").EnumerateArray()];
    }

    private static Task<SeedReport> SeedDemoAsync(WebApplicationFactory<Program> app) =>
        app.Services.GetRequiredService<SeedRunner>().RunAsync(new SeedRequest(SeedCategory.Demo), Ct);

    /// <summary>The app with one more DEMO seeder.</summary>
    private static WebApplicationFactory<Program> WithSeeder(WebApplicationFactory<Program> app, ISeeder seeder) =>
        app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped(_ => seeder)));

    private async Task<List<Contest>> ContestsAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(_kmsaId);
        return await scope.ServiceProvider.GetRequiredService<MatchOperationsDbContext>().Set<Contest>().AsNoTracking()
            .Include(c => c.Participants).Include(c => c.ScheduleVersions).Include(c => c.StatusChanges).AsSplitQuery()
            .OrderBy(c => c.RoundNumber).ThenBy(c => c.Sequence)
            .ToListAsync(Ct);
    }

    private async Task<Dictionary<Guid, string>> TeamSlugsAsync()
    {
        await using var registry = RegistryTestData.ScopeFor(App.Services, _kmsaId, out var context);
        return await context.Set<Team>().AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Slug, Ct);
    }

    private async Task<Dictionary<Guid, string>> VenueNamesAsync()
    {
        await using var registry = RegistryTestData.ScopeFor(App.Services, _kmsaId, out var context);
        return await context.Set<Venue>().AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Name, Ct);
    }

    private async Task<List<AuditEntry>> FixtureAuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return
        [
            .. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e =>
                e.ActionCode.StartsWith("fixture.", StringComparison.Ordinal) || e.ActionCode.StartsWith("contest.", StringComparison.Ordinal)),
        ];
    }

    /// <summary>The DEMO fixtures seeder over the data given, at the order given, with a checksum of its own.</summary>
    private sealed class OtherSeeder(string data, int order) : ISeeder
    {
        public const string Key = "test.demo.fixtures";

        private readonly DemoFixtureSeeder _seeder = DemoFixtureSeeder.FromData(Encoding.UTF8.GetBytes(data));

        string ISeeder.Key => Key;

        public SeedCategory Category => SeedCategory.Demo;

        public int Order => order;

        public string Checksum { get; } = Guid.NewGuid().ToString("N");

        public Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken) => _seeder.RunAsync(context, cancellationToken);
    }
}
