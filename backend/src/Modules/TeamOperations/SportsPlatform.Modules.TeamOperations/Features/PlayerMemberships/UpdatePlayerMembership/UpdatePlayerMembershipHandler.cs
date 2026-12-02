using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.UpdatePlayerMembership;

/// <summary>
/// Corrects an open membership's start date, position and shirt number (S08 D9), in a transaction holding
/// <c>teamops.memberships:&lt;tenantId&gt;</c> (D22). A membership of another team is not found under this team's route
/// (D12); the version guards the change; an ended membership is <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>. The start is
/// checked as on create: not after today, and, when it changes, against the same-team rule (Q66) and, under
/// <c>ONE_PER_VARIANT</c>, the concurrency rule (D6), the membership itself left out; no <c>endCurrent</c> (a correction
/// is not a move). A changed position must be the variant's; a changed number is checked under the tenant's rule (D7).
/// What didn't change isn't checked again (owner, S08-T1b-2 plan): a number allowed under <c>WARN</c>, or a position
/// the definition has since dropped, stays. The person, their athlete profile and the team's status aren't checked: a
/// correction, and a team's status never changes its memberships (D5).
/// </summary>
public sealed class UpdatePlayerMembershipHandler(
    TeamOperationsDbContext context,
    ITeamDirectory teams,
    MembershipRules rules,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    AuditScope audit)
{
    /// <summary>Null when saved (or when nothing changed); otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid teamId, Guid membershipId, UpdatePlayerMembershipRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ifMatch);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A membership is changed under the request's tenant.");
        audit.Describe(PlayerMembershipsEndpoints.EntityType, membershipId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MembershipChanges.LockAsync(context, tenantId, cancellationToken);

        var membership = await context.Set<PlayerMembership>()
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.TeamId == teamId, cancellationToken);
        if (membership is null)
        {
            return TeamOperationsErrors.PlayerMembershipNotFound.ToProblem();
        }

        if (!RowVersion.IsSatisfied(context.Entry(membership).Property<uint>(AuditColumns.Version).CurrentValue, request.Version, ifMatch))
        {
            return TeamOperationsErrors.PlayerMembershipConcurrencyConflict.ToProblem();
        }

        if (!membership.IsOpen)
        {
            return TeamOperationsErrors.PlayerMembershipStatusInvalid.ToProblem();
        }

        // After the membership's own checks (pre-review): another team's or an ended membership is 404 or 409 whatever the date.
        var start = request.StartDate!.Value;
        if (start > await tenantToday.GetAsync(cancellationToken))
        {
            return new FieldRefusal(TeamOperationsErrors.PlayerMembershipStartInFuture, "startDate").ToProblem();
        }

        if (request.Position is { } position && !string.Equals(position, membership.Position, StringComparison.Ordinal)
            && !await rules.IsPositionOfAsync(membership.Variant, position, cancellationToken))
        {
            return new FieldRefusal(TeamOperationsErrors.PlayerMembershipPositionUnknown, "position").ToProblem();
        }

        var policy = await rules.GetPolicyAsync(cancellationToken);
        if (start != membership.StartDate && await StartRefusalAsync(membership, start, policy, cancellationToken) is { } startRefusal)
        {
            return startRefusal;
        }

        if (request.ShirtNumber is { } number && !string.Equals(number, membership.ShirtNumber, StringComparison.Ordinal)
            && await rules.ShirtNumberRefusalAsync(teamId, number, policy, request.ShirtNumberReviewed, cancellationToken)
                is { } numberRefusal)
        {
            return numberRefusal;
        }

        var previous = (membership.StartDate, membership.Position, membership.ShirtNumber);
        var corrected = membership.Correct(start, new PlayerMembershipDetails(request.Position, request.ShirtNumber, membership.IsLoan));
        if (corrected.IsFailure)
        {
            return corrected.Error.ToProblem();
        }

        audit.Describe(metadata: new MembershipUpdateAuditMetadata(corrected.Value, previous.StartDate, previous.Position, previous.ShirtNumber));
        if (corrected.Value.Count == 0)
        {
            // Nothing to save; the Host still audits the request.
            return null;
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    // Q66 and D6 for the new start, the membership left out (an open one: its end is null).
    private async Task<ProblemHttpResult?> StartRefusalAsync(
        PlayerMembership membership, DateOnly start, MembershipPolicy policy, CancellationToken cancellationToken)
    {
        var held = await rules.HeldAsync(membership.PersonId, membership.Variant, membership.Id, cancellationToken);
        if (MembershipRules.SameTeam(held, membership.TeamId, start, end: null) is { } sameTeam)
        {
            var team = (await teams.GetSummariesAsync([membership.TeamId], onDate: null, cancellationToken)).Single();
            return MembershipRules.Exists(sameTeam, team, "startDate");
        }

        if (policy.Concurrency == MembershipConcurrency.OnePerVariant
            && MembershipRules.Clashes(held, membership.IsLoan, start, end: null) is [var current, ..])
        {
            return await rules.ConflictAsync(current, cancellationToken);
        }

        return null;
    }
}

/// <summary>
/// The audit metadata of an update (S08 D9): the names of the fields that changed and the three values as they were
/// before it (review #150 Q1, owner: a correction overwrites them, so the entry keeps them; AR-18). The new values are
/// the membership's.
/// </summary>
public sealed record MembershipUpdateAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<string> Fields,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly PreviousStartDate,
    [property: PersonalData(PersonalDataClass.Internal)] string? PreviousPosition,
    [property: PersonalData(PersonalDataClass.Internal)] string? PreviousShirtNumber);
