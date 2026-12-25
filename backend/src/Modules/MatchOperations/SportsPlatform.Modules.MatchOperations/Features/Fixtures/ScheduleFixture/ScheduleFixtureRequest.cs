using System.Globalization;
using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;

/// <summary>A draft's whole schedule (S10 D8): what is null or not sent is cleared. <c>time</c> is <c>HH:mm</c>.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScheduleFixtureRequest(DateOnly? Date = null, string? Time = null, Guid? VenueId = null)
{
    public const string TimeFormat = "HH:mm";

    public static bool TryParseTime(string value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
}

/// <summary>Messages name the field and what it accepts, never echo what was sent.</summary>
public sealed class ScheduleFixtureRequestValidator : AbstractValidator<ScheduleFixtureRequest>
{
    public ScheduleFixtureRequestValidator()
    {
        RuleFor(request => request.Time)
            .Must(time => time is null || ScheduleFixtureRequest.TryParseTime(time, out _))
            .WithMessage("'time' must be a time of day (HH:mm).");
        RuleFor(request => request.Time)
            .NotNull()
            .When(request => request.Date is not null)
            .WithMessage("'time' is required with 'date'.");
        RuleFor(request => request.Date)
            .NotNull()
            .When(request => request.Time is not null)
            .WithMessage("'date' is required with 'time'.");
    }
}
