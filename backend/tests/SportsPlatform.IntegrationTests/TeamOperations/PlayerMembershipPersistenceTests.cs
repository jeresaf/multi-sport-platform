using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// The open-membership index (S08 D2, D12): the handler answers <c>PLAYER_MEMBERSHIP_EXISTS</c> for a violation of the
/// index it names, so the model's name and the migrated database's must be the same (review #148 R3).
/// </summary>
public sealed class PlayerMembershipPersistenceTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _openIndex = "ux_player_memberships_tenant_id_team_id_person_id_open";

    [Fact]
    public async Task The_open_membership_index_is_named_as_the_handler_expects_and_is_partial_on_open_memberships()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var index = context.Model.FindEntityType(typeof(PlayerMembership))!.GetIndexes()
            .Single(i => i.IsUnique && i.GetFilter() is not null);

        index.GetDatabaseName().ShouldBe(_openIndex);
        index.GetFilter().ShouldBe("end_date IS NULL");
        var definitions = await QueryAsync(
            DatabaseRoles.App,
            $"SELECT indexdef FROM pg_indexes WHERE schemaname = 'teamops' AND indexname = '{_openIndex}'",
            reader => reader.GetString(0));
        definitions.ShouldHaveSingleItem().ShouldBe(
            $"CREATE UNIQUE INDEX {_openIndex} ON teamops.player_memberships USING btree (tenant_id, team_id, person_id) WHERE (end_date IS NULL)");
    }
}
