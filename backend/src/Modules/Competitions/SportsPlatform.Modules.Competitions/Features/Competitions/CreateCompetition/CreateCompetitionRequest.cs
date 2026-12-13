using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.Competitions.Domain.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;

/// <summary>A new competition (S09 D2): its variant (enabled for the tenant) and its details. The slug is proposed from the name.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateCompetitionRequest(
    string? Variant,
    string? Name,
    string? ShortName = null,
    Guid? GoverningOrganisationId = null,
    string? Description = null) : ICompetitionDetailsRequest;

/// <summary>A variant code and <see cref="CompetitionDetailsValidator{T}"/>; whether the variant is enabled is the handler's.</summary>
public sealed class CreateCompetitionRequestValidator : AbstractValidator<CreateCompetitionRequest>
{
    public CreateCompetitionRequestValidator()
    {
        Include(new CompetitionDetailsValidator<CreateCompetitionRequest>());
        RuleFor(request => request.Variant)
            .Cascade(CascadeMode.Stop)
            .Must(variant => !string.IsNullOrWhiteSpace(variant))
            .WithMessage("'variant' is required.")
            .Must(variant => variant!.Trim().Length <= CompetitionDetails.VariantMaxLength)
            .WithMessage($"'variant' must be at most {CompetitionDetails.VariantMaxLength} characters.");
    }
}
