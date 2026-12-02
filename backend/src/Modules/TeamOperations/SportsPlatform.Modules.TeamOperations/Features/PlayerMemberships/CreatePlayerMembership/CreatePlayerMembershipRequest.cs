using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;

/// <summary>
/// A new membership of the route's team (S08 D2–D8): the person, the first day (<c>startDate</c>, the tenant's today
/// when left out), and the optional position, shirt number and loan flag. A past membership also sends
/// <c>endDate</c> and <c>endReason</c> (and <c>endNote</c>, needed for <c>OTHER</c>). After a conflict,
/// <c>endCurrent</c> ends the membership it named the day before this one starts (a move, D6). Under the tenant's
/// <c>WARN</c> rule, <c>shirtNumberReviewed</c> confirms a number another member wears (D7).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePlayerMembershipRequest(
    Guid? PersonId,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    MembershipEndReason? EndReason = null,
    string? EndNote = null,
    string? Position = null,
    string? ShirtNumber = null,
    bool IsLoan = false,
    EndCurrentMembershipRequest? EndCurrent = null,
    bool ShirtNumberReviewed = false)
{
    /// <summary>
    /// Whether the request records a past membership (it sends <c>endDate</c>). A method, not a property, so the body has
    /// no such member: <c>isPast</c> sent is refused as unknown (review #148 R1).
    /// </summary>
    public bool IsPast() => EndDate is not null;
}

/// <summary>The current membership to end with this one (S08 D6): the id a conflict answered, the reason and an optional note.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EndCurrentMembershipRequest(Guid? MembershipId, MembershipEndReason? EndReason, string? Note = null);

/// <summary>
/// The request's shape: a person; an end date and an end reason together or neither; a note at most 500 characters,
/// needed with <c>OTHER</c>; a position code at most 50 characters; a shirt number of one to three digits; no
/// <c>endCurrent</c> on a past membership; never <c>ADDED_IN_ERROR</c> (that reason ends a membership on its own). The dates against today, the team, the person and the codes are the handler's.
/// </summary>
public sealed class CreatePlayerMembershipRequestValidator : AbstractValidator<CreatePlayerMembershipRequest>
{
    public static readonly DateOnly MinDate = new(1900, 1, 1);

    public CreatePlayerMembershipRequestValidator()
    {
        RuleFor(request => request.PersonId)
            .Must(id => id is not null && id != Guid.Empty)
            .WithMessage("'personId' is required.");
        RuleFor(request => request.StartDate)
            .GreaterThanOrEqualTo(MinDate)
            .WithMessage($"'startDate' must be {MinDate:yyyy-MM-dd} or later.");
        RuleFor(request => request.EndDate)
            .NotNull()
            .When(request => request.EndReason is not null)
            .WithMessage("'endDate' is required with 'endReason'.");
        RuleFor(request => request.EndReason)
            .NotNull()
            .When(request => request.EndDate is not null)
            .WithMessage("'endReason' is required with 'endDate'.");
        RuleFor(request => request.EndNote)
            .Null()
            .When(request => request.EndReason is null)
            .WithMessage("'endNote' goes with 'endReason'.");
        NoteRules(RuleFor(request => request.EndNote), request => request.EndReason, "endNote");
        RuleFor(request => request.EndReason)
            .NotEqual(MembershipEndReason.AddedInError)
            .WithMessage("'endReason' can't be ADDED_IN_ERROR on a past membership: that reason ends one added by mistake.");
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
        RuleFor(request => request.EndCurrent)
            .Null()
            .When(request => request.IsPast())
            .WithMessage("'endCurrent' can't go with a past membership.");
        When(request => request.EndCurrent is not null, () =>
        {
            RuleFor(request => request.EndCurrent!.MembershipId)
                .Must(id => id is not null && id != Guid.Empty)
                .WithMessage("'endCurrent.membershipId' is required.");
            RuleFor(request => request.EndCurrent!.EndReason)
                .Cascade(CascadeMode.Stop)
                .NotNull()
                .WithMessage("'endCurrent.endReason' is required.")
                .NotEqual(MembershipEndReason.AddedInError)
                .WithMessage("'endCurrent.endReason' can't be ADDED_IN_ERROR: end a membership added by mistake on its own.");
            NoteRules(RuleFor(request => request.EndCurrent!.Note), request => request.EndCurrent!.EndReason, "endCurrent.note");
        });
    }

    private static void NoteRules(
        IRuleBuilderInitial<CreatePlayerMembershipRequest, string?> rule,
        Func<CreatePlayerMembershipRequest, MembershipEndReason?> reason,
        string name) => rule
        .Cascade(CascadeMode.Stop)
        .Must((request, note) => reason(request) != MembershipEndReason.Other || !string.IsNullOrWhiteSpace(note))
        .WithMessage($"'{name}' is required when the reason is OTHER.")
        .Must(note => note is null || !string.IsNullOrWhiteSpace(note))
        .WithMessage($"'{name}' can't be blank.")
        .Must(note => note is null || note.Trim().Length <= PlayerMembership.EndNoteMaxLength)
        .WithMessage($"'{name}' must be at most {PlayerMembership.EndNoteMaxLength} characters.");
}
