using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// A competition's lifecycle (S09-T1a; D2, Q76): every move allowed or refused, the history row and the audit entry with
/// the reason, the reason required, the name checked again on unarchive, and the history read.
/// </summary>
public sealed class CompetitionLifecycleTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    private const string _reason = "No season this year";

    private static readonly Dictionary<CompetitionStatus, string> _codes = new()
    {
        [CompetitionStatus.Active] = "ACTIVE",
        [CompetitionStatus.Inactive] = "INACTIVE",
        [CompetitionStatus.Archived] = "ARCHIVED",
    };

    private static readonly HashSet<(CompetitionStatus From, CompetitionStatus To)> _allowed =
    [
        (CompetitionStatus.Active, CompetitionStatus.Inactive),
        (CompetitionStatus.Active, CompetitionStatus.Archived),
        (CompetitionStatus.Inactive, CompetitionStatus.Active),
        (CompetitionStatus.Inactive, CompetitionStatus.Archived),
        (CompetitionStatus.Archived, CompetitionStatus.Inactive),
    ];

    public static TheoryData<CompetitionStatus, CompetitionStatus> Moves()
    {
        var moves = new TheoryData<CompetitionStatus, CompetitionStatus>();
        foreach (var from in Enum.GetValues<CompetitionStatus>())
        {
            foreach (var to in Enum.GetValues<CompetitionStatus>())
            {
                moves.Add(from, to);
            }
        }

        return moves;
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public async Task Each_move_is_allowed_or_refused_as_the_machine_says(CompetitionStatus from, CompetitionStatus to)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League", status: from);

        using var response = await owner.PostAsJsonAsync(CompetitionStatusPath(league.Id), new { status = _codes[to], reason = _reason }, Ct);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldHaveSingleItem();
        (entry.ActionCode, entry.EntityType, entry.EntityId, entry.Reason)
            .ShouldBe(("competition.status.change", "Competition", league.Id, _reason));
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        var saved = await context.Set<Competition>().AsNoTracking().Include(c => c.StatusHistory).SingleAsync(Ct);
        if (_allowed.Contains((from, to)))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe(_codes[to]);
            saved.Status.ShouldBe(to);
            saved.StatusHistory.ShouldContain(c => c.FromStatus == from && c.ToStatus == to && c.Reason == _reason);
            entry.Outcome.ShouldBe(AuditOutcome.Success);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_STATUS_INVALID");
            saved.Status.ShouldBe(from);
            saved.StatusHistory.Count.ShouldBe(from == CompetitionStatus.Active ? 1 : 2);
            entry.ErrorCode.ShouldBe("COMPETITION_STATUS_INVALID");
        }
    }

    // Owner, S09-T1a plan: every move needs a reason, as a team's.
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData(501)]
    public async Task Every_move_needs_a_reason(object? reason)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var response = await owner.PostAsJsonAsync(
            CompetitionStatusPath(league.Id), new { status = "INACTIVE", reason = reason is int length ? new string('r', length) : reason }, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        PeopleRequests.Fields(problem).ShouldBe([("reason", "VALIDATION_REASON_REQUIRED")]);
        (await owner.ReadJsonAsync(CompetitionPath(league.Id), Ct)).GetProperty("status").GetString().ShouldBe("ACTIVE");
    }

    // Unarchiving brings the name back among those that must differ (D2).
    [Fact]
    public async Task Unarchiving_is_refused_while_another_competition_of_the_variant_has_the_name()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var archived = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League", status: CompetitionStatus.Archived);
        var current = await CreateCompetitionAsync(owner, MetroFootballLeague());

        using var refused = await owner.PostAsJsonAsync(
            CompetitionStatusPath(archived.Id), new { status = "INACTIVE", reason = "Brought back for the anniversary" }, Ct);

        var problem = await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_NAME_TAKEN");
        problem.GetProperty("heldBy").GetProperty("id").GetGuid().ShouldBe(current.GetProperty("id").GetGuid());

        await MoveCompetitionAsync(owner, current.GetProperty("id").GetGuid(), "ARCHIVED", "Replaced by the old league");
        var unarchived = await MoveCompetitionAsync(owner, archived.Id, "INACTIVE", "Brought back for the anniversary");
        unarchived.GetProperty("status").GetString().ShouldBe("INACTIVE");
    }

    [Fact]
    public async Task The_history_is_read_newest_first_with_its_reasons()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await CreateCompetitionAsync(owner, MetroFootballLeague());
        var id = league.GetProperty("id").GetGuid();
        await MoveCompetitionAsync(owner, id, "INACTIVE", _reason);
        App.Clock.Advance(TimeSpan.FromDays(1));
        await MoveCompetitionAsync(owner, id, "ARCHIVED", "Replaced by the new league");

        var history = await owner.ReadJsonAsync(CompetitionStatusChangesPath(id), Ct);

        var items = history.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => (i.GetProperty("fromStatus").GetString(), i.GetProperty("toStatus").GetString(), i.GetProperty("reason").GetString()))
            .ShouldBe(
            [
                ("INACTIVE", "ARCHIVED", "Replaced by the new league"),
                ("ACTIVE", "INACTIVE", _reason),
                (null, "ACTIVE", null),
            ]);
        items[0].GetProperty("actorKind").GetString().ShouldBe("USER");

        using var unknown = await owner.GetAsync(CompetitionStatusChangesPath(Guid.CreateVersion7()), Ct);
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
    }

    // D1: each root of the module answers its own conflict code.
    [Fact]
    public void Every_aggregate_root_of_the_module_has_its_own_conflict_code()
    {
        using var scope = ScopeFor(App.Services, Guid.CreateVersion7(), out var context);

        var roots = context.Model.GetEntityTypes()
            .Select(entityType => entityType.ClrType)
            .Where(type => type.IsSubclassOf(typeof(AggregateRoot)))
            .ToList();

        roots.ShouldNotBeEmpty();
        roots.ShouldAllBe(type => CompetitionsConcurrencyConflicts.For(type) != null);
    }
}
