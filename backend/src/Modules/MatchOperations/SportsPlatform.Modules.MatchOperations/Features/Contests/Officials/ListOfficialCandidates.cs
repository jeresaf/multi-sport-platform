using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>The search's query parameters as sent.</summary>
public sealed record OfficialCandidatesRequest([FromQuery(Name = "role")] string? Role, [FromQuery(Name = "q")] string? Q)
{
    /// <summary>At most this many people: enough to pick from, typed further otherwise (<c>hasMore</c>).</summary>
    public const int Limit = 20;

    /// <summary>As the People directory's <c>q</c>.</summary>
    public const int SearchMaxLength = 100;
}

/// <summary>Messages name the parameter, never echo what was sent.</summary>
public sealed class OfficialCandidatesRequestValidator : AbstractValidator<OfficialCandidatesRequest>
{
    public OfficialCandidatesRequestValidator()
    {
        RuleFor(request => request.Role)
            .Must(role => !string.IsNullOrWhiteSpace(role))
            .WithMessage("'role' is required.")
            .Must(role => role is null || role.Length <= Contest.CodeMaxLength)
            .WithMessage($"'role' is at most {Contest.CodeMaxLength} characters.");
        RuleFor(request => request.Q)
            .Must(q => !string.IsNullOrWhiteSpace(q))
            .WithMessage("'q' is required.")
            .Must(q => q is null || q.Length <= OfficialCandidatesRequest.SearchMaxLength)
            .WithMessage($"'q' is at most {OfficialCandidatesRequest.SearchMaxLength} characters.")
            // PostgreSQL refuses a NUL in text, and no name or identifier holds a control character.
            .Must(q => q is null || !q.Any(char.IsControl))
            .WithMessage("'q' can't contain control characters.");
    }
}

/// <summary>
/// A person with the role (S11 D5): only an <c>ACTIVE</c> one with an <c>ACTIVE</c> profile can be assigned. <c>assignedRole</c> is
/// the role they already have in this contest, <c>conflict</c> the contest that refuses them, <c>reviews</c> what to confirm.
/// </summary>
public sealed record OfficialCandidateResponse(
    [property: PersonalData(PersonalDataClass.Internal)] OfficialPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] PersonStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RoleProfileStatus ProfileStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Grade,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? LicenceValidUntil,
    [property: PersonalData(PersonalDataClass.Internal)] string? AssignedRole,
    [property: PersonalData(PersonalDataClass.Internal)] OfficialConflictResponse? Conflict,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OfficialReviewResponse> Reviews);

/// <summary>The people found (at most 20) and whether more matched.</summary>
public sealed record OfficialCandidatesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OfficialCandidateResponse> Items,
    [property: PersonalData(PersonalDataClass.Internal)] bool HasMore);

/// <summary>
/// <c>contest.official.candidates</c> (S11 D5), for a manager of one competition, who holds no tenant-wide <c>person.read</c>.
/// Takes no lock: the assignment checks everything again.
/// </summary>
public sealed class ListOfficialCandidatesHandler(
    MatchOperationsDbContext context, ICompetitionStructure structures, IPeopleDirectory people, OfficialChecks checks)
{
    public async Task<(OfficialCandidatesResponse? Found, ProblemHttpResult? Refusal)> HandleAsync(
        Guid contestId, string role, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var contest = await context.Set<Contest>().AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken);
        if (contest is null)
        {
            return (null, MatchOperationsErrors.ContestNotFound.ToProblem());
        }

        var structure = await structures.GetAsync(contest.EditionId, cancellationToken)
            ?? throw new InvalidOperationException($"Contest {contestId} is of an unknown edition.");
        if (await checks.FindRoleAsync(structure.RulesVersions, contest, role, cancellationToken) is null)
        {
            return (null, new FieldRefusal(MatchOperationsErrors.OfficialRoleUnknown, "role").ToProblem());
        }

        var found = await people.SearchAsync(
            text.Trim(), PeopleSearchFilter.Officials(contest.Variant, role), OfficialCandidatesRequest.Limit, cancellationToken);
        var ids = found.Items.Select(p => p.Id).ToList();

        // Read after the search: someone who lost the role in between is left out.
        var capabilities = (await people.GetRoleProfilesAsync(ids, contest.Variant, cancellationToken))
            .Select(p => (p.PersonId, Capability: p.OfficialCapabilities.SingleOrDefault(c => c.Role == role)))
            .Where(p => p.Capability is not null)
            .ToDictionary(p => p.PersonId, p => p.Capability!);
        var assigned = await context.Set<ContestOfficial>().AsNoTracking()
            .Where(o => o.ContestId == contestId && o.Status == OfficialAssignmentStatus.Assigned && ids.Contains(o.PersonId))
            .ToDictionaryAsync(o => o.PersonId, o => o.Role, cancellationToken);
        var conflicts = await checks.ConflictsAsync(contest, ids, cancellationToken);
        var reviews = await checks.ReviewsAsync(
            contest, capabilities.ToDictionary(c => c.Key, c => c.Value.LicenceValidUntil), cancellationToken);
        return (
            new OfficialCandidatesResponse(
                [
                    .. found.Items.Where(p => capabilities.ContainsKey(p.Id)).Select(p => new OfficialCandidateResponse(
                        new OfficialPersonResponse(p.Id, p.DisplayName),
                        p.Status,
                        capabilities[p.Id].Status,
                        capabilities[p.Id].Grade,
                        capabilities[p.Id].LicenceValidUntil,
                        assigned.GetValueOrDefault(p.Id),
                        conflicts.GetValueOrDefault(p.Id),
                        reviews.GetValueOrDefault(p.Id) ?? [])),
                ],
                found.HasMore),
            null);
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}/officials/candidates</c>.</summary>
internal static class ListOfficialCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet("/officials/candidates", HandleAsync)
        .WithName("ListContestOfficialCandidates")
        .WithSummary("Search officials for a contest")
        .WithDescription(
            "The people who hold `role` (required, an official role's code of the sport) in an official profile that isn't archived, " +
            "matching `q` (required, at most 100 characters) as the People directory does, in its order: at most 20, with `hasMore`. " +
            "Each with their status and their profile's (both must be ACTIVE to be assigned), grade, the licence's last day, the role " +
            "they already have in this contest (`assignedRole`), another contest at that time (`conflict`; its `contest` is null when " +
            "you may not read it) and what an assignment needs confirmed (`reviews`, as OFFICIAL_REVIEW_REQUIRED lists them). A role " +
            "the sport doesn't have is 422 OFFICIAL_ROLE_UNKNOWN; a draft, or an unknown contest, is CONTEST_NOT_FOUND.")
        .RequireAction(MatchOperationsActions.ContestOfficialCandidates)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ValidateRequest<OfficialCandidatesRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryText("role", 1, Contest.CodeMaxLength, required: true)
        .DocumentsQueryText("q", 1, OfficialCandidatesRequest.SearchMaxLength, required: true)
        .ProducesErrors(CommonErrors.InvalidQuery, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.OfficialRoleUnknown);

    private static async Task<Results<Ok<OfficialCandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, [AsParameters] OfficialCandidatesRequest request, ListOfficialCandidatesHandler handler, CancellationToken cancellationToken)
    {
        var (found, refusal) = await handler.HandleAsync(contestId, request.Role!, request.Q!, cancellationToken);
        return refusal is not null ? refusal : TypedResults.Ok(found!);
    }
}
