using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// Conflicts on the fixtures' reads (S10 D10, D11, D19): what a draft is compared with, the policy's severity, what a
/// conflict says of the other fixture, the list's filter and the rounds' count.
/// </summary>
public sealed class FixtureConflictTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly string[] _sides = ["home", "away"];

    [Fact]
    public async Task A_team_twice_at_once_and_a_ground_booked_twice_are_flagged_on_both_drafts()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");

        // The first round's two fixtures share no team; the second round's first shares one with each.
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00", ground);
        await ScheduleAsync(setup, contests[1].Id, "2027-02-06", "14:00", ground);
        var third = await ScheduleAsync(setup, contests[2].Id, "2027-02-06", "15:00");
        await ScheduleAsync(setup, contests[3].Id, "2027-02-13", "14:00", ground);

        Conflicts(third).ShouldBe(
            [("ENTRANT_OVERLAP", "REFUSE", contests[0].Id), ("ENTRANT_OVERLAP", "REFUSE", contests[1].Id)], ignoreOrder: true);
        var listed = Items(await ReadAsync(setup)).ToDictionary(Id);
        listed[contests[2].Id].GetRawText().ShouldBe(third.GetRawText());
        Conflicts(listed[contests[0].Id]).ShouldBe(
            [("ENTRANT_OVERLAP", "REFUSE", contests[2].Id), ("VENUE_OVERLAP", "WARN", contests[1].Id)]);
        Conflicts(listed[contests[3].Id]).ShouldBeEmpty();

        // The filter keeps the three, page by page, and the rounds count them.
        (await FilteredAsync(setup, limit: 2)).ShouldBe([contests[0].Id, contests[1].Id, contests[2].Id], ignoreOrder: true);
        Items(await ReadAsync(setup, "/rounds")).Select(r => r.GetProperty("conflicts").GetInt32()).ShouldBe([2, 1, 0, 0, 0, 0]);
    }

    // D10: a competition manager never learns of another edition's drafts.
    [Fact]
    public async Task Another_edition_s_fixtures_clash_once_published_and_its_drafts_are_never_shown()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var cup = await SecondEditionAsync(setup);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        var (mine, theirs) = (Id(Items(await ReadAsync(setup))[0]), Id(Items(await ReadAsync(cup))[0]));
        await ScheduleAsync(cup, theirs, "2027-02-06", "14:30", ground);

        Conflicts(await ScheduleAsync(setup, mine, "2027-02-06", "14:00", ground)).ShouldBeEmpty();
        (await FilteredAsync(setup)).ShouldBeEmpty();

        await PublishInPlaceAsync(setup, theirs, "NOT_STARTED");
        var read = await ReadAsync(setup, $"/{mine}");
        Conflicts(read).ShouldBe([("ENTRANT_OVERLAP", "REFUSE", theirs), ("VENUE_OVERLAP", "WARN", theirs)]);
        var other = Items(read, "conflicts")[0].GetProperty("other");
        (Text(other, "competitionName"), Text(other, "editionLabel"), Text(other.GetProperty("schedule"), "localDate"), Text(other.GetProperty("schedule"), "localTime"))
            .ShouldBe(("Kampala Metro Cup", "2027", "2027-02-06", "14:30"));
        _sides.Select(side => Text(other.GetProperty(side).GetProperty("team"), "name"))
            .ShouldBe(TeamNames.Take(2), ignoreOrder: true);

        // The published one lists none itself, and one that is off clashes with nothing.
        Conflicts(await ReadAsync(cup, $"/{theirs}")).ShouldBeEmpty();
        foreach (var status in new[] { "POSTPONED", "CANCELLED" })
        {
            await PublishInPlaceAsync(setup, theirs, status);
            Conflicts(await ReadAsync(setup, $"/{mine}")).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task The_edition_s_own_published_fixture_clashes_until_it_is_off()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00");
        await ScheduleAsync(setup, contests[1].Id, "2027-02-06", "15:00");

        await PublishInPlaceAsync(setup, contests[0].Id, "NOT_STARTED");
        Conflicts(await ReadAsync(setup, $"/{contests[1].Id}")).ShouldBe([("ENTRANT_OVERLAP", "REFUSE", contests[0].Id)]);
        await PublishInPlaceAsync(setup, contests[0].Id, "POSTPONED");
        Conflicts(await ReadAsync(setup, $"/{contests[1].Id}")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_tenant_s_policy_sets_the_gaps_and_severities()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);

        // Two days apart: only a longer gap flags them, also when the other is found through the widened days.
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00");
        Conflicts(await ScheduleAsync(setup, contests[1].Id, "2027-02-08", "14:00")).ShouldBeEmpty();
        using var changed = await setup.Owner.PutAsJsonAsync(
            "/api/admin/v1/fixture-policies",
            new { entrantConflict = "WARN", entrantGapMinutes = 2880, venueConflict = "REFUSE", venueBufferMinutes = 0, version = 0 },
            Ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));

        Conflicts(await ReadAsync(setup, $"/{contests[1].Id}")).ShouldBe([("ENTRANT_OVERLAP", "WARN", contests[0].Id)]);
        Conflicts(await ReadAsync(setup, $"/{contests[0].Id}")).ShouldBe([("ENTRANT_OVERLAP", "WARN", contests[1].Id)]);
    }

    [Fact]
    public async Task A_closed_ground_that_lists_no_sport_and_a_day_outside_the_edition_are_flagged()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var venue = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Kiwatule Meadow");
        // The venue is judged without a date too.
        Conflicts(await ScheduleAsync(setup, contest, null, null, venue.Id)).ShouldBe([("VENUE_VARIANT_UNLISTED", "WARN", null)]);
        await ScheduleAsync(setup, contest, "2027-02-05", "14:00", venue.Id);
        await PostOkAsync(setup.Owner, VenueRequests.VenueStatusPath(venue.Id), new { status = "CLOSED", reason = "Sold for housing" });

        Conflicts(await ReadAsync(setup, $"/{contest}")).ShouldBe(
            [("VENUE_UNAVAILABLE", "WARN", null), ("VENUE_VARIANT_UNLISTED", "WARN", null), ("OUTSIDE_EDITION", "WARN", null)]);
    }

    [Fact]
    public async Task A_final_before_its_semi_final_ends_is_flagged_and_names_it()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-13", "14:00");
        await ScheduleAsync(setup, contests[1].Id, "2027-02-06", "14:00");

        var final = await ScheduleAsync(setup, contests[2].Id, "2027-02-07", "14:00");
        Conflicts(final).ShouldBe([("BEFORE_FEEDER", "WARN", contests[0].Id)]);

        // Read from the semi-final's side, nothing is wrong with it.
        (await FilteredAsync(setup)).ShouldBe([contests[2].Id]);
        Conflicts(await ScheduleAsync(setup, contests[2].Id, "2027-02-20", "14:00")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("false")]
    [InlineData("1")]
    public async Task The_conflicts_filter_takes_only_true(string value)
    {
        var setup = await SetUpAsync(entrants: 0);

        using var response = await setup.Owner.GetAsync($"{FixturesPath(setup)}?conflicts={value}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        Text(await response.Content.ReadFromJsonAsync<JsonElement>(Ct), "code").ShouldBe("VALIDATION_INVALID_QUERY");
    }

    private static List<(string?, string?, Guid?)> Conflicts(JsonElement fixture) =>
    [
        .. Items(fixture, "conflicts").Select(c =>
            (Text(c, "code"), Text(c, "severity"), c.GetProperty("other") is { ValueKind: JsonValueKind.Object } other ? Id(other) : (Guid?)null)),
    ];

    /// <summary>The fixtures <c>conflicts=true</c> gives, over every page.</summary>
    private static async Task<List<Guid>> FilteredAsync(Setup setup, int limit = 50)
    {
        var (read, cursor) = (new List<Guid>(), (string?)null);
        do
        {
            var page = await ReadAsync(setup, $"?conflicts=true&limit={limit}{(cursor is null ? null : $"&cursor={cursor}")}");
            read.AddRange(Items(page).Select(Id));
            cursor = page.GetProperty("page").GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && read.Count < 100);

        return read;
    }

    private async Task<Guid> GroundAsync(Setup setup, string name) =>
        (await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, name, supportedVariants: [Football])).Id;

    /// <summary>Another competition of the tenant with the same teams and generated drafts.</summary>
    private static async Task<Setup> SecondEditionAsync(Setup setup)
    {
        var league = await LeagueAsync(setup.Owner, "Kampala Metro Cup");
        var edition = IdOf(await CreateEditionAsync(setup.Owner, league, Edition2027()));
        var registrations = new List<Guid>();
        foreach (var team in setup.Teams)
        {
            registrations.Add(IdOf(await EnterTeamAsync(setup.Owner, league, edition, team)));
        }

        var second = setup with { League = league, Edition = edition, Registrations = registrations };
        await PublishAsync(second);
        await GenerateAsync(second);
        return second;
    }

    /// <summary>Publishes a dated contest as it is, as T3 will do it.</summary>
    private Task PublishInPlaceAsync(Setup setup, Guid contestId, string status) =>
        ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             UPDATE operations.contests SET publication = 'PUBLISHED', status = {status}, published_at = now(), schedule_version = 1
             WHERE id = {contestId}
             """,
            Ct));
}
