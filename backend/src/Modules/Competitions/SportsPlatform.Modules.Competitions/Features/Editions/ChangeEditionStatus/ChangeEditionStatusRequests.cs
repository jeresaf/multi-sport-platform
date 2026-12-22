using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;

/// <summary>
/// The optional body of opening and closing registration (S09 D4): <c>version</c>, when sent, must be the edition's
/// current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangeEditionRegistrationRequest(uint? Version = null);

/// <summary>
/// Why an edition is cancelled (S09 D4; audit <c>REQUIRED_WITH_REASON</c>). The reason is kept permanently in the status
/// history and the audit trail and is not redacted: it must not contain personal data.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelEditionRequest(string? Reason, uint? Version = null);

/// <summary>The optional body of starting an edition (S09 D4): <c>version</c>, as opening and closing registration take.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StartEditionRequest(uint? Version = null);

public sealed class ChangeEditionRegistrationRequestValidator : AbstractValidator<ChangeEditionRegistrationRequest>;

public sealed class StartEditionRequestValidator : AbstractValidator<StartEditionRequest>;

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class CancelEditionRequestValidator : AbstractValidator<CancelEditionRequest>
{
    public CancelEditionRequestValidator() =>
        RuleFor(request => request.Reason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("'reason' must not be empty.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code)
            .Must(reason => reason!.Trim().Length <= EditionStatusChange.ReasonMaxLength)
            .WithMessage($"'reason' must be at most {EditionStatusChange.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
}
