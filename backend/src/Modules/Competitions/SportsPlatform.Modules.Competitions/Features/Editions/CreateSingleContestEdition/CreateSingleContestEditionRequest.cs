using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Features.Editions.CreateSingleContestEdition;

/// <summary>
/// The edition of one contest (S10 D20): its day, the two teams, a ruleset template of the competition's sport (its latest
/// version is used) and a label (made from the teams' names and the day when left out).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateSingleContestEditionRequest(
    DateOnly? Date,
    Guid? HomeTeamId,
    Guid? AwayTeamId,
    SingleContestTemplateRequest? Template,
    string? Label = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SingleContestTemplateRequest(string? Code);

/// <summary>The day, two different teams and the template's code; a label, when sent, as an edition's.</summary>
public sealed class CreateSingleContestEditionRequestValidator : AbstractValidator<CreateSingleContestEditionRequest>
{
    public CreateSingleContestEditionRequestValidator()
    {
        RuleFor(request => request.Date).NotNull().WithMessage("'date' is required: the day of the contest.");
        RuleFor(request => request.HomeTeamId)
            .Must(teamId => teamId is { } id && id != Guid.Empty)
            .WithMessage("'homeTeamId' is required.");
        RuleFor(request => request.AwayTeamId)
            .Cascade(CascadeMode.Stop)
            .Must(teamId => teamId is { } id && id != Guid.Empty)
            .WithMessage("'awayTeamId' is required.")
            .Must((request, teamId) => teamId != request.HomeTeamId)
            .WithMessage("'awayTeamId' is another team than 'homeTeamId'.");
        RuleFor(request => request.Template)
            .Must(template => !string.IsNullOrWhiteSpace(template?.Code))
            .OverridePropertyName("template.code")
            .WithMessage("'template.code' is required: a ruleset template's code.");
        RuleFor(request => request.Label)
            .Must(label => label is null || (!string.IsNullOrWhiteSpace(label) && label.Trim().Length <= EditionDetails.LabelMaxLength))
            .WithMessage($"'label', when sent, is 1–{EditionDetails.LabelMaxLength} characters.");
    }
}
