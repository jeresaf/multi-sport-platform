using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.UpdateFixturePolicy;

/// <summary>
/// The fixture rules, replaced whole (S10 D11). <c>version</c>, when sent, must be the rules' current one (0 for the
/// defaults), or <c>If-Match</c>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateFixturePolicyRequest(
    ConflictHandling? EntrantConflict,
    int? EntrantGapMinutes,
    ConflictHandling? VenueConflict,
    int? VenueBufferMinutes,
    uint? Version = null);

/// <summary>Every rule is required.</summary>
public sealed class UpdateFixturePolicyRequestValidator : AbstractValidator<UpdateFixturePolicyRequest>
{
    public UpdateFixturePolicyRequestValidator()
    {
        RuleFor(request => request.EntrantConflict).NotNull().WithMessage("'entrantConflict' is required.");
        RuleFor(request => request.EntrantGapMinutes)
            .Must(minutes => minutes is >= 0 and <= FixtureRules.EntrantGapMaxMinutes)
            .WithMessage($"'entrantGapMinutes' is required, from 0 to {FixtureRules.EntrantGapMaxMinutes}.");
        RuleFor(request => request.VenueConflict).NotNull().WithMessage("'venueConflict' is required.");
        RuleFor(request => request.VenueBufferMinutes)
            .Must(minutes => minutes is >= 0 and <= FixtureRules.VenueBufferMaxMinutes)
            .WithMessage($"'venueBufferMinutes' is required, from 0 to {FixtureRules.VenueBufferMaxMinutes}.");
    }
}
