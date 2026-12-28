using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Identity.Features.Members.AssignRole;

internal static class AssignRoleEndpoint
{
    public static void Map(IEndpointRouteBuilder members) => members
        .MapPost("/{membershipId:guid}/roles", HandleAsync)
        .WithName("AssignRole")
        .WithSummary("Give a member a role")
        .WithDescription(
            "Assigns a tenant role (`roleCode`, e.g. REGISTRAR) to an active or suspended member, tenant-wide (`scopeType` " +
            "TENANT, the default, without `scopeId`), at a team (`scopeType` TEAM and the team's `scopeId`; TEAM_MANAGER only), " +
            "at a competition (`scopeType` COMPETITION and its `scopeId`; COMPETITION_MANAGER, RESULTS_OFFICER, SCORER, DATA_ENTRY) " +
            "or at a contest (`scopeType` CONTEST and its `scopeId`; SCORER only). " +
            "A team or competition that isn't in the tenant, or is archived, is AUTH_SCOPE_NOT_FOUND on `scopeId`, as is a " +
            "contest that is a draft, over or off, or of an archived competition. A role held tenant-wide and at a team are two assignments. Only an owner grants TENANT_OWNER. " +
            $"Returns the member. {MemberEndpoints.VersionNote}")
        .RequireAction(IdentityActions.RoleAssign)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<AssignRoleRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            IdentityErrors.MembershipNotFound, IdentityErrors.RoleNotAssignable, IdentityErrors.ScopeNotFound, IdentityErrors.RoleAlreadyAssigned,
            IdentityErrors.MembershipTransitionInvalid, IdentityErrors.OwnerRequired, IdentityErrors.ConcurrencyConflict);

    private static async Task<Results<Created<MemberResponse>, ProblemHttpResult>> HandleAsync(
        Guid membershipId,
        AssignRoleRequest request,
        AssignRoleHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var result = await handler.HandleAsync(membershipId, request, ifMatch, cancellationToken);
        if (result.IsFailure)
        {
            var problem = result.Error.ToProblem();
            if (result.Error == IdentityErrors.ScopeNotFound)
            {
                problem.ProblemDetails.Extensions[ProblemFields.Errors] = new List<FieldError> { new("scopeId", result.Error.Code) };
            }

            return problem;
        }

        result.Value.SetETag(httpContext.Response);
        return TypedResults.Created(MemberEndpoints.PathOf(membershipId), result.Value);
    }
}
