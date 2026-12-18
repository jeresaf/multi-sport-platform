using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// A new edition as the API documents it (S09 D3, D5): a label, the edition's days, the registration days (optional,
/// informative), the entry mode and the rules. The endpoint reads it as <see cref="CreateEditionBody"/>, so a rules value
/// of the wrong shape is answered on its own field.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateEditionRequest(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    EditionEntryMode EntryMode,
    EditionRulesRequest Rules,
    DateOnly? RegistrationOpensOn = null,
    DateOnly? RegistrationClosesOn = null);

/// <summary>
/// An edition's details and rules, replaced whole (S09 D5, D6): what isn't sent is cleared; once the rules are frozen
/// they must be the current ones. <c>version</c>, when sent,
/// must be the edition's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateEditionRequest(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    EditionEntryMode EntryMode,
    EditionRulesRequest Rules,
    DateOnly? RegistrationOpensOn = null,
    DateOnly? RegistrationClosesOn = null,
    uint? Version = null);

/// <summary>
/// What the edition asks the resolver (S09 D5), as the preview takes it: a ruleset template of the competition's sport
/// (its latest version when left out), one of the template's formats (its latest version when left out) with its
/// parameters, and the changes to the template's editable rules keyed by their dotted paths (<c>lineup.bench_max</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionRulesRequest(
    EditionTemplateRequest Template,
    EditionFormatRequest Format,
    IReadOnlyDictionary<string, ParameterValue>? Overrides = null);

/// <summary>A ruleset template's code and a version (the latest when left out).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionTemplateRequest(string Code, int? Version = null);

/// <summary>A format of the template: its code, a version (the latest when left out) and its parameters by code.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionFormatRequest(
    string Code,
    int? Version = null,
    IReadOnlyDictionary<string, ParameterValue>? Parameters = null);

/// <summary>What a create and an update read alike.</summary>
public interface IEditionBody
{
    string? Label { get; }

    DateOnly? StartDate { get; }

    DateOnly? EndDate { get; }

    DateOnly? RegistrationOpensOn { get; }

    DateOnly? RegistrationClosesOn { get; }

    EditionEntryMode? EntryMode { get; }

    EditionRulesBody? Rules { get; }
}

/// <summary><see cref="CreateEditionRequest"/> as read: every member optional, the rules values still JSON.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateEditionBody(
    string? Label = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    EditionEntryMode? EntryMode = null,
    EditionRulesBody? Rules = null,
    DateOnly? RegistrationOpensOn = null,
    DateOnly? RegistrationClosesOn = null) : IEditionBody;

/// <summary><see cref="UpdateEditionRequest"/> as read.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateEditionBody(
    string? Label = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    EditionEntryMode? EntryMode = null,
    EditionRulesBody? Rules = null,
    DateOnly? RegistrationOpensOn = null,
    DateOnly? RegistrationClosesOn = null,
    uint? Version = null) : IEditionBody;

/// <summary><see cref="EditionRulesRequest"/> as read: the overrides stay JSON until the resolver reads each one.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionRulesBody(
    EditionTemplateBody? Template = null,
    EditionFormatBody? Format = null,
    IReadOnlyDictionary<string, JsonElement>? Overrides = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionTemplateBody(string? Code = null, int? Version = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditionFormatBody(
    string? Code = null,
    int? Version = null,
    IReadOnlyDictionary<string, JsonElement>? Parameters = null);

/// <summary>
/// The body's shape (S09 D3, D5): a label of up to 50 characters with something besides spaces, both days, the entry
/// mode, and rules with a template code and a format code; versions from 1 when sent. Whether the dates fit together and
/// the rules resolve is the handler's.
/// </summary>
public sealed class EditionBodyValidator<T> : AbstractValidator<T>
    where T : IEditionBody
{
    public EditionBodyValidator()
    {
        RuleFor(body => body.Label)
            .Cascade(CascadeMode.Stop)
            .Must(label => !string.IsNullOrWhiteSpace(label))
            .WithMessage("'label' is required, e.g. 2027.")
            .Must(label => label!.Trim().Length <= EditionDetails.LabelMaxLength)
            .WithMessage($"'label' must be at most {EditionDetails.LabelMaxLength} characters.");
        RuleFor(body => body.StartDate).NotNull().WithMessage("'startDate' is required: the edition's first day.");
        RuleFor(body => body.EndDate).NotNull().WithMessage("'endDate' is required: the edition's last day.");
        RuleFor(body => body.EntryMode).NotNull().WithMessage("'entryMode' is required: REGISTRATION or DIRECT.");
        RuleFor(body => body.Rules)
            .NotNull()
            .WithMessage("'rules' is required: a ruleset template, one of its formats and any changes.");

        When(body => body.Rules is not null, () =>
        {
            RuleFor(body => body.Rules!.Template)
                .NotNull()
                .OverridePropertyName("rules.template")
                .WithMessage("'rules.template' is required: a ruleset template's code.");
            RuleFor(body => body.Rules!.Template!.Code)
                .NotEmpty()
                .When(body => body.Rules!.Template is not null)
                .OverridePropertyName("rules.template.code")
                .WithMessage("'rules.template.code' is required.");
            RuleFor(body => body.Rules!.Template!.Version)
                .GreaterThanOrEqualTo(1)
                .When(body => body.Rules!.Template?.Version is not null)
                .OverridePropertyName("rules.template.version")
                .WithMessage("'rules.template.version' must be a whole number from 1, or left out for the latest.");
            RuleFor(body => body.Rules!.Format)
                .NotNull()
                .OverridePropertyName("rules.format")
                .WithMessage("'rules.format' is required: one of the template's formats, with its code.");
            RuleFor(body => body.Rules!.Format!.Code)
                .NotEmpty()
                .When(body => body.Rules!.Format is not null)
                .OverridePropertyName("rules.format.code")
                .WithMessage("'rules.format.code' is required: the code of one of the template's formats.");
            RuleFor(body => body.Rules!.Format!.Version)
                .GreaterThanOrEqualTo(1)
                .When(body => body.Rules!.Format?.Version is not null)
                .OverridePropertyName("rules.format.version")
                .WithMessage("'rules.format.version' must be a whole number from 1, or left out for the latest.");
        });
    }
}

public sealed class CreateEditionBodyValidator : AbstractValidator<CreateEditionBody>
{
    public CreateEditionBodyValidator() => Include(new EditionBodyValidator<CreateEditionBody>());
}

public sealed class UpdateEditionBodyValidator : AbstractValidator<UpdateEditionBody>
{
    public UpdateEditionBodyValidator() => Include(new EditionBodyValidator<UpdateEditionBody>());
}
