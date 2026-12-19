using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Registrations;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;

/// <summary>
/// The optional body of approving, waitlisting and withdrawing (S09 D8): <c>version</c>, when sent, must be the
/// registration's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegistrationDecisionRequest(uint? Version = null);

/// <summary>
/// Why a registration is rejected or an entrant disqualified (S09 D8; audit <c>REQUIRED_WITH_REASON</c>). The reason is
/// kept permanently in the registration, its history and the audit trail and is not redacted: it must not contain
/// personal data.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegistrationReasonRequest(string? Reason, uint? Version = null);

public sealed class RegistrationDecisionRequestValidator : AbstractValidator<RegistrationDecisionRequest>;

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class RegistrationReasonRequestValidator : AbstractValidator<RegistrationReasonRequest>
{
    public RegistrationReasonRequestValidator() =>
        RuleFor(request => request.Reason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("'reason' must not be empty.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code)
            .Must(reason => reason!.Trim().Length <= Registration.ReasonMaxLength)
            .WithMessage($"'reason' must be at most {Registration.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
}
