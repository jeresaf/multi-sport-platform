using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// A side's whole selection (S11 D7); every list may be empty. <c>version</c>, or <c>If-Match</c>, is that of the lineup
/// read last: needed once there is one.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveLineupRequest(
    IReadOnlyList<LineupPlayerRequest>? Starters = null,
    IReadOnlyList<LineupPlayerRequest>? Bench = null,
    IReadOnlyList<LineupStaffRequest>? Staff = null,
    uint? Version = null);

/// <summary>A player: on the team's roster; the number as worn in this contest, and codes of the sport.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LineupPlayerRequest(
    Guid? PersonId = null, string? ShirtNumber = null, string? Position = null, IReadOnlyList<string>? SpecialRoles = null);

/// <summary>A staff member, in a role they have at the team.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LineupStaffRequest(Guid? PersonId = null, string? Role = null);

public sealed class SaveLineupRequestValidator : AbstractValidator<SaveLineupRequest>
{
    /// <summary>More than any sport's; the rules' own numbers are checked when the lineup is submitted.</summary>
    public const int ListMaxLength = 50;

    public SaveLineupRequestValidator()
    {
        RuleFor(request => request.Starters).NotNull().WithMessage("'starters' is required, and may be empty.")
            .Must(list => list is null || list.Count <= ListMaxLength).WithMessage($"'starters' has at most {ListMaxLength} players.");
        RuleFor(request => request.Bench).NotNull().WithMessage("'bench' is required, and may be empty.")
            .Must(list => list is null || list.Count <= ListMaxLength).WithMessage($"'bench' has at most {ListMaxLength} players.");
        RuleFor(request => request.Staff).NotNull().WithMessage("'staff' is required, and may be empty.")
            .Must(list => list is null || list.Count <= ListMaxLength).WithMessage($"'staff' has at most {ListMaxLength} people.")
            .Must(list => list is null || Unique(list.Where(s => s is not null).Select(s => (s.PersonId, s.Role))))
            .WithMessage("'staff' lists a person once in each role.");
        RuleForEach(request => request.Starters).NotNull().SetValidator(new LineupPlayerRequestValidator());
        RuleForEach(request => request.Bench).NotNull().SetValidator(new LineupPlayerRequestValidator());
        RuleForEach(request => request.Staff).NotNull().ChildRules(staff =>
        {
            staff.RuleFor(s => s.PersonId).NotEmpty().WithMessage("'personId' is required.");
            staff.RuleFor(s => s.Role).NotEmpty().WithMessage("'role' is required.")
                .MaximumLength(Contest.CodeMaxLength).WithMessage($"'role' must be at most {Contest.CodeMaxLength} characters.");
        });
        RuleFor(request => request).Must(request => Unique(PlayersOf(request).Select(p => p.PersonId)))
            .OverridePropertyName("starters").WithMessage("A player is selected once, as a starter or on the bench.");
        RuleFor(request => request).Must(request => Unique(PlayersOf(request).Select(p => p.ShirtNumber).Where(n => n is not null)))
            .OverridePropertyName("starters").WithMessage("Two players can't wear the same shirt number.");
    }

    private static IEnumerable<LineupPlayerRequest> PlayersOf(SaveLineupRequest request) =>
        (request.Starters ?? []).Concat(request.Bench ?? []).Where(p => p is not null);

    private static bool Unique<T>(IEnumerable<T> values)
    {
        var seen = new HashSet<T>();
        return values.All(seen.Add);
    }
}

public sealed class LineupPlayerRequestValidator : AbstractValidator<LineupPlayerRequest>
{
    public LineupPlayerRequestValidator()
    {
        RuleFor(player => player.PersonId).NotEmpty().WithMessage("'personId' is required.");
        RuleFor(player => player.ShirtNumber)
            .Must(number => number is null || (number.Length is >= 1 and <= ContestLineupPlayer.ShirtNumberMaxLength && number.All(char.IsAsciiDigit)))
            .WithMessage($"'shirtNumber' is one to {ContestLineupPlayer.ShirtNumberMaxLength} digits.");
        RuleFor(player => player.SpecialRoles)
            .Must(roles => roles is null || (roles.All(r => r is not null) && roles.Distinct(StringComparer.Ordinal).Count() == roles.Count))
            .WithMessage("'specialRoles' lists each role once.");
    }
}

