using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.UpdatePlayerMembership;

/// <summary>
/// An open membership's correction (S08 D9), replaced whole: the first day (required), the position and the shirt
/// number (left out: cleared). Under the tenant's <c>WARN</c> rule, <c>shirtNumberReviewed</c> confirms a number another
/// member wears (D7). The loan flag and an ended membership's dates don't change: end it and add another.
/// <c>version</c>, when sent, must be the membership's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdatePlayerMembershipRequest(
    DateOnly? StartDate,
    string? Position = null,
    string? ShirtNumber = null,
    bool ShirtNumberReviewed = false,
    uint? Version = null);

/// <summary>
/// The request's shape: a start date (from 1900), a position code at most 50 characters, a shirt number of one to three
/// digits, <c>shirtNumberReviewed</c> only with a number. The dates against today, the codes and the rules are the
/// handler's.
/// </summary>
public sealed class UpdatePlayerMembershipRequestValidator : AbstractValidator<UpdatePlayerMembershipRequest>
{
    public UpdatePlayerMembershipRequestValidator()
    {
        RuleFor(request => request.StartDate)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage("'startDate' is required.")
            .GreaterThanOrEqualTo(CreatePlayerMembershipRequestValidator.MinDate)
            .WithMessage($"'startDate' must be {CreatePlayerMembershipRequestValidator.MinDate:yyyy-MM-dd} or later.");
        RuleFor(request => request.Position)
            .Cascade(CascadeMode.Stop)
            .Must(position => position is null || !string.IsNullOrWhiteSpace(position))
            .WithMessage("'position' can't be blank.")
            .Must(position => position is null || position.Length <= PlayerMembership.PositionMaxLength)
            .WithMessage($"'position' must be at most {PlayerMembership.PositionMaxLength} characters.");
        RuleFor(request => request.ShirtNumber)
            .Must(number => number is null || ShirtNumbers.IsValid(number))
            .WithMessage("'shirtNumber' must be one to three digits.");
        RuleFor(request => request.ShirtNumberReviewed)
            .Must((request, reviewed) => !reviewed || request.ShirtNumber is not null)
            .WithMessage("'shirtNumberReviewed' goes with 'shirtNumber'.");
    }
}
