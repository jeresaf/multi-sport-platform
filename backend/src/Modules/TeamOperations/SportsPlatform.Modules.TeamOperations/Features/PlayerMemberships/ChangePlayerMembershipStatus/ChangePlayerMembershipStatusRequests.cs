using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ChangePlayerMembershipStatus;

/// <summary>
/// The body of <c>suspend</c> (audit <c>REQUIRED_WITH_REASON</c>) and the optional body of <c>reinstate</c>. The reason
/// is kept permanently in the status history and the audit trail and is not redacted: it must not contain personal
/// data. <c>version</c>, when sent, must be the membership's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SuspendPlayerMembershipRequest(string? Reason, uint? Version = null);

/// <inheritdoc cref="SuspendPlayerMembershipRequest"/>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReinstatePlayerMembershipRequest(string? Reason = null, uint? Version = null);

/// <summary>
/// The body of <c>end</c> (S08 D5): the end reason, the last day as a member (the tenant's today when left out) and a
/// note, needed with <c>OTHER</c> and kept permanently: no personal data. <c>version</c> as for the other changes.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EndPlayerMembershipRequest(
    MembershipEndReason? EndReason, DateOnly? EndDate = null, string? Note = null, uint? Version = null);

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class SuspendPlayerMembershipRequestValidator : AbstractValidator<SuspendPlayerMembershipRequest>
{
    public SuspendPlayerMembershipRequestValidator() => RuleFor(request => request.Reason)
        .Cascade(CascadeMode.Stop)
        .Must(reason => !string.IsNullOrWhiteSpace(reason))
        .WithMessage("'reason' must not be empty.")
        .WithErrorCode(CommonErrors.ReasonRequired.Code)
        .Must(reason => reason!.Trim().Length <= PlayerMembershipStatusChange.ReasonMaxLength)
        .WithMessage($"'reason' must be at most {PlayerMembershipStatusChange.ReasonMaxLength} characters.")
        .WithErrorCode(CommonErrors.ReasonRequired.Code);
}

/// <summary>An optional reason: when sent, 1–500 characters after trimming.</summary>
public sealed class ReinstatePlayerMembershipRequestValidator : AbstractValidator<ReinstatePlayerMembershipRequest>
{
    public ReinstatePlayerMembershipRequestValidator() => RuleFor(request => request.Reason)
        .Cascade(CascadeMode.Stop)
        .Must(reason => reason is null || !string.IsNullOrWhiteSpace(reason))
        .WithMessage("'reason' can't be blank.")
        .Must(reason => reason is null || reason.Trim().Length <= PlayerMembershipStatusChange.ReasonMaxLength)
        .WithMessage($"'reason' must be at most {PlayerMembershipStatusChange.ReasonMaxLength} characters.");
}

/// <summary>An end reason; a note of at most 500 characters, needed with <c>OTHER</c>. The date against the membership and today is the handler's.</summary>
public sealed class EndPlayerMembershipRequestValidator : AbstractValidator<EndPlayerMembershipRequest>
{
    public EndPlayerMembershipRequestValidator()
    {
        RuleFor(request => request.EndReason)
            .NotNull()
            .WithMessage("'endReason' is required.");
        RuleFor(request => request.Note)
            .Cascade(CascadeMode.Stop)
            .Must((request, note) => request.EndReason != MembershipEndReason.Other || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'note' is required when the reason is OTHER.")
            .Must(note => note is null || !string.IsNullOrWhiteSpace(note))
            .WithMessage("'note' can't be blank.")
            .Must(note => note is null || note.Trim().Length <= PlayerMembership.EndNoteMaxLength)
            .WithMessage($"'note' must be at most {PlayerMembership.EndNoteMaxLength} characters.");
    }
}