/// <summary>
/// <c>lineup.update</c> (S11 D7): replaces a draft's selection, or creates the draft, under the contest's row lock (D14). What
/// the rules ask of a whole lineup isn't checked here; that each person and code belongs to the team and the sport is, and
/// every one that doesn't is answered at once. A save of the same selection changes nothing.
/// </summary>
public sealed class SaveLineupHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    IRosters rosters,
    ITeamMembers members,
    ISportDefinitions definitions,
    GetLineupHandler read,
    AuditScope audit)
{
    /// <summary>The audit entity type of a lineup.</summary>
    public const string EntityType = "ContestLineup";

    public async Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> HandleAsync(
        Guid contestId, ContestSide side, SaveLineupRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ifMatch);

        // Described before anything can refuse, so a refusal is audited.
        Describe(null, null);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var contest = await context.Set<Contest>()
            .FromSql($"SELECT *, xmin FROM operations.contests WHERE id = {contestId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return Refuse(MatchOperationsErrors.ContestNotFound);
        }

        var edition = await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return Refuse(edition.Error);
        }

        if (!contest.CanChangeLineups)
        {
            return Refuse(MatchOperationsErrors.ContestStatusInvalid);
        }

        var participant = await context.Set<ContestParticipant>().AsNoTracking()
            .SingleAsync(p => p.ContestId == contestId && p.Side == side, cancellationToken);
        if (participant.TeamId is not { } teamId)
        {
            return Refuse(MatchOperationsErrors.LineupTeamUndecided);
        }

        var lineup = await context.Set<ContestLineup>().Include(l => l.Players).Include(l => l.Staff).AsSplitQuery()
            .SingleOrDefaultAsync(l => l.ContestId == contestId && l.Side == side, cancellationToken);
        Describe(lineup?.Id, teamId);

        // Once there is a lineup, a save says which one it replaces: nobody overwrites
        // a selection they haven't seen by accident (D8). "*" says to replace whatever is there.
        var version = lineup is null ? ContestLineupResponse.UnsavedVersion : context.Entry(lineup).Property<uint>(AuditColumns.Version).CurrentValue;
        if (!RowVersion.IsSatisfied(version, request.Version, ifMatch) || (lineup is not null && request.Version is null && !ifMatch.IsPresent))
        {
            return Refuse(MatchOperationsErrors.LineupConcurrencyConflict);
        }

        if (lineup is { Status: not LineupStatus.Draft })
        {
            return Refuse(MatchOperationsErrors.LineupStatusInvalid);
        }

        var definition = await ContestRulesVersion.DefinitionAsync(definitions, edition.Value.RulesVersions, contest, cancellationToken);
        var (selection, errors) = await ResolveAsync(contest, teamId, definition, request, cancellationToken);
        if (errors.Count > 0)
        {
            var problem = MatchOperationsErrors.LineupInvalid.ToProblem();
            problem.ProblemDetails.Extensions[ProblemFields.Errors] = errors;
            return (null, problem);
        }

        if (lineup is null)
        {
            lineup = ContestLineup.Create(participant);
            lineup.Replace(selection);
            context.Add(lineup);
        }
        else if (!lineup.Replace(selection))
        {
            return (await read.DescribeAsync(contest, participant, lineup, cancellationToken), null);
        }

        Describe(lineup.Id, teamId);
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Refuse(saved.Error);
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (await read.DescribeAsync(contest, participant, lineup, CancellationToken.None), null);

        // A replaced selection isn't kept, so the audit has who was in it.
        void Describe(Guid? lineupId, Guid? team) => audit.Describe(EntityType, lineupId, metadata: new
        {
            contestId,
            side,
            teamId = team,
            starters = request.Starters!.Select(p => p.PersonId),
            bench = request.Bench!.Select(p => p.PersonId),
            staff = request.Staff!.Select(s => new { s.PersonId, s.Role }),
        });
    }

    /// <summary>The request as a selection of the team's people on the contest's day, or everyone and every code that doesn't belong.</summary>
    private async Task<(LineupSelection Selection, List<FieldError> Errors)> ResolveAsync(
        Contest contest, Guid teamId, SportDefinition definition, SaveLineupRequest request, CancellationToken cancellationToken)
    {
        var day = contest.LocalDate ?? throw new InvalidOperationException("A contest that can start has a day.");
        var roster = await rosters.GetRosterAsync(contest.EditionId, teamId, day, cancellationToken);
        var entries = (roster?.Entries ?? []).ToDictionary(e => e.PersonId, e => e.EntryId);
        var staff = request.Staff!.Count == 0
            ? []
            : (await members.GetStaffAsync(teamId, day, cancellationToken))
                .Where(s => s.Status == MembershipStatus.Active).Select(s => (s.PersonId, s.Role)).ToHashSet();
        var positions = definition.Positions.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        var errors = new List<FieldError>();
        var selection = new LineupSelection(Players(request.Starters!, "starters"), Players(request.Bench!, "bench"), Staff());
        return (selection, errors);

        List<SelectedPlayer> Players(IReadOnlyList<LineupPlayerRequest> asked, string list)
        {
            var selected = new List<SelectedPlayer>();
            foreach (var (index, player) in asked.Index())
            {
                var personId = player.PersonId!.Value;
                if (!entries.TryGetValue(personId, out var entryId))
                {
                    errors.Add(new($"{list}[{index}].personId", MatchOperationsErrors.LineupPlayerNotOnRoster.Code));
                }

                if (player.Position is { } position && !positions.Contains(position))
                {
                    errors.Add(new($"{list}[{index}].position", MatchOperationsErrors.LineupPositionUnknown.Code));
                }

                var roles = player.SpecialRoles ?? [];
                if (roles.Except(definition.Lineup.SpecialRoles, StringComparer.Ordinal).Any())
                {
                    errors.Add(new($"{list}[{index}].specialRoles", MatchOperationsErrors.LineupSpecialRoleUnknown.Code));
                }

                selected.Add(new(personId, entryId, player.ShirtNumber, player.Position, roles));
            }

            return selected;
        }

        List<SelectedStaff> Staff()
        {
            var selected = new List<SelectedStaff>();
            foreach (var (index, member) in request.Staff!.Index())
            {
                var asked = (PersonId: member.PersonId!.Value, Role: member.Role!);
                if (!staff.Contains(asked))
                {
                    errors.Add(new($"staff[{index}]", MatchOperationsErrors.LineupStaffNotAtTeam.Code));
                }

                selected.Add(new(asked.PersonId, asked.Role));
            }

            return selected;
        }
    }

    private static (ContestLineupResponse?, ProblemHttpResult?) Refuse(Error error) => (null, error.ToProblem());
}

