using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;

/// <summary>
/// One membership of a team with its status history (S08 D17). A membership of another team is not found under this
/// team's route (D12).
/// </summary>
public sealed class GetPlayerMembershipHandler(TeamOperationsDbContext context, IPeopleDirectory people)
{
    public async Task<Result<PlayerMembershipResponse>> HandleAsync(Guid teamId, Guid membershipId, CancellationToken cancellationToken)
    {
        var found = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => m.Id == membershipId && m.TeamId == teamId)
            .Include(m => m.StatusHistory)
            .Select(m => new { Membership = m, Version = EF.Property<uint>(m, AuditColumns.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return TeamOperationsErrors.PlayerMembershipNotFound;
        }

        var m = found.Membership;
        var person = (await people.GetSummariesAsync([m.PersonId], cancellationToken)).Single();
        return Result.Success(new PlayerMembershipResponse(
            m.Id,
            m.TeamId,
            MemberPersonResponse.From(person),
            m.Variant,
            m.StartDate,
            m.EndDate,
            m.Status,
            m.EndReason,
            m.EndNote,
            m.Position,
            m.ShirtNumber,
            m.IsLoan,
            m.Source,
            [.. m.StatusHistory
                .OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
                .Select(c => new PlayerMembershipStatusChangeResponse(
                    c.Id, c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))],
            found.Version));
    }
}

internal static class GetPlayerMembershipEndpoint
{
    public static void Map(IEndpointRouteBuilder memberships) => memberships
        .MapGet("/{membershipId:guid}", HandleAsync)
        .WithName("GetPlayerMembership")
        .WithSummary("Get a player membership")
        .WithDescription(
            "A membership of the team, whatever its status: the person (id, display name, status, age status), variant, " +
            "dates, status, end reason and note, position, shirt number, loan flag, source, its status history (newest " +
            "first) and `version` (also the `ETag`). A membership of another team is PLAYER_MEMBERSHIP_NOT_FOUND here.")
        .RequireAction(TeamOperationsActions.PlayerMembershipRead)
        .ReturnsETag()
        .ProducesErrors(TeamOperationsErrors.PlayerMembershipNotFound);

    private static async Task<Results<Ok<PlayerMembershipResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        Guid membershipId,
        GetPlayerMembershipHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, membershipId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
