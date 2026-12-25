using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;

/// <summary>An extra fixture (S10 D7): a round of a league stage and two entrants, by their registrations.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateFixtureRequest(Guid? RoundId, Guid? HomeRegistrationId, Guid? AwayRegistrationId);

public sealed class CreateFixtureRequestValidator : AbstractValidator<CreateFixtureRequest>
{
    public CreateFixtureRequestValidator()
    {
        RuleFor(request => request.RoundId).NotEmpty().WithMessage("'roundId' is required.");
        RuleFor(request => request.HomeRegistrationId).NotEmpty().WithMessage("'homeRegistrationId' is required.");
        RuleFor(request => request.AwayRegistrationId).NotEmpty().WithMessage("'awayRegistrationId' is required.");
    }
}
