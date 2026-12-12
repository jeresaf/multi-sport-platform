using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ChangeCompetitionStatus;

/// <summary>
/// The status to move a competition to and why (S09 D2; audit <c>REQUIRED_WITH_REASON</c> for every move, owner, S09-T1a
/// plan). The reason is kept permanently in the status history and the audit trail and is not redacted: it must not
/// contain personal data. <c>version</c>, when sent, must be the competition's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangeCompetitionStatusRequest(CompetitionStatus? Status, string? Reason, uint? Version = null);

/// <summary>A status, and a reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class ChangeCompetitionStatusRequestValidator : AbstractValidator<ChangeCompetitionStatusRequest>
{
    public ChangeCompetitionStatusRequestValidator()
    {
        RuleFor(request => request.Status).NotNull().WithMessage("'status' must not be empty.");
        RuleFor(request => request.Reason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("'reason' must not be empty.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code)
            .Must(reason => reason!.Trim().Length <= CompetitionStatusChange.ReasonMaxLength)
            .WithMessage($"'reason' must be at most {CompetitionStatusChange.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
    }
}