/// <summary><c>PUT /api/admin/v1/contests/{contestId}/lineups/{home|away}</c>.</summary>
internal static class SaveLineupEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapPut(LineupRoutes.OfSide, HandleAsync)
        .WithName("SaveContestLineup")
        .WithSummary("Save a side's lineup")
        .WithDescription(
            "Replaces the `home` or `away` side's whole selection while it is a draft; the first save creates it. It may be " +
            "incomplete: what the rules ask of a whole lineup isn't checked here. `starters`, `bench` and `staff` are required, may be " +
            "empty and keep their order. 422 LINEUP_INVALID lists in `errors` everyone and everything that doesn't belong: " +
            "LINEUP_PLAYER_NOT_ON_ROSTER (no active entry on the team's roster on the contest's day), LINEUP_STAFF_NOT_AT_TEAM (not " +
            "active staff of the team in that role on that day), LINEUP_POSITION_UNKNOWN and LINEUP_SPECIAL_ROLE_UNKNOWN (the sport has " +
            "no such code). `shirtNumber` may differ from the roster's, but not repeat; someone may be both player and staff. Send " +
            "`version` or `If-Match` from the last read: once there is a lineup, a save without either, or with an old one, is 409 " +
            "LINEUP_CONCURRENCY_CONFLICT; `If-Match: *` replaces whatever is there. 409 too: LINEUP_TEAM_UNDECIDED (the side's team isn't known yet), LINEUP_STATUS_INVALID (no " +
            "longer a draft) and CONTEST_STATUS_INVALID (the contest has started, is over, postponed or cancelled). An archived " +
            "competition (FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. " +
            "Answers the lineup as GET does.")
        .RequireAction(MatchOperationsActions.LineupUpdate)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<SaveLineupRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestStatusInvalid,
            MatchOperationsErrors.LineupTeamUndecided, MatchOperationsErrors.LineupConcurrencyConflict,
            MatchOperationsErrors.LineupStatusInvalid, MatchOperationsErrors.LineupInvalid);

    private static async Task<Results<Ok<ContestLineupResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, string side, SaveLineupRequest request, SaveLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var (lineup, refusal) = await handler.HandleAsync(contestId, LineupRoutes.SideOf(side), request, ifMatch, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        lineup!.SetETag(httpContext.Response);
        return TypedResults.Ok(lineup);
    }
}
