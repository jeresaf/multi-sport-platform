using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Features.Invitations.LookupInvitation;
using SportsPlatform.Modules.MatchOperations.Domain;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.InvitationRequests;
using static SportsPlatform.IntegrationTests.Identity.MemberRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// The <c>CONTEST</c> scope (S11-T2b1; D1): under its competition and not its teams, a role can be held at a published
/// contest that isn't over or off, and every published one is named.
/// </summary>
public sealed class ContestScopeTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _patrickEmail = "patrick.opio@kmsa.example";

    // Spec T2: an owner assigns and invites at a contest; the invitation names it.
    [Fact]
    public async Task A_scorer_is_assigned_or_invited_at_a_contest_and_the_invitation_names_it()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var isaac = await CreateMemberAsync(App.Services, setup.Tenant, "isaac.mugisha@kmsa.example", Ct);

        using var assigned = await AssignAsync(setup, isaac.MembershipId, contest.Id);
        using var again = await AssignAsync(setup, isaac.MembershipId, contest.Id);
        using var manager = await AssignAsync(setup, isaac.MembershipId, contest.Id, IdentityRoles.CompetitionManager);
        using var invited = await InviteAsync(setup, contest.Id);

        assigned.StatusCode.ShouldBe(HttpStatusCode.Created, await assigned.Content.ReadAsStringAsync(Ct));
        (await assigned.ReadMemberAsync(Ct)).Roles.Select(r => (r.RoleCode, r.ScopeType, r.ScopeId))
            .ShouldBe([(IdentityRoles.Scorer, AssignmentScope.Contest, contest.Id)]);
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "AUTH_ROLE_ALREADY_ASSIGNED");
        await manager.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "AUTH_ROLE_NOT_ASSIGNABLE");
        invited.StatusCode.ShouldBe(HttpStatusCode.Created, await invited.Content.ReadAsStringAsync(Ct));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        using var anonymous = App.CreateClient();
        using var lookup = await anonymous.LookupInvitationAsync(TokenOf(App.Emails.Sent[^1]), Ct);
        (await lookup.Content.ReadFromJsonAsync<LookupInvitationResponse>(Json, Ct)).ShouldNotBeNull().Roles
            .ShouldBe([new(IdentityRoles.Scorer, AssignmentScope.Contest, contest.Id, $"{NameOf(setup, contest)}, 6 February 2027")]);
    }

    // Spec T2: a cancelled contest takes no role, nor one that is over, a draft, unknown or another tenant's.
    [Fact]
    public async Task Only_a_published_contest_that_isnt_over_or_off_takes_a_role()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var (contest, draft) = (contests[0].Id, contests[1].Id);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contest } });
        var isaac = await CreateMemberAsync(App.Services, setup.Tenant, "isaac.mugisha@kmsa.example", Ct);
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await ExistsAsync(elssc, contest)).ShouldBeFalse();
        (await ExistsAsync(setup.Tenant, draft)).ShouldBeFalse();
        (await ExistsAsync(setup.Tenant, Guid.CreateVersion7())).ShouldBeFalse();
        foreach (var (status, takes) in new[]
                 {
                     ("NOT_STARTED", true), ("DELAYED", true), ("LIVE", true), ("INTERRUPTED", true), ("SUSPENDED", true),
                     ("ENDED", false), ("CLOSED", false), ("ABANDONED", false), ("CANCELLED", false),
                 })
        {
            await SetStatusAsync(setup, contest, status);
            (await ExistsAsync(setup.Tenant, contest)).ShouldBe(takes, status);
        }

        // Last CANCELLED: what the owner is answered.
        foreach (var refused in new[] { contest, draft })
        {
            using var assign = await AssignAsync(setup, isaac.MembershipId, refused);
            using var invite = await InviteAsync(setup, refused);
            FieldsOf(await assign.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTH_SCOPE_NOT_FOUND")).ShouldBe(["scopeId"]);
            FieldsOf(await invite.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTH_SCOPE_NOT_FOUND")).ShouldBe(["roles[0].scopeId"]);
        }

        await SetStatusAsync(setup, contest, "NOT_STARTED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        (await ExistsAsync(setup.Tenant, contest)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_postponed_contest_takes_a_role_and_keeps_the_day_it_had_in_its_name()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest.Id}/postpone", new { reason = "The ground is flooded" });

        (await ExistsAsync(setup.Tenant, contest.Id)).ShouldBeTrue();
        (await InChainAsync(setup.Tenant, chain => chain.GetNamesAsync([contest.Id], Ct)))
            .ShouldBe(new Dictionary<Guid, string> { [contest.Id] = $"{NameOf(setup, contest)}, 6 February 2027" });
    }

    // D1: the competition alone is above a contest: a team manager's actions don't reach their team's contests.
    [Fact]
    public async Task Above_a_published_contest_is_its_competition_and_never_its_teams()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contests[0].Id } });
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await AncestorsAsync(setup.Tenant, contests[0].Id)).ShouldBe([new ScopeRef(AssignmentScope.Competition, setup.League)]);
        (await AncestorsAsync(setup.Tenant, contests[1].Id)).ShouldBeEmpty("a draft");
        (await AncestorsAsync(elssc, contests[0].Id)).ShouldBeEmpty("another tenant's");
        await SetStatusAsync(setup, contests[0].Id, "CLOSED");
        (await AncestorsAsync(setup.Tenant, contests[0].Id)).ShouldHaveSingleItem("whatever its status");
    }

    // Whatever their status: an assignment stays, and is named, when its contest is over. Drafts aren't named.
    [Fact]
    public async Task Published_contests_are_named_and_a_slot_by_the_pairing_that_fills_it()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        var r = setup.Registrations;
        await PublishAsync(setup, new { order = new Guid?[] { r[0], r[1], r[2], r[3] } });
        await GenerateAsync(setup);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var final = contests.Last(c => c.Participants.All(p => p.Kind == ParticipantKind.WinnerOf));
        var semi = contests.First(c => c.Participants.All(p => p.TeamId is not null));
        var draft = contests.First(c => c.Id != final.Id && c.Id != semi.Id);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { final.Id, semi.Id } });
        await SetStatusAsync(setup, semi.Id, "CANCELLED");

        var names = await InChainAsync(
            setup.Tenant, chain => chain.GetNamesAsync([final.Id, semi.Id, draft.Id, Guid.CreateVersion7()], Ct));

        names.ShouldBe(
            new Dictionary<Guid, string>
            {
                [final.Id] = "Winner of Semi finals, pairing 1 v Winner of Semi finals, pairing 2, 13 February 2027",
                [semi.Id] = $"{NameOf(setup, semi)}, 6 February 2027",
            },
            ignoreOrder: true);
        (await InChainAsync(setup.Tenant, chain => chain.GetNamesAsync([], Ct))).ShouldBeEmpty();
    }

    private static string NameOf(Setup setup, Contest contest)
    {
        return $"{TeamOf(ContestSide.Home)} v {TeamOf(ContestSide.Away)}";

        string TeamOf(ContestSide side) => TeamNames[setup.Teams.IndexOf(contest.Participants.Single(p => p.Side == side).TeamId!.Value)];
    }

    private static Task<HttpResponseMessage> AssignAsync(Setup setup, Guid membershipId, Guid contestId, string? role = null) =>
        setup.Owner.PostAsJsonAsync(
            $"{MemberPath(membershipId)}/roles", new { roleCode = role ?? IdentityRoles.Scorer, scopeType = "CONTEST", scopeId = contestId }, Ct);

    private static Task<HttpResponseMessage> InviteAsync(Setup setup, Guid contestId) => setup.Owner.PostAsJsonAsync(
        InvitationsPath,
        new { email = _patrickEmail, roles = new[] { new { code = IdentityRoles.Scorer, scopeType = "CONTEST", scopeId = contestId } } },
        Ct);

    private static List<string?> FieldsOf(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateArray().Select(error => error.GetProperty("field").GetString())];

    private Task SetStatusAsync(Setup setup, Guid contestId, string status) => ExecuteAsync(setup.Tenant, context =>
        context.Database.ExecuteSqlAsync($"UPDATE operations.contests SET status = {status} WHERE id = {contestId}", Ct));

    private Task<bool> ExistsAsync(Guid tenant, Guid contestId) => InChainAsync(tenant, chain => chain.ExistsAsync(contestId, Ct));

    private Task<IReadOnlyList<ScopeRef>> AncestorsAsync(Guid tenant, Guid contestId) =>
        InChainAsync(tenant, chain => chain.GetAncestorsAsync(contestId, Ct));

    private async Task<T> InChainAsync<T>(Guid tenant, Func<IScopeChainProvider, Task<T>> ask)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant);
        return await ask(scope.ServiceProvider.GetServices<IScopeChainProvider>().Single(p => p.ResourceType == AssignmentScope.Contest));
    }
}
