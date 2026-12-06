using FluentValidation;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Identity.Domain.Memberships;

namespace SportsPlatform.Modules.Identity.Features.Members.AssignRole;

/// <summary>
/// A role code is required, and a scope below the tenant names its resource (<c>scopeId</c>); whether the role exists
/// and fits the scope is the handler's (<c>AUTH_ROLE_NOT_ASSIGNABLE</c>), and whether the resource does
/// (<c>AUTH_SCOPE_NOT_FOUND</c>).
/// </summary>
public sealed class AssignRoleRequestValidator : AbstractValidator<AssignRoleRequest>
{
    public AssignRoleRequestValidator()
    {
        RuleFor(request => request.RoleCode)
            .Cascade(CascadeMode.Stop)
            .Must(code => !string.IsNullOrWhiteSpace(code))
            .WithMessage("'roleCode' must not be empty.")
            .Must(code => code!.Length <= RoleAssignment.RoleCodeMaxLength)
            .WithMessage($"'roleCode' must be at most {RoleAssignment.RoleCodeMaxLength} characters.");

        RuleFor(request => request.ScopeId)
            .Must(id => id is { } value && value != Guid.Empty)
            .When(request => request.ScopeType is { } type && type != AssignmentScope.Tenant)
            .WithMessage("'scopeId' must name the team, competition or contest the role is held at.");
    }
}
