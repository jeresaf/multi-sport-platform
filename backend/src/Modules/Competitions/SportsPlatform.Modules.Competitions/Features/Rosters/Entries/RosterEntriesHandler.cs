using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Entries;

/// <summary>
/// Adds a person to a roster (S09 D10): <c>personId</c> is one of the team's players on the roster's day; a number or
/// position left out (or null) takes the membership's.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddRosterEntryRequest(Guid? PersonId, string? ShirtNumber = null, string? Position = null);

/// <summary>An entry's number and position, both replaced (null clears).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateRosterEntryRequest(string? ShirtNumber = null, string? Position = null);

/// <summary>Why an entry is removed (required, at most 500 characters, kept permanently: no personal data).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RemoveRosterEntryRequest(string? Reason);

public sealed class AddRosterEntryRequestValidator : AbstractValidator<AddRosterEntryRequest>
{
    public AddRosterEntryRequestValidator()
    {
        RuleFor(request => request.PersonId)
            .Must(personId => personId is { } id && id != Guid.Empty)
            .WithMessage("'personId' is required.");
        RuleFor(request => request.ShirtNumber).Must(RosterEntryRules.IsShirtNumber)
            .WithMessage("'shirtNumber', when sent, is one to three digits.");
        RuleFor(request => request.Position).Must(RosterEntryRules.IsPosition)
            .WithMessage($"'position', when sent, is 1–{RosterEntry.PositionMaxLength} characters.");
    }
}

public sealed class UpdateRosterEntryRequestValidator : AbstractValidator<UpdateRosterEntryRequest>
{
    public UpdateRosterEntryRequestValidator()
    {
        RuleFor(request => request.ShirtNumber).Must(RosterEntryRules.IsShirtNumber)
            .WithMessage("'shirtNumber', when sent, is one to three digits.");
        RuleFor(request => request.Position).Must(RosterEntryRules.IsPosition)
            .WithMessage($"'position', when sent, is 1–{RosterEntry.PositionMaxLength} characters.");
    }
}

public sealed class RemoveRosterEntryRequestValidator : AbstractValidator<RemoveRosterEntryRequest>
{
    public RemoveRosterEntryRequestValidator() =>
        RuleFor(request => request.Reason)
            .Must(reason => !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= RosterEntry.RemovalReasonMaxLength)
            .WithMessage($"'reason' is required: 1–{RosterEntry.RemovalReasonMaxLength} characters.");
}

/// <summary>The shapes an entry's number and position take (S08 D7 for the number).</summary>
internal static class RosterEntryRules
{
    public static bool IsShirtNumber(string? value) =>
        value is null || (value.Length is >= 1 and <= RosterEntry.ShirtNumberMaxLength && value.All(char.IsAsciiDigit));

    public static bool IsPosition(string? value) =>
        value is null || (!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= RosterEntry.PositionMaxLength);
}

