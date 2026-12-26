using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.RescheduleFixture;

/// <summary>
/// A published fixture's whole new schedule (S10 D13): <c>time</c> is <c>HH:mm</c>, and without <c>venueId</c> the venue is
/// to be confirmed. The reason is kept permanently and must not contain personal data; <c>publicNote</c> is what fans may
/// read. <c>conflictsReviewed</c> confirms the conflicts that only warn.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RescheduleFixtureRequest(
    DateOnly? Date = null,
    string? Time = null,
    Guid? VenueId = null,
    string? Reason = null,
    string? PublicNote = null,
    bool? ConflictsReviewed = null);

/// <summary>Messages name the field and what it accepts, never echo what was sent.</summary>
public sealed class RescheduleFixtureRequestValidator : AbstractValidator<RescheduleFixtureRequest>
{
    public RescheduleFixtureRequestValidator()
    {
        RuleFor(request => request.Date).NotNull().WithMessage("'date' is required.");
        RuleFor(request => request.Time)
            .Must(time => time is not null && ScheduleFixtureRequest.TryParseTime(time, out _))
            .WithMessage("'time' must be a time of day (HH:mm).");
        RuleFor(request => request.Reason)
            .Must(reason => reason?.Trim() is { Length: >= 1 and <= ContestScheduleVersion.ReasonMaxLength })
            .WithMessage($"'reason' must have 1–{ContestScheduleVersion.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
        RuleFor(request => request.PublicNote)
            .Must(note => note is null || note.Trim().Length <= ContestScheduleVersion.PublicNoteMaxLength)
            .WithMessage($"'publicNote' must be at most {ContestScheduleVersion.PublicNoteMaxLength} characters.");
    }
}
