using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Features.Editions.AmendEditionRules;

/// <summary>
/// An amendment of an edition's frozen rules as the API documents it (S09 D7): the changes to the template's editable
/// rules, replacing the current version's whole (<c>{}</c> for the template's own values), and why. The template, the
/// format, their versions and the format's parameters stay as frozen, so any other member is refused. The reason is kept
/// permanently with the version and in the audit trail and is not redacted: it must not contain personal data.
/// <c>version</c>, when sent, must be the edition's current one (or <c>If-Match</c>). Read as <see cref="AmendEditionRulesBody"/>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AmendEditionRulesRequest(
    IReadOnlyDictionary<string, ParameterValue> Overrides,
    string Reason,
    uint? Version = null);

/// <summary><see cref="AmendEditionRulesRequest"/> as read: the overrides stay JSON until the resolver reads each one.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AmendEditionRulesBody(
    IReadOnlyDictionary<string, JsonElement>? Overrides = null,
    string? Reason = null,
    uint? Version = null);

/// <summary>The overrides (an object, possibly empty) and a reason of 1–500 characters after trimming.</summary>
public sealed class AmendEditionRulesBodyValidator : AbstractValidator<AmendEditionRulesBody>
{
    public AmendEditionRulesBodyValidator()
    {
        RuleFor(body => body.Overrides)
            .NotNull()
            .WithMessage("'overrides' is required: the changes to the template's editable rules, {} for none.");
        RuleFor(body => body.Reason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("'reason' must not be empty.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code)
            .Must(reason => reason!.Trim().Length <= EditionRulesVersion.ReasonMaxLength)
            .WithMessage($"'reason' must be at most {EditionRulesVersion.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
    }
}