/// <summary>
/// The changes to a roster's entries (S09 D9, D10, D22), through either door: add (<c>roster.entry.add</c>), update
/// (<c>roster.entry.update</c>) and remove (<c>roster.entry.remove</c>, with a reason). Each runs in one transaction under
/// <c>competition.rosters:&lt;tenantId&gt;</c> with the checks of <see cref="RosterChanges.LoadForChangeAsync"/>; the
/// roster's limit and position codes come from the edition's current rules. Without an <c>If-Match</c>: the lock
/// serialises entry changes and the rules refuse what conflicts (S09-T4a plan).
/// </summary>
public sealed class RosterEntriesHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    IPeopleDirectory people,
    ITeamMembers members,
    IRulesSnapshots snapshots,
    ISportDefinitions definitions,
    RosterEligibility eligibility,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    AuditScope audit)
{
    private const string _personField = "personId";
    private const string _shirtNumberField = "shirtNumber";
    private const string _positionField = "position";

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> AddAsync(
        RosterRoute route, AddRosterEntryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var personId = request.PersonId!.Value;
        return ChangeAsync(route, null, async (edition, roster, today) =>
        {
            var rules = snapshots.Read(edition.RulesCanonicalJson);

            // Only the team's players on the roster's day (D10). eligibility.membership_required is true in every v1
            // template; adding any athlete of the variant when it is false waits for a template that sets it (tech debt).
            var day = RosterChanges.DayOf(edition, today);
            var player = (await members.GetPlayersAsync(roster.TeamId, day, cancellationToken))
                .Where(p => p.PersonId == personId)
                .OrderBy(p => p.IsLoan ? 1 : 0).ThenByDescending(p => p.StartDate)
                .FirstOrDefault();
            if (player is null)
            {
                return new FieldRefusal(CompetitionsErrors.RosterPersonNotAMember, _personField).ToProblem();
            }

            var shirtNumber = request.ShirtNumber ?? player.ShirtNumber;
            var position = request.Position?.Trim();
            if (await PositionRefusalAsync(rules, position, cancellationToken) is { } unknown)
            {
                return unknown;
            }

            // The membership's, unless the sport version the rules pin doesn't have it: nobody asked for it here, so the
            // entry has no position instead of being refused.
            if (position is null && player.Position is { } usual && await IsPositionAsync(rules, usual, cancellationToken))
            {
                position = usual;
            }

            if (await OtherRosterRefusalAsync(roster, personId, cancellationToken) is { } elsewhere)
            {
                return elsewhere;
            }

            var added = roster.AddEntry(personId, player.MembershipId, shirtNumber, position, rules.Values.Roster.Max, today);
            if (added.IsSuccess)
            {
                // The new entry is evaluated at once (D11); the rest of the roster at submit, approve and lock.
                await eligibility.EvaluateAsync(edition, roster, [added.Value], today, cancellationToken);
                return null;
            }

            if (added.Error == CompetitionsErrors.RosterShirtNumberTaken)
            {
                return await ShirtNumberRefusalAsync(roster, shirtNumber!, null, cancellationToken);
            }

            return added.Error == CompetitionsErrors.RosterPersonAlreadyAdded
                ? new FieldRefusal(added.Error, _personField).ToProblem()
                : added.Error.ToProblem();
        }, cancellationToken);
    }

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> UpdateAsync(
        RosterRoute route, Guid entryId, UpdateRosterEntryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var position = request.Position?.Trim();
        return ChangeAsync(route, null, async (edition, roster, _) =>
        {
            if (await PositionRefusalAsync(snapshots.Read(edition.RulesCanonicalJson), position, cancellationToken) is { } unknown)
            {
                return unknown;
            }

            var updated = roster.UpdateEntry(entryId, request.ShirtNumber, position);
            if (updated.IsSuccess)
            {
                return null;
            }

            return updated.Error == CompetitionsErrors.RosterShirtNumberTaken
                ? await ShirtNumberRefusalAsync(roster, request.ShirtNumber!, entryId, cancellationToken)
                : updated.Error.ToProblem();
        }, cancellationToken);
    }

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> RemoveAsync(
        RosterRoute route, Guid entryId, RemoveRosterEntryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        return ChangeAsync(route, reason, (_, roster, today) =>
        {
            var removed = roster.RemoveEntry(entryId, reason, today);
            return Task.FromResult(removed.IsFailure ? removed.Error.ToProblem() : null);
        }, cancellationToken);
    }

    /// <summary>
    /// Resolves the route, loads under the locks, applies <paramref name="change"/> (given the edition, the roster and the
    /// tenant's today) and saves.
    /// </summary>
    private async Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> ChangeAsync(
        RosterRoute route,
        string? reason,
        Func<Edition, Roster, DateOnly, Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A roster changes under the request's tenant.");

        // Described before anything can refuse, so a refused change is audited.
        audit.Describe(RostersEndpoints.EntityType, route.RosterId, reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        var (location, notFound) = await RosterChanges.LocateAsync(context, teams, route, cancellationToken);
        if (location is null)
        {
            return (null, notFound);
        }

        var (edition, roster, refusal) = await RosterChanges.LoadForChangeAsync(context, location, cancellationToken);
        if (roster is null)
        {
            return (null, refusal);
        }

        // The roster's status first, before the candidates, numbers or positions are looked at.
        if (!RosterTransitions.TakesEntryChanges(roster.Status))
        {
            return (null, CompetitionsErrors.RosterStatusInvalid.ToProblem());
        }

        var today = await tenantToday.GetAsync(cancellationToken);
        if (await change(edition!, roster, today) is { } refused)
        {
            return (null, refused);
        }

        var saved = await RosterChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (location, null);
    }

    /// <summary><c>ROSTER_POSITION_UNKNOWN</c> on <c>position</c> when it isn't a position of the sport version the rules pin.</summary>
    private async Task<ProblemHttpResult?> PositionRefusalAsync(RulesSnapshot rules, string? position, CancellationToken cancellationToken)
    {
        return position is null || await IsPositionAsync(rules, position, cancellationToken)
            ? null
            : new FieldRefusal(CompetitionsErrors.RosterPositionUnknown, _positionField).ToProblem();
    }

    private async Task<bool> IsPositionAsync(RulesSnapshot rules, string position, CancellationToken cancellationToken)
    {
        var definition = await definitions.GetAsync(rules.Sport.Variant, rules.Sport.Version, cancellationToken)
            ?? throw new InvalidOperationException("The sport definition an edition's rules pin exists.");
        return definition.Positions.Any(p => string.Equals(p.Code, position, StringComparison.Ordinal));
    }

    /// <summary>
    /// <c>ROSTER_PERSON_ON_ANOTHER_ROSTER</c> on <c>personId</c>, with the other roster and its team in <c>heldBy</c>, when
    /// the person is active on another roster of the edition (D10). The roster of a team that was withdrawn or disqualified
    /// doesn't count: it takes no changes, so the person could never be taken off it. Call under the rosters lock.
    /// </summary>
    private async Task<ProblemHttpResult?> OtherRosterRefusalAsync(Roster roster, Guid personId, CancellationToken cancellationToken)
    {
        var other = await context.Set<Roster>().AsNoTracking()
            .Where(r => r.EditionId == roster.EditionId && r.Id != roster.Id
                && context.Set<Registration>().Any(g => g.Id == r.RegistrationId && g.Status == RegistrationStatus.Approved)
                && r.Entries.Any(e => e.PersonId == personId && e.Status == RosterEntryStatus.Active))
            .Select(r => new { r.Id, r.TeamId })
            .FirstOrDefaultAsync(cancellationToken);
        if (other is null)
        {
            return null;
        }

        var team = (await teams.GetSummariesAsync([other.TeamId], onDate: null, cancellationToken)).Single();
        var problem = new FieldRefusal(CompetitionsErrors.RosterPersonOnAnotherRoster, _personField).ToProblem();
        problem.ProblemDetails.Extensions[RosterChanges.HeldByExtension] = new RosterHolderResponse(other.Id, null, team.Name);
        return problem;
    }

    /// <summary><c>ROSTER_SHIRT_NUMBER_TAKEN</c> on <c>shirtNumber</c>, with the entry wearing it and the person's name in <c>heldBy</c>.</summary>
    private async Task<ProblemHttpResult> ShirtNumberRefusalAsync(
        Roster roster, string shirtNumber, Guid? except, CancellationToken cancellationToken)
    {
        var holder = roster.ActiveEntryWearing(shirtNumber, except)
            ?? throw new InvalidOperationException("A number refused as taken is worn by an active entry.");
        var person = (await people.GetSummariesAsync([holder.PersonId], cancellationToken)).Single();
        var problem = new FieldRefusal(CompetitionsErrors.RosterShirtNumberTaken, _shirtNumberField).ToProblem();
        problem.ProblemDetails.Extensions[RosterChanges.HeldByExtension] = new RosterHolderResponse(roster.Id, holder.Id, person.DisplayName);
        return problem;
    }
}
