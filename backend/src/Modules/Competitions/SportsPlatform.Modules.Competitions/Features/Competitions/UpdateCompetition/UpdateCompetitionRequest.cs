using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.UpdateCompetition;

/// <summary>
/// A competition's details, replaced whole (S09 D2): what isn't sent is cleared. The variant and the slug never change;
/// <c>version</c>, when sent, must be the competition's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCompetitionRequest(
    string? Name,
    string? ShortName = null,
    Guid? GoverningOrganisationId = null,
    string? Description = null,
    uint? Version = null) : ICompetitionDetailsRequest;

/// <summary><see cref="CompetitionDetailsValidator{T}"/>.</summary>
public sealed class UpdateCompetitionRequestValidator : AbstractValidator<UpdateCompetitionRequest>
{
    public UpdateCompetitionRequestValidator() => Include(new CompetitionDetailsValidator<UpdateCompetitionRequest>());
}
