using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// A contest's lineups as one of its teams sees them (S11 D9). <c>returnReason</c> is why the competition sent the lineup back,
/// until it is submitted again.
/// </summary>
public sealed record TeamLineupResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ContestLineupResponse Lineup,
    [property: PersonalData(PersonalDataClass.Internal)] string? ReturnReason,
    [property: PersonalData(PersonalDataClass.Internal)] OpponentResponse Opponent);

/// <summary>
/// The other side: <c>submitted</c> says that its lineup is in, and <c>lineup</c> is null until play has begun, and after that
/// too when none was approved.
/// </summary>
public sealed record OpponentResponse(
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] bool Submitted,
    [property: PersonalData(PersonalDataClass.Internal)] OpponentLineupResponse? Lineup);

/// <summary>The opponent's approved lineup, without what is its own team's business: roster entries and who is a minor.</summary>
public sealed record OpponentLineupResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OpponentPlayerResponse> Starters,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OpponentPlayerResponse> Bench,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OpponentStaffResponse> Staff)
{
    public static OpponentLineupResponse Of(ContestLineupResponse lineup)
    {
        ArgumentNullException.ThrowIfNull(lineup);
        return new([.. lineup.Starters.Select(Player)], [.. lineup.Bench.Select(Player)],
            [.. lineup.Staff.Select(s => new OpponentStaffResponse(new(s.Person.Id, s.Person.DisplayName), s.Role))]);

        static OpponentPlayerResponse Player(LineupPlayerResponse player) =>
            new(new(player.Person.Id, player.Person.DisplayName), player.ShirtNumber, player.Position, player.SpecialRoles);
    }
}

public sealed record OpponentPlayerResponse(
    [property: PersonalData(PersonalDataClass.Internal)] OpponentPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Internal)] string? Position,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<string> SpecialRoles);

public sealed record OpponentStaffResponse(
    [property: PersonalData(PersonalDataClass.Internal)] OpponentPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] string Role);

public sealed record OpponentPersonResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string DisplayName);

/// <summary>
/// The team's door to its lineup (S11 D9): finds the team's side of the contest, and leaves the work to the handlers of the
/// contest's door, with their checks, lock and audit. A contest the team isn't in doesn't exist here.
/// </summary>
public sealed class TeamLineupHandler(
    MatchOperationsDbContext context,
    GetLineupHandler read,
    ListLineupCandidatesHandler candidates,
    SaveLineupHandler save,
    MoveLineupHandler move,
    AuditScope audit)
{
    public async Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)> GetAsync(Guid teamId, Guid contestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(teamId, contestId, cancellationToken) is not var (contest, side))
        {
            return (null, MatchOperationsErrors.ContestNotFound.ToProblem());
        }

        var lineup = await read.HandleAsync(contestId, side, cancellationToken);
        return lineup.IsFailure
            ? (null, lineup.Error.ToProblem())
            : (await DescribeAsync(contest, side, lineup.Value, cancellationToken), null);
    }

    public async Task<Result<LineupCandidatesResponse>> CandidatesAsync(Guid teamId, Guid contestId, CancellationToken cancellationToken) =>
        await FindAsync(teamId, contestId, cancellationToken) is var (_, side)
            ? await candidates.HandleAsync(contestId, side, cancellationToken)
            : MatchOperationsErrors.ContestNotFound;

    public Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)> SaveAsync(
        Guid teamId, Guid contestId, SaveLineupRequest request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(teamId, contestId, side => save.HandleAsync(contestId, side, request, ifMatch, cancellationToken), cancellationToken);

    public Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)> SubmitAsync(
        Guid teamId, Guid contestId, SubmitLineupRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(teamId, contestId, side => move.SubmitAsync(contestId, side, request, ifMatch, cancellationToken), cancellationToken);

    private async Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)> ChangeAsync(
        Guid teamId,
        Guid contestId,
        Func<ContestSide, Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)>> change,
        CancellationToken cancellationToken)
    {
        // Described before anything can refuse, so a refusal is audited. The handler describes it anew, by the contest and the side.
        audit.Describe(SaveLineupHandler.EntityType, null, metadata: new { contestId, teamId });
        if (await FindAsync(teamId, contestId, cancellationToken) is not var (contest, side))
        {
            return (null, MatchOperationsErrors.ContestNotFound.ToProblem());
        }

        // Once saved, a client hanging up changes nothing.
        var (lineup, refusal) = await change(side);
        return lineup is null ? (null, refusal) : (await DescribeAsync(contest, side, lineup, CancellationToken.None), null);
    }

    private async Task<(Contest Contest, ContestSide Side)?> FindAsync(Guid teamId, Guid contestId, CancellationToken cancellationToken)
    {
        var contest = await context.Set<Contest>().AsNoTracking().Include(c => c.Participants)
            .SingleOrDefaultAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken);
        return contest?.Participants.SingleOrDefault(p => p.TeamId == teamId) is { } participant ? (contest, participant.Side) : null;
    }

    private async Task<TeamLineupResponse> DescribeAsync(
        Contest contest, ContestSide side, ContestLineupResponse own, CancellationToken cancellationToken)
    {
        var returnReason = own is { Status: LineupStatus.Draft, Revision: > 0 }
            ? await context.Set<ContestLineupStatusChange>().AsNoTracking()
                .Where(c => context.Set<ContestLineup>().Any(l => l.Id == c.LineupId && l.ContestId == contest.Id && l.Side == side))
                .OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
                .Select(c => c.Reason)
                .FirstAsync(cancellationToken)
            : null;

        var opponent = contest.Participants.Single(p => p.Side != side);
        var status = await context.Set<ContestLineup>().Where(l => l.ContestId == contest.Id && l.Side == opponent.Side)
            .Select(l => (LineupStatus?)l.Status).SingleOrDefaultAsync(cancellationToken);

        // An unapproved lineup is never read as the one played (D8), so nobody but its own team sees it.
        var shown = contest.HasStarted && status is LineupStatus.Approved or LineupStatus.Locked
            ? await context.Set<ContestLineup>().Include(l => l.Players).Include(l => l.Staff).AsSplitQuery()
                .SingleAsync(l => l.ContestId == contest.Id && l.Side == opponent.Side, cancellationToken)
            : null;
        var described = await read.DescribeAsync(contest, opponent, shown, rules: null, cancellationToken);
        return new TeamLineupResponse(
            own,
            returnReason,
            new OpponentResponse(
                described.Team,
                status is LineupStatus.Submitted or LineupStatus.Approved or LineupStatus.Locked,
                shown is null ? null : OpponentLineupResponse.Of(described)));
    }
}
