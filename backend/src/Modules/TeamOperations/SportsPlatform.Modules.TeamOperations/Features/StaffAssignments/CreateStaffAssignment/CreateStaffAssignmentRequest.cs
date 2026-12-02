using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.CreateStaffAssignment;

/// <summary>
/// A new staff assignment of the route's team (S08 D10): the person, the role (a <c>staff_roles</c> code of the team's
/// variant) and the first day (<c>startDate</c>, the tenant's today when left out). A past assignment also sends
/// <c>endDate</c> and <c>endReason</c> (and <c>endNote</c>, needed for <c>OTHER</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateStaffAssignmentRequest(
    Guid? PersonId,
    string? Role,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    MembershipEndReason? EndReason = null,
    string? EndNote = null)
{
    /// <summary>Whether the request records a past assignment (it sends <c>endDate</c>); a method, so no body member.</summary>
    public bool IsPast() => EndDate is not null;
}

/// <summary>
/// The request's shape: a person; a role code of at most 50 characters; an end date and an end reason together or
/// neither; a note of at most 500 characters, needed with <c>OTHER</c>; never <c>ADDED_IN_ERROR</c> or
/// <c>LOAN_RETURNED</c>. The dates against today, the team, the person and the role are the handler's.
/// </summary>
public sealed class CreateStaffAssignmentRequestValidator : AbstractValidator<CreateStaffAssignmentRequest>
{
    public CreateStaffAssignmentRequestValidator()
    {
        RuleFor(request => request.PersonId)
            .Must(id => id is not null && id != Guid.Empty)
            .WithMessage("'personId' is required.");
        RuleFor(request => request.Role)
            .Cascade(CascadeMode.Stop)
            .Must(role => !string.IsNullOrWhiteSpace(role))
            .WithMessage("'role' is required.")
            .Must(role => role!.Length <= StaffAssignment.RoleMaxLength)
            .WithMessage($"'role' must be at most {StaffAssignment.RoleMaxLength} characters.");
        RuleFor(request => request.StartDate)
            .GreaterThanOrEqualTo(CreatePlayerMembershipRequestValidator.MinDate)
            .WithMessage($"'startDate' must be {CreatePlayerMembershipRequestValidator.MinDate:yyyy-MM-dd} or later.");
        RuleFor(request => request.EndDate)
            .NotNull()
            .When(request => request.EndReason is not null)
            .WithMessage("'endDate' is required with 'endReason'.");
        RuleFor(request => request.EndReason)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .When(request => request.EndDate is not null)
            .WithMessage("'endReason' is required with 'endDate'.")
            .NotEqual(MembershipEndReason.AddedInError)
            .WithMessage("'endReason' can't be ADDED_IN_ERROR on a past assignment: that reason ends one added by mistake.")
            .Must(reason => reason is null || StaffAssignment.IsEndReason(reason.Value))
            .WithMessage("'endReason' can't be LOAN_RETURNED: a staff assignment has no loan.");
        RuleFor(request => request.EndNote)
            .Null()
            .When(request => request.EndReason is null)
            .WithMessage("'endNote' goes with 'endReason'.");
        RuleFor(request => request.EndNote)
            .Cascade(CascadeMode.Stop)
            .Must((request, note) => request.EndReason != MembershipEndReason.Other || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'endNote' is required when the reason is OTHER.")
            .Must(note => note is null || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'endNote' can't be blank.")
            .Must(note => note is null || note.Trim().Length <= StaffAssignment.EndNoteMaxLength)
            .WithMessage($"'endNote' must be at most {StaffAssignment.EndNoteMaxLength} characters.");
    }
}
