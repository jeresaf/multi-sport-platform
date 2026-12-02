using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

/// <summary>
/// The rules a membership's create and update check (S08 D6–D8, D11, Q66, Q68), read under
/// <c>teamops.memberships:&lt;tenantId&gt;</c> (<see cref="MembershipChanges.LockAsync"/>) where they compare memberships:
/// the tenant's policy, the person's memberships in a variant, the refusals that name the membership in the way
/// (<c>current</c>) or the member who wears a number (<c>heldBy</c>).
/// </summary>
public sealed class MembershipRules(
    TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people, ISportDefinitions definitions)
{
    // The membership in the way (D6, Q66) and the holder of a number (D7), in the Problem Details (PlayerMembershipConflictProblem).
    public const string CurrentExtension = "current";
    public const string HeldByExtension = "heldBy";

    /// <summary>The tenant's team rules (D11): its <c>team_policies</c> row, or the defaults without one.</summary>
    public async Task<MembershipPolicy> GetPolicyAsync(CancellationToken cancellationToken)
    {
        var policy = await context.Set<TeamPolicy>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return policy is null ? MembershipPolicy.Default : new(policy.MembershipConcurrency, policy.ShirtNumberClash);
    }

    /// <summary>
    /// The person's memberships in the variant that count in the rules (tracked: a move ends one): every one but those
    /// ended as added in error (review #149 Q1) and <paramref name="except"/> (the membership being corrected).
    /// </summary>
    public async Task<IReadOnlyList<PlayerMembership>> HeldAsync(
        Guid personId, string variant, Guid? except, CancellationToken cancellationToken) =>
        await context.Set<PlayerMembership>()
            .Where(m => m.PersonId == personId && m.Variant == variant && m.EndReason != MembershipEndReason.AddedInError)
            .Where(m => except == null || m.Id != except)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Q66: two memberships of one person in one team never share a day, whatever the loan flag or the policy. The one in
    /// the way, open ones first.
    /// </summary>
    public static PlayerMembership? SameTeam(IEnumerable<PlayerMembership> held, Guid teamId, DateOnly start, DateOnly? end) =>
        InTheWay(held.Where(m => m.TeamId == teamId && m.Overlaps(start, end))).FirstOrDefault();

    /// <summary>
    /// D6 under <c>ONE_PER_VARIANT</c>: the memberships with <paramref name="isLoan"/>'s flag whose dates overlap, open
    /// ones first, then the latest.
    /// </summary>
    public static IReadOnlyList<PlayerMembership> Clashes(
        IEnumerable<PlayerMembership> held, bool isLoan, DateOnly start, DateOnly? end) =>
        [.. InTheWay(held.Where(m => m.IsLoan == isLoan && m.Overlaps(start, end)))];

    /// <summary><c>PLAYER_MEMBERSHIP_EXISTS</c> on <paramref name="field"/> with <c>current</c> (review #149 Q2).</summary>
    public static ProblemHttpResult Exists(PlayerMembership sameTeam, TeamSummary team, string field = "personId")
    {
        ArgumentNullException.ThrowIfNull(sameTeam);
        var problem = new FieldRefusal(TeamOperationsErrors.PlayerMembershipExists, field).ToProblem();
        problem.ProblemDetails.Extensions[CurrentExtension] = Current(sameTeam, team);
        return problem;
    }

    /// <summary><c>PLAYER_MEMBERSHIP_CONFLICT</c> with <c>current</c>: the membership in the way and its team as it is now.</summary>
    public async Task<ProblemHttpResult> ConflictAsync(PlayerMembership current, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        var team = (await teams.GetSummariesAsync([current.TeamId], onDate: null, cancellationToken)).Single();
        var problem = TeamOperationsErrors.PlayerMembershipConflict.ToProblem();
        problem.ProblemDetails.Extensions[CurrentExtension] = Current(current, team);
        return problem;
    }

    /// <summary>Whether <paramref name="position"/> is a position code of the variant's latest definition (D8).</summary>
    public async Task<bool> IsPositionOfAsync(string variant, string position, CancellationToken cancellationToken)
    {
        var definition = await definitions.GetAsync(variant, version: null, cancellationToken);
        return definition is not null && definition.Positions.Any(p => string.Equals(p.Code, position, StringComparison.Ordinal));
    }

    /// <summary>
    /// D7: a number another open member of the team wears is <c>PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN</c> (409) under
    /// <c>REFUSE</c>; under <c>WARN</c> it is <c>PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED</c> (422) until
    /// <paramref name="reviewed"/>. Both on <c>shirtNumber</c> with <c>heldBy</c>. Null when the number is free or allowed.
    /// </summary>
    public async Task<ProblemHttpResult?> ShirtNumberRefusalAsync(
        Guid teamId, string number, MembershipPolicy policy, bool reviewed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.ShirtNumberClash == ShirtNumberClash.Warn && reviewed)
        {
            return null;
        }

        var holder = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => m.TeamId == teamId && m.EndDate == null && m.ShirtNumber == number)
            .OrderBy(m => m.StartDate)
            .Select(m => new { m.Id, m.PersonId })
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return null;
        }

        var error = policy.ShirtNumberClash == ShirtNumberClash.Warn
            ? TeamOperationsErrors.PlayerMembershipShirtNumberReviewRequired
            : TeamOperationsErrors.PlayerMembershipShirtNumberTaken;
        var person = (await people.GetSummariesAsync([holder.PersonId], cancellationToken)).Single();
        var problem = new FieldRefusal(error, "shirtNumber").ToProblem();
        problem.ProblemDetails.Extensions[HeldByExtension] = new ShirtNumberHolderResponse(holder.Id, person.DisplayName);
        return problem;
    }

    private static IOrderedEnumerable<PlayerMembership> InTheWay(IEnumerable<PlayerMembership> memberships) =>
        memberships.OrderBy(m => m.IsOpen ? 0 : 1).ThenByDescending(m => m.StartDate);

    private static CurrentMembershipResponse Current(PlayerMembership membership, TeamSummary team) =>
        new(membership.Id, MembershipTeamResponse.From(team), membership.StartDate, membership.EndDate, membership.IsLoan);
}
