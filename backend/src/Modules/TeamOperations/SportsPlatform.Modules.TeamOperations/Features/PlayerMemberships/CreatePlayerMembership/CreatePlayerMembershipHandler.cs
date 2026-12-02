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
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;

/// <summary>
/// Adds a person to a team (S08 D2–D8, D22). Before the lock: the dates against the tenant's today, the team (in the
/// tenant; for a current membership not disbanded or archived), the person (in the tenant; for a current membership <c>ACTIVE</c> with an
/// <c>ACTIVE</c> athlete profile for the team's variant) and the position (a code of the variant's latest definition).
/// In a transaction holding <c>teamops.memberships:&lt;tenantId&gt;</c>: a membership of the person in the same team
/// whose dates overlap this one's, open or ended and whatever its loan flag, is <c>PLAYER_MEMBERSHIP_EXISTS</c> with
/// <c>current</c> (Q66; review #149 Q2); a membership ended as added in error counts in neither rule (review #149 Q1);
/// under <c>ONE_PER_VARIANT</c> a membership of the person in the variant with the same loan flag whose dates overlap this one's is <c>PLAYER_MEMBERSHIP_CONFLICT</c> with <c>current</c>, unless the
/// request's <c>endCurrent</c> names it and it is open: then it ends the day before this one starts, in the same save
/// and audit entry; a number another open member of the team wears is <c>PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN</c> with
/// <c>heldBy</c>.
/// </summary>
public sealed class CreatePlayerMembershipHandler(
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
    // The membership in the way (D6, Q66) and the holder of a number (D7), in the Problem Details (PlayerMembershipConflictProblem).
    public const string CurrentExtension = "current";
    public const string HeldByExtension = "heldBy";

    public async Task<(Guid? MembershipId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid teamId, CreatePlayerMembershipRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A membership is created under the request's tenant.");
        audit.Describe(PlayerMembershipsEndpoints.EntityType);

        var today = await tenantToday.GetAsync(cancellationToken);
        var start = request.StartDate ?? today;
        if (start > today)
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipStartInFuture, "startDate");
        }

        if (request.EndDate is { } endDate && (endDate < start || endDate > today))
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipDatesInvalid, "endDate");
        }

        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipTeamNotFound);
        }

        // A past membership records history, so a team that has since disbanded or been archived takes one (owner, S08-T1a).
        if (!request.IsPast() && team.Status is TeamStatus.Disbanded or TeamStatus.Archived)
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipTeamUnavailable);
        }

        var personId = request.PersonId!.Value;
        if (await PersonRefusalAsync(personId, team.Variant, request.IsPast(), cancellationToken) is { } personRefusal)
        {
            return (null, personRefusal.ToProblem());
        }

        if (request.Position is { } position && !await IsPositionOfAsync(team.Variant, position, cancellationToken))
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipPositionUnknown, "position");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MembershipChanges.LockAsync(context, tenantId, cancellationToken);

        // Read after the lock: a new statement, so in READ COMMITTED it sees every membership committed before it.
        var policy = MembershipPolicy.Default;
        // A void membership (ended as added in error) counts in no rule (review #149 Q1).
        var held = await context.Set<PlayerMembership>()
            .Where(m => m.PersonId == personId && m.Variant == team.Variant && m.EndReason != MembershipEndReason.AddedInError)
            .ToListAsync(cancellationToken);
        // Q66: two memberships of one person in one team never share a day, whatever the loan flag or the policy.
        if (held.Where(m => m.TeamId == teamId && m.Overlaps(start, request.EndDate))
                .OrderBy(m => m.IsOpen ? 0 : 1).ThenByDescending(m => m.StartDate)
                .FirstOrDefault() is { } sameTeam)
        {
            var exists = new FieldRefusal(TeamOperationsErrors.PlayerMembershipExists, "personId").ToProblem();
            exists.ProblemDetails.Extensions[CurrentExtension] = new CurrentMembershipResponse(
                sameTeam.Id, MembershipTeamResponse.From(team), sameTeam.StartDate, sameTeam.EndDate, sameTeam.IsLoan);
            return (null, exists);
        }

        var ended = (PlayerMembership?)null;
        if (policy.Concurrency == MembershipConcurrency.OnePerVariant)
        {
            var (move, refusal) = await MoveAsync(request, start, held, cancellationToken);
            if (refusal is not null)
            {
                return (null, refusal);
            }

            ended = move;
        }
        else if (request.EndCurrent is not null)
        {
            return Refuse(TeamOperationsErrors.PlayerMembershipEndCurrentInvalid, "endCurrent.membershipId");
        }

        if (!request.IsPast() && request.ShirtNumber is { } number
            && await ShirtNumberRefusalAsync(teamId, number, cancellationToken) is { } numberRefusal)
        {
            return (null, numberRefusal);
        }

        var now = timeProvider.GetUtcNow();
        var details = new PlayerMembershipDetails(request.Position, request.ShirtNumber, request.IsLoan);
        if (ended is not null)
        {
            var end = request.EndCurrent!;
            var result = ended.End(new MembershipEnding(start.AddDays(-1), end.EndReason!.Value, Note(end.Note)), actor, now);
            if (result.IsFailure)
            {
                throw new InvalidOperationException($"The current membership couldn't end: {result.Error.Code}.");
            }

            audit.Describe(metadata: new MembershipMoveAuditMetadata(ended.Id, end.EndReason.Value));
        }

        var membership = request.IsPast()
            ? PlayerMembership.RecordPast(
                teamId, personId, team.Variant, start, details,
                new MembershipEnding(request.EndDate!.Value, request.EndReason!.Value, Note(request.EndNote)),
                MembershipSource.Manual, actor, now)
            : PlayerMembership.Start(teamId, personId, team.Variant, start, details, MembershipSource.Manual, actor, now);
        context.Add(membership);
        audit.Describe(entityId: membership.Id);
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
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PlayerMembershipConfiguration.OpenIndex,
        })
        {
            // Not reachable while every create holds the lock; kept so a missed lock can't answer 500 (D12). Without
            // `current`: the lock's own check above names it (review #149 R6).
            return Refuse(TeamOperationsErrors.PlayerMembershipExists, "personId");
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (membership.Id, null);
    }

    private static (Guid?, ProblemHttpResult?) Refuse(Error error, string? field = null) =>
        (null, new FieldRefusal(error, field).ToProblem());

    private static string? Note(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    // D3: a past membership only needs the person to exist; a current one an active person with an active athlete profile.
    private async Task<FieldRefusal?> PersonRefusalAsync(
        Guid personId, string variant, bool isPast, CancellationToken cancellationToken)
    {
        var person = (await people.GetSummariesAsync([personId], cancellationToken)).SingleOrDefault();
        if (person is null || (!isPast && person.Status != PersonStatus.Active))
        {
            return new(TeamOperationsErrors.PlayerMembershipPersonUnavailable, "personId");
        }

        if (isPast)
        {
            return null;
        }

        var profiles = (await people.GetRoleProfilesAsync([personId], variant, cancellationToken)).SingleOrDefault();
        return profiles?.Athlete?.Status == RoleProfileStatus.Active
            ? null
            : new(TeamOperationsErrors.PlayerMembershipAthleteProfileRequired, "personId");
    }

    private async Task<bool> IsPositionOfAsync(string variant, string position, CancellationToken cancellationToken)
    {
        var definition = await definitions.GetAsync(variant, version: null, cancellationToken);
        return definition is not null && definition.Positions.Any(p => string.Equals(p.Code, position, StringComparison.Ordinal));
    }

    /// <summary>
    /// D6 under <c>ONE_PER_VARIANT</c>: the memberships with the request's loan flag whose dates overlap the new one's.
    /// None: no move (and an <c>endCurrent</c> is refused). An open one that <c>endCurrent</c> names is the one to end when
    /// it started before the new start (else <c>PLAYER_MEMBERSHIP_DATES_INVALID</c>) and nothing else is in the way.
    /// Otherwise the conflict names a membership in the way that the request didn't name (open ones first).
    /// </summary>
    private async Task<(PlayerMembership? Ended, ProblemHttpResult? Refusal)> MoveAsync(
        CreatePlayerMembershipRequest request, DateOnly start, IReadOnlyList<PlayerMembership> held, CancellationToken cancellationToken)
    {
        var clashes = held
            .Where(m => m.IsLoan == request.IsLoan && m.Overlaps(start, request.EndDate))
            .OrderBy(m => m.IsOpen ? 0 : 1).ThenByDescending(m => m.StartDate)
            .ToList();
        if (clashes.Count == 0)
        {
            return request.EndCurrent is null
                ? (null, null)
                : (null, new FieldRefusal(TeamOperationsErrors.PlayerMembershipEndCurrentInvalid, "endCurrent.membershipId").ToProblem());
        }

        var current = clashes[0];
        if (request.EndCurrent is { } end && clashes.SingleOrDefault(m => m.IsOpen && m.Id == end.MembershipId) is { } named)
        {
            if (named.StartDate >= start)
            {
                return (null, new FieldRefusal(TeamOperationsErrors.PlayerMembershipDatesInvalid, "startDate").ToProblem());
            }

            // Ending it frees its days from the new start on; another membership still in the way is the one to name.
            var others = clashes.Where(m => m.Id != named.Id).ToList();
            if (others.Count == 0)
            {
                return (named, null);
            }

            current = others[0];
        }

        var team = (await teams.GetSummariesAsync([current.TeamId], onDate: null, cancellationToken)).Single();
        var problem = TeamOperationsErrors.PlayerMembershipConflict.ToProblem();
        problem.ProblemDetails.Extensions[CurrentExtension] = new CurrentMembershipResponse(
            current.Id, MembershipTeamResponse.From(team), current.StartDate, current.EndDate, current.IsLoan);
        return (null, problem);
    }

    private async Task<ProblemHttpResult?> ShirtNumberRefusalAsync(Guid teamId, string number, CancellationToken cancellationToken)
    {
        var holder = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => m.TeamId == teamId && m.EndDate == null && m.ShirtNumber == number)
            .Select(m => new { m.Id, m.PersonId })
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return null;
        }

        var person = (await people.GetSummariesAsync([holder.PersonId], cancellationToken)).Single();
        var problem = new FieldRefusal(TeamOperationsErrors.PlayerMembershipShirtNumberTaken, "shirtNumber").ToProblem();
        problem.ProblemDetails.Extensions[HeldByExtension] = new ShirtNumberHolderResponse(holder.Id, person.DisplayName);
        return problem;
    }
}
