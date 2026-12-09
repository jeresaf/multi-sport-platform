using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Members;

/// <summary>
/// <see cref="ITeamMembers"/> over the scope's tenant (query filter and RLS). Void memberships and assignments (ended as
/// added in error, Q68) are left out of every answer.
/// </summary>
public sealed class TeamMembers(TeamOperationsDbContext context) : ITeamMembers
{
    public async Task<IReadOnlyList<TeamPlayer>> GetPlayersAsync(Guid teamId, DateOnly onDate, CancellationToken cancellationToken)
    {
        var rows = await Players()
            .Where(m => m.TeamId == teamId && m.StartDate <= onDate && (m.EndDate == null || m.EndDate >= onDate))
            .ToListAsync(cancellationToken);
        return [.. rows
            .OrderBy(m => m.ShirtNumber is null ? 1 : 0)
            .ThenBy(m => m.ShirtNumber is { } number ? ShirtNumbers.ValueOf(number) : 0)
            .ThenBy(m => m.StartDate)
            .ThenBy(m => m.Id)
            .Select(ToPlayer)];
    }

    public async Task<IReadOnlyList<TeamStaffMember>> GetStaffAsync(Guid teamId, DateOnly onDate, CancellationToken cancellationToken)
    {
        var rows = await Staff()
            .Where(a => a.TeamId == teamId && a.StartDate <= onDate && (a.EndDate == null || a.EndDate >= onDate))
            .ToListAsync(cancellationToken);
        return [.. rows
            .OrderBy(a => a.Role, StringComparer.Ordinal)
            .ThenBy(a => a.StartDate)
            .ThenBy(a => a.Id)
            .Select(ToStaffMember)];
    }

    public async Task<PersonTeamHistory> GetHistoryAsync(Guid personId, CancellationToken cancellationToken)
    {
        var players = await Players().Where(m => m.PersonId == personId).ToListAsync(cancellationToken);
        var staff = await Staff().Where(a => a.PersonId == personId).ToListAsync(cancellationToken);
        return new PersonTeamHistory(
            personId,
            [.. players.OrderByDescending(m => m.StartDate).ThenByDescending(m => m.Id).Select(ToPlayer)],
            [.. staff.OrderByDescending(a => a.StartDate).ThenByDescending(a => a.Id).Select(ToStaffMember)]);
    }

    private IQueryable<PlayerMembership> Players() =>
        context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => m.EndReason == null || m.EndReason != MembershipEndReason.AddedInError);

    private IQueryable<StaffAssignment> Staff() =>
        context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => a.EndReason == null || a.EndReason != MembershipEndReason.AddedInError);

    private static TeamPlayer ToPlayer(PlayerMembership m) => new(
        m.Id, m.TeamId, m.PersonId, m.Variant, MembershipStatuses.From(m.Status), m.StartDate, m.EndDate, m.Position,
        m.ShirtNumber, m.IsLoan);

    private static TeamStaffMember ToStaffMember(StaffAssignment a) => new(
        a.Id, a.TeamId, a.PersonId, a.Variant, a.Role, MembershipStatuses.From(a.Status), a.StartDate, a.EndDate);
}
