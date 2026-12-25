using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleRounds;

/// <summary>Where the bulk plan puts its fixtures: the home team's home venue, the venue each has, or one venue for all.</summary>
public enum VenueRule
{
    Home,
    Keep,
    Venue,
}

/// <summary>
/// The bulk plan (S10 D8): rounds <c>fromRound</c> to <c>toRound</c> of a stage, the first on <c>firstDate</c> and each next
/// one <c>intervalDays</c> later. <c>kickOffs</c> are <c>HH:mm</c>, ascending. <c>venueId</c> goes with <c>venue: VENUE</c>.
/// Without <c>overwrite</c>, fixtures that have a date are left alone.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScheduleRoundsRequest(
    Guid? StageId = null,
    int? FromRound = null,
    int? ToRound = null,
    DateOnly? FirstDate = null,
    int? IntervalDays = null,
    IReadOnlyList<string>? KickOffs = null,
    VenueRule? Venue = null,
    Guid? VenueId = null,
    bool? Overwrite = null)
{
    public const int MaxIntervalDays = 60;
    public const int MaxKickOffs = 12;

    /// <summary>The kick-offs, or null when there are too few or too many, one isn't a time, or they don't ascend.</summary>
    public static IReadOnlyList<TimeOnly>? ParseKickOffs(IReadOnlyList<string>? values)
    {
        if (values is not { Count: >= 1 and <= MaxKickOffs })
        {
            return null;
        }

        var times = new List<TimeOnly>(values.Count);
        foreach (var value in values)
        {
            if (value is null || !ScheduleFixtureRequest.TryParseTime(value, out var time) || (times.Count > 0 && time <= times[^1]))
            {
                return null;
            }

            times.Add(time);
        }

        return times;
    }
}

/// <summary>Messages name the field and what it accepts, never echo what was sent.</summary>
public sealed class ScheduleRoundsRequestValidator : AbstractValidator<ScheduleRoundsRequest>
{
    public ScheduleRoundsRequestValidator()
    {
        RuleFor(request => request.StageId).NotNull().WithMessage("'stageId' is required.");
        RuleFor(request => request.FromRound).Must(round => round >= 1).WithMessage("'fromRound' is required: a round's number, from 1.");
        RuleFor(request => request.ToRound)
            .Must((request, round) => round >= 1 && (request.FromRound is null || round >= request.FromRound))
            .WithMessage("'toRound' is required: a round's number, not before 'fromRound'.");
        RuleFor(request => request.FirstDate).NotNull().WithMessage("'firstDate' is required: the first round's day.");
        RuleFor(request => request.IntervalDays)
            .Must(days => days is >= 1 and <= ScheduleRoundsRequest.MaxIntervalDays)
            .WithMessage($"'intervalDays' is required: a whole number from 1 to {ScheduleRoundsRequest.MaxIntervalDays}.");
        RuleFor(request => request.KickOffs)
            .Must(kickOffs => ScheduleRoundsRequest.ParseKickOffs(kickOffs) is not null)
            .WithMessage($"'kickOffs' is required: 1 to {ScheduleRoundsRequest.MaxKickOffs} different times of day (HH:mm), earliest first.");
        RuleFor(request => request.Venue).NotNull().WithMessage("'venue' is required: HOME, KEEP or VENUE.");
        RuleFor(request => request.VenueId)
            .Must((request, venueId) => (request.Venue == VenueRule.Venue) == (venueId is not null))
            .When(request => request.Venue is not null)
            .WithMessage("'venueId' is required with 'venue' VENUE, and only then.");
    }
}
