using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>S11 D17: the tables take all ten statuses and nothing else.</summary>
public sealed class ContestStatusConstraintTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task The_tables_take_every_status_and_no_other()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;

        foreach (var status in Enum.GetValues<ContestStatus>())
        {
            var stored = EnumColumns.UpperSnake<ContestStatus>().ConvertToProvider(status).ShouldBeOfType<string>();
            await PublishContestAsync(setup, contest, stored);
            (await ContestsAsync(setup.Tenant))[0].Status.ShouldBe(status);
            await AddChangeAsync(setup, contest, stored, status == ContestStatus.Closed ? "ENDED" : "CLOSED");
        }

        (await Should.ThrowAsync<PostgresException>(() => PublishContestAsync(setup, contest, "HALF_TIME")))
            .ConstraintName.ShouldBe("ck_contests_status");
        (await Should.ThrowAsync<PostgresException>(() => AddChangeAsync(setup, contest, "LIVE", "HALF_TIME")))
            .ConstraintName.ShouldBe("ck_contest_status_changes_statuses");
    }

    private Task AddChangeAsync(Setup setup, Guid contestId, string from, string to) =>
        ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO operations.contest_status_changes
               (id, tenant_id, contest_id, from_status, to_status, reason, actor_kind, actor_id, occurred_at, created_at, created_by)
             VALUES ({Guid.CreateVersion7()}, {setup.Tenant}, {contestId}, {from}, {to}, 'Heavy rain', 'SYSTEM', {Guid.Empty}, now(), now(), {Guid.Empty})
             """,
            Ct));
}
