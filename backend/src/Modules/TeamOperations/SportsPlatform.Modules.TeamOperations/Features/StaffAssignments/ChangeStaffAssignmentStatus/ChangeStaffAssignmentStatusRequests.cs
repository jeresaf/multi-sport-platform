using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ChangeStaffAssignmentStatus;

/// <summary>
/// The body of <c>suspend</c> (audit <c>REQUIRED_WITH_REASON</c>) and the optional body of <c>reinstate</c>. The reason
/// is kept permanently in the status history and the audit trail: no personal data. <c>version</c>, when sent, must be
/// the assignment's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SuspendStaffAssignmentRequest(string? Reason, uint? Version = null);

/// <inheritdoc cref="SuspendStaffAssignmentRequest"/>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReinstateStaffAssignmentRequest(string? Reason = null, uint? Version = null);

/// <summary>
/// The body of <c>end</c> (S08 D10): the end reason, the last day in the role (the tenant's today when left out) and a
/// note, needed with <c>OTHER</c> and kept permanently: no personal data.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EndStaffAssignmentRequest(
    MembershipEndReason? EndReason, DateOnly? EndDate = null, string? Note = null, uint? Version = null);

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class SuspendStaffAssignmentRequestValidator : AbstractValidator<SuspendStaffAssignmentRequest>
{
    public SuspendStaffAssignmentRequestValidator() => RuleFor(request => request.Reason)
        .Cascade(CascadeMode.Stop)
        .Must(reason => !string.IsNullOrWhiteSpace(reason))
        .WithMessage("'reason' must not be empty.")
        .WithErrorCode(CommonErrors.ReasonRequired.Code)
        .Must(reason => reason!.Trim().Length <= StaffAssignmentStatusChange.ReasonMaxLength)
        .WithMessage($"'reason' must be at most {StaffAssignmentStatusChange.ReasonMaxLength} characters.")
        .WithErrorCode(CommonErrors.ReasonRequired.Code);
}

/// <summary>An optional reason: when sent, 1–500 characters after trimming.</summary>
public sealed class ReinstateStaffAssignmentRequestValidator : AbstractValidator<ReinstateStaffAssignmentRequest>
{
    public ReinstateStaffAssignmentRequestValidator() => RuleFor(request => request.Reason)
        .Cascade(CascadeMode.Stop)
        .Must(reason => reason is null || !string.IsNullOrWhiteSpace(reason))
        .WithMessage("'reason' can't be blank.")
        .Must(reason => reason is null || reason.Trim().Length <= StaffAssignmentStatusChange.ReasonMaxLength)
        .WithMessage($"'reason' must be at most {StaffAssignmentStatusChange.ReasonMaxLength} characters.");
}

/// <summary>An end reason other than <c>LOAN_RETURNED</c>; a note of at most 500 characters, needed with <c>OTHER</c>.</summary>
public sealed class EndStaffAssignmentRequestValidator : AbstractValidator<EndStaffAssignmentRequest>
{
    public EndStaffAssignmentRequestValidator()
    {
        RuleFor(request => request.EndReason)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage("'endReason' is required.")
            .Must(reason => StaffAssignment.IsEndReason(reason!.Value))
            .WithMessage("'endReason' can't be LOAN_RETURNED: a staff assignment has no loan.");
        RuleFor(request => request.Note)
            .Cascade(CascadeMode.Stop)
            .Must((request, note) => request.EndReason != MembershipEndReason.Other || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'note' is required when the reason is OTHER.")
            .Must(note => note is null || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'note' can't be blank.")
            .Must(note => note is null || note.Trim().Length <= StaffAssignment.EndNoteMaxLength)
            .WithMessage($"'note' must be at most {StaffAssignment.EndNoteMaxLength} characters.");
    }
}
