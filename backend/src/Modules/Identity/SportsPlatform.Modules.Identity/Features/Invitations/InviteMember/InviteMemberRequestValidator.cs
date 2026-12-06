using FluentValidation;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Identity.Domain.Memberships;

namespace SportsPlatform.Modules.Identity.Features.Invitations.InviteMember;

/// <summary>
/// Shape only: exactly one of <c>roleCodes</c> and <c>roles</c>, each naming at least one role, and a scope below the tenant
/// names its resource (a tenant-wide one names none). Whether the roles exist and fit their scopes is the handler's (<c>AUTH_ROLE_NOT_ASSIGNABLE</c>), and
/// whether the resources do (<c>AUTH_SCOPE_NOT_FOUND</c>).
/// </summary>
public sealed class InviteMemberRequestValidator : AbstractValidator<InviteMemberRequest>
{
    /// <summary>More than every tenant role, so a real request never reaches it.</summary>
    public const int MaxRoles = 10;

    private static readonly string _codeRule = $"a role code of at most {RoleAssignment.RoleCodeMaxLength} characters";

    public InviteMemberRequestValidator()
    {
        RuleFor(request => request.Email).InviteeEmail();

        RuleFor(request => request.RoleCodes)
            .Must(codes => codes is null)
            .When(request => request.Roles is not null)
            .WithMessage("Send either 'roleCodes' or 'roles', not both.");

        RuleFor(request => request.RoleCodes)
            .Cascade(CascadeMode.Stop)
            .Must(codes => codes is { Count: > 0 })
            .WithMessage("'roleCodes' or 'roles' must name at least one role.")
            .Must(codes => codes!.Count <= MaxRoles)
            .WithMessage($"'roleCodes' must name at most {MaxRoles} roles.")
            .Must(codes => codes!.All(IsCode))
            .WithMessage($"Each of 'roleCodes' must be {_codeRule}.")
            .When(request => request.Roles is null);

        RuleFor(request => request.Roles)
            .Cascade(CascadeMode.Stop)
            .Must(roles => roles!.Count > 0)
            .WithMessage("'roles' must name at least one role.")
            .Must(roles => roles!.Count <= MaxRoles)
            .WithMessage($"'roles' must name at most {MaxRoles} roles.")
            .When(request => request.Roles is not null && request.RoleCodes is null);

        RuleForEach(request => request.Roles)
            .Cascade(CascadeMode.Stop)
            .Must(role => role is not null)
            .WithMessage("Each of 'roles' must be a role.")
            .ChildRules(role =>
            {
                role.RuleFor(r => r!.Code)
                    .Must(IsCode)
                    .WithMessage($"'code' must be {_codeRule}.");
                role.RuleFor(r => r!.ScopeId)
                    .Must(id => id is { } value && value != Guid.Empty)
                    .When(r => r!.ScopeType is { } type && type != AssignmentScope.Tenant)
                    .WithMessage("'scopeId' must name the team, competition or contest the role is held at.");
                role.RuleFor(r => r!.ScopeId)
                    .Null()
                    .When(r => r!.ScopeType is null or AssignmentScope.Tenant)
                    .WithMessage("'scopeId' must be left out for a tenant-wide role.");
            })
            .When(request => request.Roles is { Count: <= MaxRoles } && request.RoleCodes is null);
    }

    private static bool IsCode(string? code) => !string.IsNullOrWhiteSpace(code) && code.Length <= RoleAssignment.RoleCodeMaxLength;
}
