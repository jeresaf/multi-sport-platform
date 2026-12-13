using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Registry.Contracts.Organisations;

namespace SportsPlatform.Modules.Competitions.Features.Competitions;

/// <summary>What a create and an update both send (S09 D2).</summary>
public interface ICompetitionDetailsRequest
{
    string? Name { get; }

    string? ShortName { get; }

    Guid? GoverningOrganisationId { get; }

    string? Description { get; }
}

/// <summary>
/// The shape of <see cref="ICompetitionDetailsRequest"/>: a name of 1–100 characters, a short name of up to 30 and a
/// description of up to 1,000, each after trimming. Whether the name has a letter or a digit and the governing
/// organisation are the handler's.
/// </summary>
public sealed class CompetitionDetailsValidator<T> : AbstractValidator<T>
    where T : ICompetitionDetailsRequest
{
    public CompetitionDetailsValidator()
    {
        Text(RuleFor(request => request.Name), "name", CompetitionDetails.NameMaxLength, required: true);
        Text(RuleFor(request => request.ShortName), "shortName", CompetitionDetails.ShortNameMaxLength, required: false);
        Text(RuleFor(request => request.Description), "description", CompetitionDetails.DescriptionMaxLength, required: false);
    }

    private static void Text(IRuleBuilderInitial<T, string?> rule, string field, int maxLength, bool required) => rule
        .Cascade(CascadeMode.Stop)
        .Must(text => !required || !string.IsNullOrWhiteSpace(text))
        .WithMessage($"'{field}' must not be empty.")
        .Must(text => text is null || text.Trim().Length <= maxLength)
        .WithMessage($"'{field}' must be at most {maxLength} characters.");
}

/// <summary>
/// The details to save, trimmed (a blank optional text is none), or the first refusal: a name without a letter or a digit
/// has no name key (<c>COMPETITION_NAME_INVALID</c>), and a governing organisation the request sets or changes must be
/// one of the tenant's that isn't archived (<c>COMPETITION_GOVERNING_ORGANISATION_INVALID</c>). The name check against
/// other competitions needs the lock: the use case runs it.
/// </summary>
internal static class CompetitionDetailsRules
{
    public static async Task<(CompetitionDetails? Details, ProblemHttpResult? Refusal)> CheckAsync(
        ICompetitionDetailsRequest request,
        Guid? currentOrganisationId,
        IOrganisationDirectory organisations,
        CancellationToken cancellationToken)
    {
        var name = request.Name!.Trim();
        if (Competition.NameKeyOf(name).Length == 0)
        {
            return (null, new FieldRefusal(CompetitionsErrors.CompetitionNameInvalid, "name").ToProblem());
        }

        if (request.GoverningOrganisationId is { } organisationId && organisationId != currentOrganisationId
            && await CompetitionChanges.CheckGoverningOrganisationAsync(organisations, organisationId, cancellationToken) is { } refusal)
        {
            return (null, refusal);
        }

        return (new CompetitionDetails(name, Optional(request.ShortName), request.GoverningOrganisationId, Optional(request.Description)), null);
    }

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
