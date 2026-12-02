using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.CreateStaffAssignment;

/// <summary>
/// Adds a person to a team's staff in a role (S08 D10, D22). Before the lock: the dates against the tenant's today, the
/// team (in the tenant; for a current assignment not disbanded or archived), the role (a <c>staff_roles</c> code of the
/// variant's latest definition) and the person (in the tenant; for a current assignment <c>ACTIVE</c> with a capability
/// for the variant and role in an <c>ACTIVE</c> staff profile). In a transaction holding
/// <c>teamops.staff:&lt;tenantId&gt;</c>: an assignment of the person to the same role in the same team whose dates
/// overlap this one's, open or ended, is <c>STAFF_ASSIGNMENT_EXISTS</c> with <c>current</c>; one ended as added in
/// error counts in no rule (owner, S08-T2 plan). Other roles, and other teams, are free.
/// </summary>
public sealed class CreateStaffAssignmentHandler(
    TeamOperationsDbContext context,
    ITeamDirectory teams,
    IPeopleDirectory people,
    ISportDefinitions definitions,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public const string CurrentExtension = "current";

    public async Task<(Guid? AssignmentId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid teamId, CreateStaffAssignmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A staff assignment is created under the request's tenant.");
        audit.Describe(StaffAssignmentsEndpoints.EntityType);

        var today = await tenantToday.GetAsync(cancellationToken);
        var start = request.StartDate ?? today;
        if (start > today)
        {
            return Refuse(TeamOperationsErrors.StaffAssignmentStartInFuture, "startDate");
        }

        if (request.EndDate is { } endDate && (endDate < start || endDate > today))
        {
            return Refuse(TeamOperationsErrors.StaffAssignmentDatesInvalid, "endDate");
        }

        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return Refuse(TeamOperationsErrors.StaffAssignmentTeamNotFound);
        }

        // A past assignment records history: a team that has since disbanded or been archived takes one (as players).
        if (!request.IsPast() && team.Status is TeamStatus.Disbanded or TeamStatus.Archived)
        {
            return Refuse(TeamOperationsErrors.StaffAssignmentTeamUnavailable);
        }

        var role = request.Role!;
        var definition = await definitions.GetAsync(team.Variant, version: null, cancellationToken);
        if (definition is null || !definition.StaffRoles.Any(r => string.Equals(r.Code, role, StringComparison.Ordinal)))
        {
            return Refuse(TeamOperationsErrors.StaffAssignmentRoleUnknown, "role");
        }

        var personId = request.PersonId!.Value;
        if (await PersonRefusalAsync(personId, team.Variant, role, request.IsPast(), cancellationToken) is { } personRefusal)
        {
            return (null, personRefusal.ToProblem());
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await StaffChanges.LockAsync(context, tenantId, cancellationToken);

        // Read after the lock: a new statement, so in READ COMMITTED it sees every assignment committed before it.
        var sameRole = await context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => a.TeamId == teamId && a.PersonId == personId && a.Role == role)
            .Where(a => a.EndReason != MembershipEndReason.AddedInError)
            .ToListAsync(cancellationToken);
        if (sameRole.Where(a => a.Overlaps(start, request.EndDate)).OrderBy(a => a.IsOpen ? 0 : 1).ThenByDescending(a => a.StartDate)
                .FirstOrDefault() is { } current)
        {
            return (null, Exists(current));
        }

        var now = timeProvider.GetUtcNow();
        var assignment = request.IsPast()
            ? StaffAssignment.RecordPast(
                teamId, personId, team.Variant, role, start,
                new StaffAssignmentEnding(request.EndDate!.Value, request.EndReason!.Value, Note(request.EndNote)),
                MembershipSource.Manual, actor, now)
            : StaffAssignment.Start(teamId, personId, team.Variant, role, start, MembershipSource.Manual, actor, now);
        context.Add(assignment);
        audit.Describe(entityId: assignment.Id);
        try
        {
            var saved = await context.SaveChangesResultAsync(cancellationToken);
            if (saved.IsFailure)
            {
                return (null, saved.Error.ToProblem());
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: StaffAssignmentConfiguration.OpenIndex,
        })
        {
            // Not reachable while every create holds the lock; kept so a missed lock can't answer 500 (D12).
            return Refuse(TeamOperationsErrors.StaffAssignmentExists, "role");
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (assignment.Id, null);
    }

    private static (Guid?, ProblemHttpResult?) Refuse(Error error, string? field = null) =>
        (null, new FieldRefusal(error, field).ToProblem());

    private static string? Note(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static ProblemHttpResult Exists(StaffAssignment current)
    {
        var problem = new FieldRefusal(TeamOperationsErrors.StaffAssignmentExists, "role").ToProblem();
        problem.ProblemDetails.Extensions[CurrentExtension] = CurrentStaffAssignmentResponse.From(current);
        return problem;
    }

    // As players' D3: a past assignment only needs the person to exist; a current one an active person with an active
    // staff profile holding a capability for the role in the variant.
    private async Task<FieldRefusal?> PersonRefusalAsync(
        Guid personId, string variant, string role, bool isPast, CancellationToken cancellationToken)
    {
        var person = (await people.GetSummariesAsync([personId], cancellationToken)).SingleOrDefault();
        if (person is null || (!isPast && person.Status != PersonStatus.Active))
        {
            return new(TeamOperationsErrors.StaffAssignmentPersonUnavailable, "personId");
        }

        if (isPast)
        {
            return null;
        }

        var profiles = (await people.GetRoleProfilesAsync([personId], variant, cancellationToken)).SingleOrDefault();
        var capable = profiles is not null && profiles.StaffCapabilities.Any(c =>
            string.Equals(c.Role, role, StringComparison.Ordinal) && c.Status == RoleProfileStatus.Active);
        return capable ? null : new(TeamOperationsErrors.StaffAssignmentCapabilityRequired, "personId");
    }
}
