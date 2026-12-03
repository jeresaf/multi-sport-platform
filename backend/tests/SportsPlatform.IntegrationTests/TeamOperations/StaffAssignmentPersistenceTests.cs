using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// The staff tables as migrated (S08 D10, D12; review #151 R1): the handler answers <c>STAFF_ASSIGNMENT_EXISTS</c> for a
/// violation of the open-assignment index it names, so the model's name and the database's must be the same; the end
/// reasons leave out <c>LOAN_RETURNED</c> (owner, S08-T2 plan).
/// </summary>
public sealed class StaffAssignmentPersistenceTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _openIndex = "ux_staff_assignments_tenant_id_team_id_person_id_role_open";

    [Fact]
    public async Task The_open_assignment_index_is_named_as_the_handler_expects_and_is_partial_on_open_assignments()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var index = context.Model.FindEntityType(typeof(StaffAssignment))!.GetIndexes()
            .Single(i => i.IsUnique && i.GetFilter() is not null);

        index.GetDatabaseName().ShouldBe(_openIndex);
        index.GetFilter().ShouldBe("end_date IS NULL");
        var definitions = await QueryAsync(
            DatabaseRoles.App,
            $"SELECT indexdef FROM pg_indexes WHERE schemaname = 'teamops' AND indexname = '{_openIndex}'",
            reader => reader.GetString(0));
        definitions.ShouldHaveSingleItem().ShouldBe(
            $"CREATE UNIQUE INDEX {_openIndex} ON teamops.staff_assignments USING btree (tenant_id, team_id, person_id, role) WHERE (end_date IS NULL)");
    }

    [Fact]
    public async Task The_end_reasons_of_a_staff_assignment_leave_out_a_loan_return()
    {
        var definitions = await QueryAsync(
            DatabaseRoles.App,
            "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_staff_assignments_end_reason'",
            reader => reader.GetString(0));

        var definition = definitions.ShouldHaveSingleItem();
        definition.ShouldContain("'ADDED_IN_ERROR'");
        definition.ShouldContain("'RELEASED'");
        definition.ShouldNotContain("LOAN_RETURNED");
    }
}
