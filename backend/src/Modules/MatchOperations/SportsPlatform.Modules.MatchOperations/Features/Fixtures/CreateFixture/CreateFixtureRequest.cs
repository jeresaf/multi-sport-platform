using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;

/// <summary>
/// A fixture by hand (S10 D7): <c>pairingId</c> alone, to replace that pairing's cancelled fixture; or an extra one, by a
/// round of a league stage and two entrants' registrations.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateFixtureRequest(
    Guid? RoundId = null, Guid? HomeRegistrationId = null, Guid? AwayRegistrationId = null, Guid? PairingId = null);

public sealed class CreateFixtureRequestValidator : AbstractValidator<CreateFixtureRequest>
{
    public CreateFixtureRequestValidator()
    {
        When(request => request.PairingId is null, () =>
        {
            RuleFor(request => request.RoundId).NotEmpty().WithMessage("'roundId' is required.");
            RuleFor(request => request.HomeRegistrationId).NotEmpty().WithMessage("'homeRegistrationId' is required.");
            RuleFor(request => request.AwayRegistrationId).NotEmpty().WithMessage("'awayRegistrationId' is required.");
        }).Otherwise(() => RuleFor(request => request.PairingId)
            .Must((request, id) => id != Guid.Empty && request is { RoundId: null, HomeRegistrationId: null, AwayRegistrationId: null })
            .WithMessage("'pairingId' must be a pairing's ID, sent alone."));
    }
}
